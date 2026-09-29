using System.Text.Json.Serialization;

namespace AwsConfigSim.Core.AwsApi;

/// <summary>Price List Bulk API のサービス索引 (offers/v1.0/aws/index.json)。</summary>
public sealed class PriceListIndex
{
    [JsonPropertyName("formatVersion")] public string? FormatVersion { get; set; }
    [JsonPropertyName("publicationDate")] public DateTime? PublicationDate { get; set; }
    [JsonPropertyName("offers")] public Dictionary<string, PriceListOffer> Offers { get; set; } = new();
}

/// <summary>1 サービス分の提供情報。offerCode が AWS 側のサービス識別子。</summary>
public sealed class PriceListOffer
{
    [JsonPropertyName("offerCode")] public string OfferCode { get; set; } = string.Empty;
    [JsonPropertyName("currentVersionUrl")] public string? CurrentVersionUrl { get; set; }
    [JsonPropertyName("currentRegionIndexUrl")] public string? CurrentRegionIndexUrl { get; set; }
}

/// <summary>1 サービスのリージョン索引。</summary>
public sealed class PriceListRegionIndex
{
    [JsonPropertyName("publicationDate")] public DateTime? PublicationDate { get; set; }
    [JsonPropertyName("regions")] public Dictionary<string, PriceListRegion> Regions { get; set; } = new();
}

public sealed class PriceListRegion
{
    [JsonPropertyName("regionCode")] public string RegionCode { get; set; } = string.Empty;
    [JsonPropertyName("currentVersionUrl")] public string? CurrentVersionUrl { get; set; }
}

/// <summary>
/// 価格 CSV の 1 行。
///
/// Price List の CSV は製品属性と料金が結合済みなので、1 行がそのまま 1 メーターになる。
/// 列構成はサービスごとに異なるため、列名で引く。
/// </summary>
public sealed class AwsPriceRow
{
    public string Sku { get; init; } = string.Empty;
    public string RateCode { get; init; } = string.Empty;
    public string TermType { get; init; } = string.Empty;
    public string? PriceDescription { get; init; }
    public DateTime? EffectiveDate { get; init; }
    public string? Unit { get; init; }
    public decimal PricePerUnit { get; init; }
    public string Currency { get; init; } = "USD";
    public string? ProductFamily { get; init; }
    public string ServiceCode { get; init; } = string.Empty;
    public string? ServiceName { get; init; }
    public string? Location { get; init; }
    public string? RegionCode { get; init; }
    public string? UsageType { get; init; }
    public string? Operation { get; init; }
    public string? InstanceType { get; init; }
    public string? LeaseContractLength { get; init; }

    /// <summary>
    /// 一覧の「代表 SKU」に出す識別子。
    /// AWS では usageType が利用者にとって最も手掛かりになる。
    /// </summary>
    public string DisplaySku =>
        !string.IsNullOrWhiteSpace(InstanceType) ? InstanceType!
        : !string.IsNullOrWhiteSpace(UsageType) ? UsageType!
        : !string.IsNullOrWhiteSpace(ProductFamily) ? ProductFamily!
        : Sku;
}

/// <summary>取り込み対象の指定。</summary>
public sealed class AwsPriceQuery
{
    /// <summary>AWS の offerCode (AmazonEC2 など)。</summary>
    public string OfferCode { get; init; } = string.Empty;

    /// <summary>リージョンコード (ap-northeast-1 など)。</summary>
    public string RegionCode { get; init; } = string.Empty;

    /// <summary>取り込む行数の上限。0 以下なら無制限。</summary>
    public int MaxRows { get; init; }

    /// <summary>オンデマンド以外 (リザーブドなど) も取り込むか。</summary>
    public bool IncludeReserved { get; init; }

    /// <summary>
    /// リージョン別ファイルではなく、サービス全体のファイルを読むか。
    ///
    /// CloudFront / Route 53 / Shield / Global Accelerator のように課金が
    /// リージョンに紐づかないサービスは、リージョン別ファイルにほとんど行が無い
    /// (CloudFront の ap-northeast-1 は 5 行しかない)。これらはサービス全体の
    /// ファイルを読まないと実際の単価が手に入らない。
    /// </summary>
    public bool UseOfferLevelFile { get; init; }
}

/// <summary>更新処理の進捗通知。</summary>
public sealed record UpdateProgress(string Phase, int Current, int Total, string? Detail = null)
{
    public int Percent => Total <= 0 ? 0 : (int)Math.Clamp(Current * 100L / Total, 0, 100);
}

/// <summary>更新処理の結果。</summary>
public sealed class UpdateResult
{
    public string Status { get; set; } = Models.UpdateStatuses.Success;
    public int Added { get; set; }
    public int Updated { get; set; }
    public int Skipped { get; set; }
    public int FetchedItems { get; set; }
    public int Pages { get; set; }
    public TimeSpan Elapsed { get; set; }
    public List<string> Notes { get; } = new();

    public string BuildMessage()
    {
        var head = $"取得 {FetchedItems:N0} 件 / {Pages} サービス、追加 {Added:N0}、更新 {Updated:N0}、" +
                   $"スキップ {Skipped:N0}、所要 {Elapsed.TotalSeconds:N1} 秒";
        return Notes.Count == 0 ? head : head + Environment.NewLine + string.Join(Environment.NewLine, Notes);
    }
}
