using System.Data;
using System.Diagnostics;
using System.Text;
using AwsConfigSim.Core.Data;
using AwsConfigSim.Core.Models;
using Microsoft.Data.SqlClient;

namespace AwsConfigSim.Core.AwsApi;

/// <summary>
/// 機能 (3)：AWS Price List Bulk API から最新のサービスと価格を取り込む。
///
/// Azure の小売価格 API は 1 本の問い合わせで全サービスが返るが、
/// AWS はサービス (offerCode) ごとに価格ファイルが分かれている。
/// そのため登録済みのサービスを 1 件ずつ辿り、対象リージョンの価格を読み込む。
/// 既存のシード行は日本語の機能概要を保持したまま、価格だけを更新する。
/// </summary>
public sealed class AwsCatalogUpdater
{
    private readonly SqlConnectionFactory _factory;
    private readonly UpdateLogRepository _logs;

    public AwsCatalogUpdater(SqlConnectionFactory factory, UpdateLogRepository logs)
    {
        _factory = factory;
        _logs = logs;
    }

    /// <summary>1 サービスあたりに取り込む価格行の既定上限。EC2 のように数十万行あるサービスの歯止め。</summary>
    public const int DefaultMaxRowsPerService = 20000;

    /// <summary>
    /// 登録済みサービスの価格を、選択リージョンとグローバル分について取り込む。
    /// </summary>
    public async Task<UpdateResult> UpdateAsync(
        AwsRegion region,
        string currencyCode,
        AwsPriceListClient client,
        IProgress<UpdateProgress>? progress = null,
        int maxRowsPerService = 0,
        CancellationToken ct = default,
        IReadOnlyCollection<string>? onlyOfferCodes = null)
    {
        var sw = Stopwatch.StartNew();
        var result = new UpdateResult();
        var logId = _logs.Start(UpdateTypes.Price);

        if (maxRowsPerService <= 0) maxRowsPerService = DefaultMaxRowsPerService;

        try
        {
            using var cn = await _factory.CreateOpenAsync(ct).ConfigureAwait(false);
            var master = new MasterRepository(_factory);

            var regionId = master.EnsureRegion(cn, null, region.ArmRegionName, region.RegionLabel);
            var globalId = master.EnsureRegion(cn, null, AwsRegion.GlobalRegionName, "グローバル (地域非依存)");

            var catalog = LoadServiceIndex(cn);
            var targets = BuildTargets(catalog, onlyOfferCodes);

            if (targets.Count == 0)
            {
                result.Notes.Add("取り込み対象のサービスがありません。");
                result.Status = UpdateStatuses.Partial;
                Finish(logId, result, sw);
                return result;
            }

            var done = 0;
            foreach (var target in targets)
            {
                ct.ThrowIfCancellationRequested();
                done++;

                progress?.Report(new UpdateProgress(
                    "取得", done, targets.Count, $"{target.OfferCode} ({done} / {targets.Count})"));

                try
                {
                    var fetched = await ImportServiceAsync(
                        cn, client, target, region, regionId, globalId,
                        currencyCode, maxRowsPerService, progress, ct).ConfigureAwait(false);

                    result.FetchedItems += fetched.Rows;
                    result.Updated += fetched.Merged;
                    result.Pages++;

                    if (fetched.Rows == 0) result.Skipped++;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // 1 サービスの失敗で全体を止めない。
                    result.Skipped++;
                    result.Notes.Add($"{target.OfferCode}: {ex.Message}");
                }
            }

            progress?.Report(new UpdateProgress("完了", targets.Count, targets.Count, null));

            result.Status = result.Notes.Count > 0 ? UpdateStatuses.Partial : UpdateStatuses.Success;
            Finish(logId, result, sw);
            return result;
        }
        catch (OperationCanceledException)
        {
            result.Status = UpdateStatuses.Canceled;
            result.Notes.Add("利用者の操作により中断しました。");
            Finish(logId, result, sw);
            throw;
        }
        catch (Exception ex)
        {
            result.Status = UpdateStatuses.Failed;
            result.Notes.Add(ex.Message);
            Finish(logId, result, sw);
            throw;
        }
    }

