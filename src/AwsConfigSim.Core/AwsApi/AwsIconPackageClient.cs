using System.Text.RegularExpressions;

namespace AwsConfigSim.Core.AwsApi;

/// <summary>公式アイコン ZIP の所在。</summary>
public sealed record IconPackageLocation(string VersionTag, string Url, long ContentLength)
{
    public override string ToString() => $"{VersionTag} ({ContentLength / 1024.0 / 1024.0:N2} MB)";
}

/// <summary>
/// 機能 (4)：AWS アーキテクチャアイコンの ZIP を探して取得する。
///
/// Azure は版数が URL に入るので機械的に推測できたが、AWS の配布 URL には
/// 内容のハッシュが埋め込まれており推測できない。
/// 配布ページ (aws.amazon.com/architecture/icons/) の HTML から現在の URL を読み取る。
/// </summary>
public sealed partial class AwsIconPackageClient : IDisposable
{
    public const string DefaultPageUrl = "https://aws.amazon.com/architecture/icons/";

    /// <summary>ZIP を見分ける手掛かり。PowerPoint 版など別の ZIP を拾わないようにする。</summary>
    public const string DefaultUrlHint = "architecture-icon-release/Icon-package";

    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    public AwsIconPackageClient(string? pageUrl = null, string? urlHint = null, HttpClient? http = null)
    {
        PageUrl = string.IsNullOrWhiteSpace(pageUrl) ? DefaultPageUrl : pageUrl!;
        UrlHint = string.IsNullOrWhiteSpace(urlHint) ? DefaultUrlHint : urlHint!;
        _ownsClient = http is null;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
    }

    public string PageUrl { get; }
    public string UrlHint { get; }

    [GeneratedRegex(@"https://[^""'\s<>]+\.zip", RegexOptions.IgnoreCase)]
    private static partial Regex ZipUrlPattern();

    /// <summary>配布ページから ZIP の URL を読み取る。見つからなければ null。</summary>
    public async Task<IconPackageLocation?> FindLatestAsync(
        IProgress<UpdateProgress>? progress = null,
        CancellationToken ct = default)
    {
        progress?.Report(new UpdateProgress("配布ページの確認", 0, 0, PageUrl));

        using var res = await _http.GetAsync(PageUrl, ct).ConfigureAwait(false);
        if (!res.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"アイコン配布ページを取得できませんでした ({(int)res.StatusCode} {res.ReasonPhrase}): {PageUrl}");
        }

        var html = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var url = ExtractIconZipUrl(html, UrlHint);
        if (url is null) return null;

        progress?.Report(new UpdateProgress("配布ページの確認", 1, 1, url));

        var size = await GetContentLengthAsync(url, ct).ConfigureAwait(false);
        return new IconPackageLocation(ExtractVersionTag(url), url, size);
    }

    /// <summary>HTML から、手掛かりを含む ZIP の URL を 1 つ選ぶ。</summary>
    internal static string? ExtractIconZipUrl(string html, string hint)
    {
        var urls = ZipUrlPattern().Matches(html).Select(m => m.Value).Distinct(StringComparer.Ordinal).ToList();
        if (urls.Count == 0) return null;

        var hit = urls.FirstOrDefault(u => u.Contains(hint, StringComparison.OrdinalIgnoreCase));
        if (hit is not null) return hit;

        // 手掛かりで絞れないときは、アイコン配布らしい URL を選ぶ。
        return urls.FirstOrDefault(u =>
            u.Contains("icon", StringComparison.OrdinalIgnoreCase) &&
            !u.Contains("PPTx", StringComparison.OrdinalIgnoreCase) &&
            !u.Contains("toolkit", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// URL から版を表す文字列を作る。AWS のファイル名は
    /// Icon-package_07312026.&lt;ハッシュ&gt;.zip の形で、数字部分が公開日。
    /// </summary>
    internal static string ExtractVersionTag(string url)
    {
        var name = url.Split('/').Last();
        var m = Regex.Match(name, @"(\d{6,8})");
        return m.Success ? m.Groups[1].Value : name.Length <= 40 ? name : name[..40];
    }

    private async Task<long> GetContentLengthAsync(string url, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 0);
            using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct)
                                       .ConfigureAwait(false);
            return res.Content.Headers.ContentRange?.Length ?? res.Content.Headers.ContentLength ?? 0;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>ZIP をローカルへ保存する。</summary>
    public async Task<long> DownloadAsync(
        IconPackageLocation location,
        string destinationPath,
        IProgress<UpdateProgress>? progress = null,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);

        using var res = await _http.GetAsync(location.Url, HttpCompletionOption.ResponseHeadersRead, ct)
                                   .ConfigureAwait(false);
        res.EnsureSuccessStatusCode();

        var total = res.Content.Headers.ContentLength ?? location.ContentLength;
        await using var src = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var dst = File.Create(destinationPath);

        var buffer = new byte[81920];
        long written = 0;
        var lastReport = 0L;
        int read;

        while ((read = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            written += read;

            if (written - lastReport >= 512 * 1024)
            {
                lastReport = written;
                progress?.Report(new UpdateProgress("ダウンロード", (int)(written / 1024), (int)(total / 1024),
                    $"{written / 1024.0 / 1024.0:N1} MB / {total / 1024.0 / 1024.0:N1} MB"));
            }
        }

        progress?.Report(new UpdateProgress("ダウンロード", (int)(written / 1024), (int)(total / 1024), "完了"));
        return written;
    }

    public void Dispose()
    {
        if (_ownsClient) _http.Dispose();
    }
}
