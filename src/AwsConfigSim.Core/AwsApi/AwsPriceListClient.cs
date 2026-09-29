using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace AwsConfigSim.Core.AwsApi;

/// <summary>
/// AWS Price List Bulk API のクライアント。
///
/// 認証不要の公開エンドポイントで、サービス (offerCode) ごと・リージョンごとに
/// 価格ファイルが置かれている。JSON 版は製品と料金が別セクションに分かれていて
/// 突き合わせが要るうえ、EC2 の東京リージョンは 440MB を超える。
/// CSV 版は両者が結合済みで 1 行 1 メーターなので、行単位に読み流せる。
/// このクライアントは CSV を使い、メモリに全体を載せずに列挙する。
/// </summary>
public sealed class AwsPriceListClient : IDisposable
{
    public const string DefaultBaseUrl = "https://pricing.us-east-1.amazonaws.com";
    public const string DefaultIndexPath = "/offers/v1.0/aws/index.json";

    /// <summary>CSV の先頭にある見出し部。6 行目が列名になる。</summary>
    public const int HeaderLineNumber = 6;

    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    public AwsPriceListClient(string? baseUrl = null, string? indexPath = null, HttpClient? http = null)
    {
        BaseUrl = (string.IsNullOrWhiteSpace(baseUrl) ? DefaultBaseUrl : baseUrl!).TrimEnd('/');
        IndexPath = string.IsNullOrWhiteSpace(indexPath) ? DefaultIndexPath : indexPath!;
        _ownsClient = http is null;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
    }

    public string BaseUrl { get; }
    public string IndexPath { get; }