    /// <summary>1 つの価格ファイル分を取り込む。</summary>
    private async Task<(int Rows, int Merged)> ImportServiceAsync(
        SqlConnection cn,
        AwsPriceListClient client,
        UpdateTarget target,
        AwsRegion region,
        int regionId,
        int globalId,
        string currencyCode,
        int maxRows,
        IProgress<UpdateProgress>? progress,
        CancellationToken ct)
    {
        var rows = new PriceRowSet();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var count = 0;

        var useOfferLevel = await ShouldUseOfferLevelFileAsync(client, target.OfferCode, region, ct)
            .ConfigureAwait(false);

        var query = new AwsPriceQuery
        {
            OfferCode = target.OfferCode,
            RegionCode = region.ApiRegionName,
            MaxRows = maxRows,
            UseOfferLevelFile = useOfferLevel,
        };

        await foreach (var row in client.EnumerateRowsAsync(query, progress, ct).ConfigureAwait(false))
        {
            count++;

            if (!string.Equals(row.Currency, currencyCode, StringComparison.OrdinalIgnoreCase)) continue;

            var isGlobalRow = string.IsNullOrWhiteSpace(row.RegionCode) ||
                              string.Equals(row.RegionCode, "global", StringComparison.OrdinalIgnoreCase);

            // サービス全体のファイルは全リージョン分を含むので、
            // 選択リージョンとグローバル課金以外は捨てる。
            if (useOfferLevel && !isGlobalRow &&
                !string.Equals(row.RegionCode, region.ApiRegionName, StringComparison.OrdinalIgnoreCase))
                continue;

            // Region Code が空の行 (CloudFront / Route 53 など) はグローバル扱いにする。
            var targetRegion = isGlobalRow ? globalId : regionId;

            var sku = row.DisplaySku;
            var term = row.LeaseContractLength ?? string.Empty;

            // 同じ価格ファイルを共有するマスター行すべてに入れる。
            // どれを代表価格にするかは m_service.default_unit / default_sku が決める。
            foreach (var serviceId in target.ServiceIds)
            {
                var key = string.Join(KeySeparator,
                    serviceId, targetRegion, row.RateCode, sku, row.TermType, term, row.Currency);
                if (!seen.Add(key)) continue;

                rows.Rows.Add(new object?[]
                {
                    serviceId, targetRegion, row.RateCode, Trim(row.PriceDescription, 200), sku,
                    Trim(row.ProductFamily, 300), Trim(row.InstanceType ?? row.UsageType, 200),
                    row.TermType, term, row.Unit, row.PricePerUnit, row.PricePerUnit, row.Currency,
                    0m, targetRegion == regionId,
                    (object?)row.EffectiveDate ?? DBNull.Value, "price-list-api",
                });
            }
        }

        if (rows.Rows.Count == 0) return (count, 0);

        var merged = MergePrices(cn, rows, ct);
        return (count, merged);
    }

    /// <summary>リージョン別ファイルがこれ以下しか無ければ、実質空とみなす目安 (バイト)。</summary>
    private const long ThinRegionFileBytes = 8 * 1024;

    /// <summary>この大きさを超えるサービス全体のファイルは読みに行かない (バイト)。</summary>
    private const long MaxOfferLevelFileBytes = 64L * 1024 * 1024;

    /// <summary>
    /// リージョン別ファイルとサービス全体のファイルのどちらを読むかを決める。
    ///
    /// CloudFront / Route 53 / Shield / Global Accelerator のように課金が
    /// リージョンに紐づかないサービスは、リージョン別ファイルがほぼ空になる。
    /// その場合だけ、無理のない大きさを条件にサービス全体のファイルへ切り替える。
    /// </summary>
    private static async Task<bool> ShouldUseOfferLevelFileAsync(
        AwsPriceListClient client, string offerCode, AwsRegion region, CancellationToken ct)
    {
        var regionSize = await client.GetCsvSizeAsync(offerCode, region.ApiRegionName, ct).ConfigureAwait(false);
        if (regionSize > ThinRegionFileBytes) return false;

        var offerSize = await client.GetCsvSizeAsync(offerCode, string.Empty, ct).ConfigureAwait(false);
        return offerSize > 0 && offerSize <= MaxOfferLevelFileBytes;
    }

    private void Finish(long logId, UpdateResult result, Stopwatch sw)
    {
        result.Elapsed = sw.Elapsed;
        _logs.Finish(logId, result.Status, result.Added, result.Updated, result.Skipped, result.BuildMessage());
    }

    private static string? Trim(string? s, int max) =>
        s is null ? null : s.Length <= max ? s : s[..max];

    /// <summary>重複判定でキー要素を区切る制御文字。</summary>
    private const char KeySeparator = (char)1;

    internal sealed record ServiceIndexEntry(int ServiceId, string ServiceCode, string OfferCode);

    /// <summary>
    /// 取り込み対象 1 件。
    /// 1 つの価格ファイル (offerCode) を複数のマスター行が共有することがあるため
    /// (AmazonEC2 = EC2 / EBS、AmazonECS = ECS / Fargate、AmazonRDS = RDS / Aurora)、
    /// ダウンロードは 1 回で済ませ、共有する行すべてへ同じ価格を書き込む。
    /// </summary>
    internal sealed record UpdateTarget(string OfferCode, IReadOnlyList<int> ServiceIds);

    /// <summary>offerCode ごとに、その価格を使うマスター行をまとめる。</summary>
    internal static List<UpdateTarget> BuildTargets(
        IReadOnlyCollection<ServiceIndexEntry> catalog,
        IReadOnlyCollection<string>? onlyOfferCodes)
    {
        return catalog
            .Where(e => !string.IsNullOrWhiteSpace(e.OfferCode))
            .GroupBy(e => e.OfferCode, StringComparer.OrdinalIgnoreCase)
            .Where(g => onlyOfferCodes is null || onlyOfferCodes.Contains(g.Key, StringComparer.OrdinalIgnoreCase))
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new UpdateTarget(g.Key, g.Select(e => e.ServiceId).OrderBy(id => id).ToList()))
            .ToList();
    }

    /// <summary>有効なマスター行を、offerCode にあたる service_name とともに読み出す。</summary>
    private static List<ServiceIndexEntry> LoadServiceIndex(SqlConnection cn)
    {
        const string sql = """
            SET NOCOUNT ON;
            SELECT service_id, service_code, service_name
            FROM dbo.m_service WHERE is_active = 1
            ORDER BY service_id;
            """;

        var all = new List<ServiceIndexEntry>();
        using var cmd = new SqlCommand(sql, cn);
        using var r = cmd.ExecuteReader();
        while (r.Read()) all.Add(new ServiceIndexEntry(r.GetInt32(0), r.GetString(1), r.GetString(2)));
        return all;
    }

    /// <summary>offerCode から service_code 用のスラグを作る。</summary>
    public static string MakeCode(string offerCode)
    {
        var sb = new StringBuilder(offerCode.Length);
        var lastDash = false;
        foreach (var ch in offerCode.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch) && ch < 128)
            {
                sb.Append(ch);
                lastDash = false;
            }
            else if (!lastDash && sb.Length > 0)
            {
                sb.Append('-');
                lastDash = true;
            }
        }
        var s = sb.ToString().Trim('-');
        if (s.Length == 0) s = "service";
        return s.Length <= 150 ? s : s[..150].Trim('-');
    }

    /// <summary>一時テーブルへ一括投入し MERGE で反映する。戻り値は影響行数。</summary>
    private static int MergePrices(SqlConnection cn, PriceRowSet rows, CancellationToken ct)
    {
        if (rows.Rows.Count == 0) return 0;

        const string createTmp = """
            SET NOCOUNT ON;
            IF OBJECT_ID('tempdb..#price_stage') IS NOT NULL DROP TABLE #price_stage;
            CREATE TABLE #price_stage
            (
                service_id INT NOT NULL, region_id INT NOT NULL, meter_id NVARCHAR(60) NOT NULL,
                meter_name NVARCHAR(200) NULL, sku_name NVARCHAR(200) NOT NULL, product_name NVARCHAR(300) NULL,
                arm_sku_name NVARCHAR(200) NULL, price_type NVARCHAR(40) NOT NULL, reservation_term NVARCHAR(40) NOT NULL,
                unit_of_measure NVARCHAR(60) NULL, retail_price DECIMAL(28,12) NOT NULL, unit_price DECIMAL(28,12) NOT NULL,
                currency_code NCHAR(3) NOT NULL, tier_minimum_units DECIMAL(28,12) NOT NULL,
                is_primary_region BIT NOT NULL, effective_start DATETIME2(0) NULL, source NVARCHAR(30) NOT NULL
            );
            """;

        using (var cmd = new SqlCommand(createTmp, cn)) cmd.ExecuteNonQuery();

        var table = rows.ToDataTable();
        using (var bulk = new SqlBulkCopy(cn) { DestinationTableName = "#price_stage", BulkCopyTimeout = 600 })
        {
            foreach (DataColumn c in table.Columns) bulk.ColumnMappings.Add(c.ColumnName, c.ColumnName);
            bulk.WriteToServer(table);
        }

        ct.ThrowIfCancellationRequested();

        const string mergeSql = """
            SET NOCOUNT ON;
            MERGE dbo.t_service_price AS t
            USING #price_stage AS s
            ON  t.service_id = s.service_id
            AND t.region_id = s.region_id
            AND t.meter_id = s.meter_id
            AND t.sku_name = s.sku_name
            AND t.price_type = s.price_type
            AND t.reservation_term = s.reservation_term
            AND t.currency_code = s.currency_code
            WHEN MATCHED THEN UPDATE SET
                t.meter_name = s.meter_name, t.product_name = s.product_name, t.arm_sku_name = s.arm_sku_name,
                t.unit_of_measure = s.unit_of_measure, t.retail_price = s.retail_price, t.unit_price = s.unit_price,
                t.tier_minimum_units = s.tier_minimum_units, t.is_primary_region = s.is_primary_region,
                t.effective_start = s.effective_start, t.source = s.source, t.fetched_at = SYSDATETIME()
            WHEN NOT MATCHED BY TARGET THEN INSERT
                (service_id, region_id, meter_id, meter_name, sku_name, product_name, arm_sku_name, price_type,
                 reservation_term, unit_of_measure, retail_price, unit_price, currency_code, tier_minimum_units,
                 is_primary_region, effective_start, source)
                VALUES
                (s.service_id, s.region_id, s.meter_id, s.meter_name, s.sku_name, s.product_name, s.arm_sku_name,
                 s.price_type, s.reservation_term, s.unit_of_measure, s.retail_price, s.unit_price, s.currency_code,
                 s.tier_minimum_units, s.is_primary_region, s.effective_start, s.source);
            SELECT @@ROWCOUNT;
            """;

        int affected;
        using (var cmd = new SqlCommand(mergeSql, cn) { CommandTimeout = 900 })
            affected = Convert.ToInt32(cmd.ExecuteScalar());

        using (var cmd = new SqlCommand("SET NOCOUNT ON; DROP TABLE #price_stage;", cn)) cmd.ExecuteNonQuery();

        return affected;
    }

    /// <summary>一時テーブルへ流し込む行の入れ物。</summary>
    internal sealed class PriceRowSet
    {
        public List<object?[]> Rows { get; } = new();

        public DataTable ToDataTable()
        {
            var t = new DataTable();
            t.Columns.Add("service_id", typeof(int));
            t.Columns.Add("region_id", typeof(int));
            t.Columns.Add("meter_id", typeof(string));
            t.Columns.Add("meter_name", typeof(string));
            t.Columns.Add("sku_name", typeof(string));
            t.Columns.Add("product_name", typeof(string));
            t.Columns.Add("arm_sku_name", typeof(string));
            t.Columns.Add("price_type", typeof(string));
            t.Columns.Add("reservation_term", typeof(string));
            t.Columns.Add("unit_of_measure", typeof(string));
            t.Columns.Add("retail_price", typeof(decimal));
            t.Columns.Add("unit_price", typeof(decimal));
            t.Columns.Add("currency_code", typeof(string));
            t.Columns.Add("tier_minimum_units", typeof(decimal));
            t.Columns.Add("is_primary_region", typeof(bool));
            t.Columns.Add("effective_start", typeof(DateTime));
            t.Columns.Add("source", typeof(string));

            foreach (var row in Rows) t.Rows.Add(row);
            return t;
        }
    }
}