    public async Task<bool> PingAsync(CancellationToken ct = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, BaseUrl + IndexPath);
            req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 0);
            using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct)
                                       .ConfigureAwait(false);
            return res.StatusCode is HttpStatusCode.OK or HttpStatusCode.PartialContent;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>サービス (offerCode) の索引を取る。</summary>
    public async Task<PriceListIndex> GetIndexAsync(CancellationToken ct = default)
    {
        await using var stream = await GetStreamAsync(BaseUrl + IndexPath, ct).ConfigureAwait(false);
        var index = await JsonSerializer.DeserializeAsync<PriceListIndex>(stream, JsonOptions, ct)
                                        .ConfigureAwait(false);
        return index ?? new PriceListIndex();
    }

    /// <summary>1 サービスのリージョン索引を取る。対象リージョンの有無を確かめるのに使う。</summary>
    public async Task<PriceListRegionIndex> GetRegionIndexAsync(string offerCode, CancellationToken ct = default)
    {
        var url = $"{BaseUrl}/offers/v1.0/aws/{offerCode}/current/region_index.json";
        await using var stream = await GetStreamAsync(url, ct).ConfigureAwait(false);
        var index = await JsonSerializer.DeserializeAsync<PriceListRegionIndex>(stream, JsonOptions, ct)
                                        .ConfigureAwait(false);
        return index ?? new PriceListRegionIndex();
    }

    /// <summary>
    /// 価格 CSV の所在。リージョンを空にするとサービス全体のファイルを指す。
    /// 全体ファイルは全リージョン分を含むため、EC2 のように数 GB になるものもある。
    /// </summary>
    public string BuildCsvUrl(string offerCode, string regionCode) =>
        string.IsNullOrWhiteSpace(regionCode)
            ? $"{BaseUrl}/offers/v1.0/aws/{offerCode}/current/index.csv"
            : $"{BaseUrl}/offers/v1.0/aws/{offerCode}/current/{regionCode}/index.csv";

    /// <summary>価格ファイルの大きさ (バイト)。取得前に所要時間を見積もるのに使う。</summary>
    public async Task<long> GetCsvSizeAsync(string offerCode, string regionCode, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, BuildCsvUrl(offerCode, regionCode));
        req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 0);

        using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct)
                                   .ConfigureAwait(false);
        if (res.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.PartialContent)) return -1;

        return res.Content.Headers.ContentRange?.Length ?? res.Content.Headers.ContentLength ?? -1;
    }

    /// <summary>
    /// 価格 CSV を 1 行ずつ読み出す。
    /// 数百 MB になるサービスがあるため、全体をメモリへ載せずに列挙する。
    /// </summary>
    public async IAsyncEnumerable<AwsPriceRow> EnumerateRowsAsync(
        AwsPriceQuery query,
        IProgress<UpdateProgress>? progress = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var url = BuildCsvUrl(query.OfferCode, query.UseOfferLevelFile ? string.Empty : query.RegionCode);

        using var res = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct)
                                   .ConfigureAwait(false);
        if (res.StatusCode == HttpStatusCode.NotFound) yield break;   // そのリージョンに提供が無い
        if (!res.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"AWS 価格ファイルを取得できませんでした ({(int)res.StatusCode} {res.ReasonPhrase}): {url}");
        }

        var total = res.Content.Headers.ContentLength ?? 0;

        await using var stream = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var counting = new CountingStream(stream);
        using var reader = new StreamReader(counting, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        Dictionary<string, int>? columns = null;
        var lineNo = 0;
        var emitted = 0;
        var lastReport = 0L;

        while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
        {
            lineNo++;

            if (columns is null)
            {
                // 6 行目が列名。念のため SKU 列を見つけた行を見出しとして扱う。
                if (lineNo < HeaderLineNumber && !line.StartsWith("\"SKU\"", StringComparison.Ordinal)) continue;

                var names = ParseCsvLine(line);
                if (names.Count == 0 || !names.Contains("SKU")) continue;

                columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < names.Count; i++) columns[names[i]] = i;
                continue;
            }

            var fields = ParseCsvLine(line);
            if (fields.Count < 4) continue;

            var row = BuildRow(fields, columns, query.OfferCode);
            if (row is null) continue;
            if (!query.IncludeReserved &&
                !string.Equals(row.TermType, "OnDemand", StringComparison.OrdinalIgnoreCase)) continue;

            yield return row;

            if (++emitted % 2000 == 0)
            {
                var read = counting.BytesRead;
                if (read - lastReport >= 4 * 1024 * 1024 || total == 0)
                {
                    lastReport = read;
                    progress?.Report(new UpdateProgress(
                        "取得", (int)(read / 1024), (int)(total / 1024),
                        $"{query.OfferCode} — {read / 1024.0 / 1024.0:N0} / {total / 1024.0 / 1024.0:N0} MB / {emitted:N0} 行"));
                }
            }

            if (query.MaxRows > 0 && emitted >= query.MaxRows)
            {
                progress?.Report(new UpdateProgress("取得", 100, 100,
                    $"{query.OfferCode} — 上限 {query.MaxRows:N0} 行に達したため打ち切り"));
                yield break;
            }
        }
    }

    private static AwsPriceRow? BuildRow(List<string> f, Dictionary<string, int> cols, string offerCode)
    {
        string? Get(string name) =>
            cols.TryGetValue(name, out var i) && i < f.Count && f[i].Length > 0 ? f[i] : null;

        var sku = Get("SKU");
        if (sku is null) return null;

        var priceText = Get("PricePerUnit");
        if (priceText is null ||
            !decimal.TryParse(priceText, NumberStyles.Float, CultureInfo.InvariantCulture, out var price))
            return null;

        DateTime? effective = null;
        if (Get("EffectiveDate") is { } eff &&
            DateTime.TryParse(eff, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var parsed))
            effective = parsed;

        return new AwsPriceRow
        {
            Sku = sku,
            RateCode = Get("RateCode") ?? sku,
            TermType = Get("TermType") ?? "OnDemand",
            PriceDescription = Get("PriceDescription"),
            EffectiveDate = effective,
            Unit = Get("Unit"),
            PricePerUnit = price,
            Currency = Get("Currency") ?? "USD",
            ProductFamily = Get("Product Family"),
            ServiceCode = Get("serviceCode") ?? offerCode,
            ServiceName = Get("serviceName"),
            Location = Get("Location"),
            RegionCode = Get("Region Code"),
            UsageType = Get("usageType"),
            Operation = Get("operation"),
            InstanceType = Get("Instance Type"),
            LeaseContractLength = Get("LeaseContractLength"),
        };
    }

    /// <summary>
    /// CSV の 1 行を分解する。AWS の CSV は値を二重引用符で囲み、
    /// 値の中の引用符は 2 つ重ねて表す。
    /// </summary>
    internal static List<string> ParseCsvLine(string line)
    {
        var result = new List<string>(40);
        var sb = new StringBuilder(64);
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];

            if (inQuotes)
            {
                if (c != '"')
                {
                    sb.Append(c);
                }
                else if (i + 1 < line.Length && line[i + 1] == '"')
                {
                    sb.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = false;
                }
            }
            else if (c == '"')
            {
                inQuotes = true;
            }
            else if (c == ',')
            {
                result.Add(sb.ToString());
                sb.Clear();
            }
            else
            {
                sb.Append(c);
            }
        }

        result.Add(sb.ToString());
        return result;
    }

    private async Task<Stream> GetStreamAsync(string url, CancellationToken ct)
    {
        var res = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!res.IsSuccessStatusCode)
        {
            var body = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            res.Dispose();
            throw new HttpRequestException(
                $"AWS Price List API がエラーを返しました ({(int)res.StatusCode}): {Trim(body)}");
        }
        return await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
    }

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static string Trim(string s) => s.Length <= 300 ? s : s[..300] + "...";

    public void Dispose()
    {
        if (_ownsClient) _http.Dispose();
    }

    /// <summary>読み進んだバイト数を数えるだけのラッパー。進捗表示に使う。</summary>
    private sealed class CountingStream : Stream
    {
        private readonly Stream _inner;

        public CountingStream(Stream inner) => _inner = inner;

        public long BytesRead { get; private set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = _inner.Read(buffer, offset, count);
            BytesRead += n;
            return n;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            var n = await _inner.ReadAsync(buffer, ct).ConfigureAwait(false);
            BytesRead += n;
            return n;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _inner.Length;
        public override long Position { get => BytesRead; set => throw new NotSupportedException(); }
        public override void Flush() => _inner.Flush();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) _inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
