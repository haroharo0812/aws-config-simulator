using System.IO.Compression;
using System.Net;
using System.Text;
using AwsConfigSim.Core.AwsApi;

namespace AwsConfigSim.Tests;

/// <summary>機能 (3)：Price List Bulk API の URL 組み立てと CSV の解釈。</summary>
public class AwsPriceListClientTests
{
    /// <summary>AWS の価格 CSV と同じ形。5 行の見出しのあと 6 行目が列名。</summary>
    private const string SampleCsv = """
        "FormatVersion","v1.0"
        "Disclaimer","This pricing list is for informational purposes only."
        "Publication Date","2026-09-28T23:04:16Z"
        "Version","20260928230416"
        "OfferCode","AmazonS3"
        "SKU","OfferTermCode","RateCode","TermType","PriceDescription","EffectiveDate","StartingRange","EndingRange","Unit","PricePerUnit","Currency","Product Family","serviceCode","Location","usageType","operation","Region Code","serviceName"
        "ABC123","JRTCKXETXF","ABC123.JRTCKXETXF.6YS6EN2CT7","OnDemand","$0.025 per GB","2026-09-01","0","Inf","GB-Mo","0.0250000000","USD","Storage","AmazonS3","Asia Pacific (Tokyo)","APN1-TimedStorage-ByteHrs","PutObject","ap-northeast-1","Amazon Simple Storage Service"
        "DEF456","JRTCKXETXF","DEF456.JRTCKXETXF.6YS6EN2CT7","Reserved","reserved rate","2026-09-01","0","Inf","GB-Mo","0.0100000000","USD","Storage","AmazonS3","Asia Pacific (Tokyo)","APN1-TimedStorage-ByteHrs","PutObject","ap-northeast-1","Amazon Simple Storage Service"
        "GHI789","JRTCKXETXF","GHI789.JRTCKXETXF.6YS6EN2CT7","OnDemand","global rate","2026-09-01","0","Inf","Requests","0.0000040000","USD","API Request","AmazonS3","Global","Requests","GetObject","","Amazon Simple Storage Service"
        """;

    private static AwsPriceListClient ClientReturning(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(http: new HttpClient(new StubHandler(body, status)));

    [Fact]
    public void 価格CSVのURLが組み立てられる()
    {
        using var client = new AwsPriceListClient();
        Assert.Equal(
            "https://pricing.us-east-1.amazonaws.com/offers/v1.0/aws/AmazonEC2/current/ap-northeast-1/index.csv",
            client.BuildCsvUrl("AmazonEC2", "ap-northeast-1"));
    }

    [Fact]
    public void リージョンを空にするとサービス全体のファイルを指す()
    {
        // CloudFront のようにリージョン別ファイルがほぼ空のサービス向け。
        using var client = new AwsPriceListClient();
        Assert.Equal(
            "https://pricing.us-east-1.amazonaws.com/offers/v1.0/aws/AmazonCloudFront/current/index.csv",
            client.BuildCsvUrl("AmazonCloudFront", string.Empty));
    }

    [Fact]
    public async Task サービス全体のファイルを指定すると全体のURLを読む()
    {
        var handler = new RecordingHandler(SampleCsv);
        using var http = new HttpClient(handler);
        using var client = new AwsPriceListClient(http: http);

        await foreach (var _ in client.EnumerateRowsAsync(new AwsPriceQuery
        {
            OfferCode = "AmazonCloudFront",
            RegionCode = "ap-northeast-1",
            UseOfferLevelFile = true,
        }))
        {
        }

        Assert.EndsWith("/AmazonCloudFront/current/index.csv", handler.Requests[0]);
        Assert.DoesNotContain("ap-northeast-1", handler.Requests[0]);
    }

    /// <summary>要求 URL を記録するだけのハンドラー。</summary>
    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly string _body;

        public RecordingHandler(string body) => _body = body;

        public List<string> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(_body, System.Text.Encoding.UTF8, "text/csv"),
            });
        }
    }

    [Fact]
    public async Task オンデマンドの行だけを既定で読み出す()
    {
        using var client = ClientReturning(SampleCsv);

        var rows = new List<AwsPriceRow>();
        await foreach (var r in client.EnumerateRowsAsync(
            new AwsPriceQuery { OfferCode = "AmazonS3", RegionCode = "ap-northeast-1" }))
            rows.Add(r);

        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal("OnDemand", r.TermType));
    }

    [Fact]
    public async Task リザーブドも含めて読み出せる()
    {
        using var client = ClientReturning(SampleCsv);

        var rows = new List<AwsPriceRow>();
        await foreach (var r in client.EnumerateRowsAsync(
            new AwsPriceQuery { OfferCode = "AmazonS3", RegionCode = "ap-northeast-1", IncludeReserved = true }))
            rows.Add(r);

        Assert.Equal(3, rows.Count);
        Assert.Contains(rows, r => r.TermType == "Reserved");
    }

    [Fact]
    public async Task 列の値が型どおりに取り出せる()
    {
        using var client = ClientReturning(SampleCsv);

        var rows = new List<AwsPriceRow>();
        await foreach (var r in client.EnumerateRowsAsync(
            new AwsPriceQuery { OfferCode = "AmazonS3", RegionCode = "ap-northeast-1" }))
            rows.Add(r);

        var first = rows[0];
        Assert.Equal("ABC123", first.Sku);
        Assert.Equal(0.025m, first.PricePerUnit);
        Assert.Equal("GB-Mo", first.Unit);
        Assert.Equal("USD", first.Currency);
        Assert.Equal("Storage", first.ProductFamily);
        Assert.Equal("ap-northeast-1", first.RegionCode);
        Assert.Equal("APN1-TimedStorage-ByteHrs", first.UsageType);
        Assert.Equal(new DateTime(2026, 9, 1), first.EffectiveDate!.Value.Date);
    }

    [Fact]
    public async Task リージョンを持たない行はRegionCodeが空になる()
    {
        using var client = ClientReturning(SampleCsv);

        var rows = new List<AwsPriceRow>();
        await foreach (var r in client.EnumerateRowsAsync(
            new AwsPriceQuery { OfferCode = "AmazonS3", RegionCode = "ap-northeast-1" }))
            rows.Add(r);

        var global = Assert.Single(rows, r => r.Sku == "GHI789");
        Assert.Null(global.RegionCode);
    }

    [Fact]
    public async Task 行数の上限で打ち切れる()
    {
        using var client = ClientReturning(SampleCsv);

        var count = 0;
        await foreach (var _ in client.EnumerateRowsAsync(
            new AwsPriceQuery { OfferCode = "AmazonS3", RegionCode = "ap-northeast-1", MaxRows = 1 }))
            count++;

        Assert.Equal(1, count);
    }

    [Fact]
    public async Task そのリージョンに提供が無ければ空で返る()
    {
        using var client = ClientReturning("not found", HttpStatusCode.NotFound);

        var count = 0;
        await foreach (var _ in client.EnumerateRowsAsync(
            new AwsPriceQuery { OfferCode = "AmazonS3", RegionCode = "eu-west-9" }))
            count++;

        Assert.Equal(0, count);
    }

    [Fact]
    public async Task エラー応答は例外になる()
    {
        using var client = ClientReturning("boom", HttpStatusCode.InternalServerError);

        await Assert.ThrowsAsync<HttpRequestException>(async () =>
        {
            await foreach (var _ in client.EnumerateRowsAsync(
                new AwsPriceQuery { OfferCode = "AmazonS3", RegionCode = "ap-northeast-1" })) { }
        });
    }

    [Theory]
    [InlineData("\"a\",\"b\",\"c\"", new[] { "a", "b", "c" })]
    [InlineData("\"a\",,\"c\"", new[] { "a", "", "c" })]
    [InlineData("\"a,b\",\"c\"", new[] { "a,b", "c" })]
    [InlineData("\"He said \"\"hi\"\"\",\"x\"", new[] { "He said \"hi\"", "x" })]
    public void CSVの1行を引用符ごと分解できる(string line, string[] expected) =>
        Assert.Equal(expected, AwsPriceListClient.ParseCsvLine(line));

    [Fact]
    public void 表示SKUはインスタンス種別を優先する()
    {
        var withInstance = new AwsPriceRow { Sku = "S", InstanceType = "m5.large", UsageType = "APN1-BoxUsage" };
        Assert.Equal("m5.large", withInstance.DisplaySku);

        var withUsage = new AwsPriceRow { Sku = "S", UsageType = "APN1-TimedStorage" };
        Assert.Equal("APN1-TimedStorage", withUsage.DisplaySku);

        var bare = new AwsPriceRow { Sku = "S" };
        Assert.Equal("S", bare.DisplaySku);
    }

    private sealed class StubHandler(string body, HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "text/csv"),
            });
    }
}

/// <summary>機能 (3)：offerCode からのコード生成。</summary>
public class AwsCatalogUpdaterTests
{
    [Theory]
    [InlineData("AmazonEC2", "amazonec2")]
    [InlineData("AWSLambda", "awslambda")]
    [InlineData("AmazonRDS", "amazonrds")]
    [InlineData("AWS Queue Service", "aws-queue-service")]
    public void offerCodeからコードが作られる(string offerCode, string expected) =>
        Assert.Equal(expected, AwsCatalogUpdater.MakeCode(offerCode));

    [Fact]
    public void 記号だけの名前でも空にならない() =>
        Assert.False(string.IsNullOrEmpty(AwsCatalogUpdater.MakeCode("---")));

    [Fact]
    public void コードは150文字以内に収まる() =>
        Assert.True(AwsCatalogUpdater.MakeCode(new string('a', 400)).Length <= 150);

    private static AwsCatalogUpdater.ServiceIndexEntry Entry(int id, string code, string offer) =>
        new(id, code, offer);

    [Fact]
    public void 同じ価格ファイルを共有するサービスはまとめて扱う()
    {
        // AmazonEC2 は EC2 と EBS が、AmazonVPC は VPC 系 4 つが共有する。
        // ダウンロードは 1 回で済ませ、共有する行すべてへ同じ価格を入れる。
        var catalog = new[]
        {
            Entry(11, "ec2", "AmazonEC2"),
            Entry(12, "ebs", "AmazonEC2"),
            Entry(21, "vpc", "AmazonVPC"),
            Entry(22, "transit-gateway", "AmazonVPC"),
            Entry(31, "lambda", "AWSLambda"),
        };

        var targets = AwsCatalogUpdater.BuildTargets(catalog, null);

        Assert.Equal(3, targets.Count);
        Assert.Equal(new[] { 11, 12 }, targets.Single(t => t.OfferCode == "AmazonEC2").ServiceIds);
        Assert.Equal(new[] { 21, 22 }, targets.Single(t => t.OfferCode == "AmazonVPC").ServiceIds);
        Assert.Equal(new[] { 31 }, targets.Single(t => t.OfferCode == "AWSLambda").ServiceIds);
    }

    [Fact]
    public void 対象指定があればその価格ファイルだけ読む()
    {
        var catalog = new[] { Entry(1, "ec2", "AmazonEC2"), Entry(2, "lambda", "AWSLambda") };

        var targets = AwsCatalogUpdater.BuildTargets(catalog, new[] { "awslambda" });

        Assert.Equal("AWSLambda", Assert.Single(targets).OfferCode);
    }

    [Fact]
    public void offerCodeが空のマスター行は対象にしない()
    {
        var targets = AwsCatalogUpdater.BuildTargets(new[] { Entry(1, "batch", "  ") }, null);
        Assert.Empty(targets);
    }
}

/// <summary>機能 (4)：アイコン配布ページの解釈と ZIP の中身。</summary>
public class AwsIconPackageTests
{
    private const string SamplePage = """
        <html><body>
          <a href="https://d1.awsstatic.com/other/Microsoft-PPTx-toolkits_07312026.aaa.zip">PowerPoint</a>
          <a href="https://d1.awsstatic.com/onedam/marketing-channels/website/public/shared/architecture-icon-release/Icon-package_07312026.5846e92.zip">Asset package</a>
        </body></html>
        """;

    [Fact]
    public void 配布ページからアイコンZIPのURLを取り出せる()
    {
        var url = AwsIconPackageClient.ExtractIconZipUrl(SamplePage, AwsIconPackageClient.DefaultUrlHint);

        Assert.NotNull(url);
        Assert.Contains("Icon-package_07312026", url);
        Assert.DoesNotContain("PPTx", url);
    }

    [Fact]
    public void 手掛かりで絞れない場合もPowerPoint版は選ばない()
    {
        var url = AwsIconPackageClient.ExtractIconZipUrl(SamplePage, "存在しない手掛かり");

        Assert.NotNull(url);
        Assert.DoesNotContain("PPTx", url);
    }

    [Fact]
    public void ZIPが見つからなければnullを返す() =>
        Assert.Null(AwsIconPackageClient.ExtractIconZipUrl("<html>no links</html>", "Icon-package"));

    [Theory]
    [InlineData("https://x/Icon-package_07312026.5846e92.zip", "07312026")]
    [InlineData("https://x/Icon-package.zip", "Icon-package.zip")]
    public void URLから版を表す文字列を作れる(string url, string expected) =>
        Assert.Equal(expected, AwsIconPackageClient.ExtractVersionTag(url));

    [Theory]
    [InlineData("Architecture-Service-Icons_07312026/Arch_Compute/64/Arch_Amazon-EC2_64.svg",
                "Compute", "amazon-ec2", "Amazon EC2")]
    [InlineData("Architecture-Service-Icons_07312026/Arch_Storage/64/Arch_Amazon-Simple-Storage-Service_64.svg",
                "Storage", "amazon-simple-storage-service", "Amazon Simple Storage Service")]
    [InlineData("Architecture-Service-Icons_07312026/Arch_Security-Identity/64/Arch_AWS-Key-Management-Service_64.svg",
                "Security-Identity", "aws-key-management-service", "AWS Key Management Service")]
    public void ファイル名から分類と表示名と照合キーを取り出せる(
        string path, string folder, string key, string title)
    {
        var parsed = AwsIconPackageInstaller.ParseEntry(path);

        Assert.Equal(folder, parsed.Folder);
        Assert.Equal(key, parsed.Key);
        Assert.Equal(title, parsed.Title);
    }

    [Theory]
    [InlineData("Amazon-EC2", "amazon-ec2")]
    [InlineData("AWS-Lambda", "aws-lambda")]
    [InlineData("Elastic-Load-Balancing", "elastic-load-balancing")]
    public void 照合キーの正規化(string name, string expected) =>
        Assert.Equal(expected, AwsIconPackageInstaller.NormalizeKey(name));

    [Theory]
    [InlineData("a/b/c.svg", "a\\b\\c.svg")]
    [InlineData("../../evil.svg", "evil.svg")]
    [InlineData("/abs/path.svg", "abs\\path.svg")]
    public void 展開先の外へ出るパスは取り除かれる(string entry, string expected) =>
        Assert.Equal(expected, AwsIconPackageInstaller.SanitizeRelativePath(entry));

    [Fact]
    public void 取り込むのは64pxのサービスアイコンだけ()
    {
        var zipPath = Path.Combine(Path.GetTempPath(), $"aws-icons-{Guid.NewGuid():N}.zip");
        try
        {
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                Add(zip, "Architecture-Service-Icons_07312026/Arch_Compute/64/Arch_Amazon-EC2_64.svg");
                Add(zip, "Architecture-Service-Icons_07312026/Arch_Compute/32/Arch_Amazon-EC2_32.svg");
                Add(zip, "__MACOSX/Architecture-Service-Icons_07312026/Arch_Compute/64/._Arch_Amazon-EC2_64.svg");
                Add(zip, "Resource-Icons_07312026/Res_IoT/Res_Thing_48.svg");
                Add(zip, "Category-Icons_07312026/Arch-Category_32/Arch-Category_Compute_32.svg");
                Add(zip, "Architecture-Service-Icons_07312026/Arch_Storage/64/Arch_Amazon-EFS_64.svg");
            }

            using var archive = ZipFile.OpenRead(zipPath);
            var kept = archive.Entries.Where(AwsIconPackageInstaller.IsTargetIcon).ToList();

            Assert.Equal(2, kept.Count);
            Assert.All(kept, e => Assert.Contains("/64/", e.FullName));
            Assert.DoesNotContain(kept, e => e.FullName.StartsWith("__MACOSX", StringComparison.Ordinal));
        }
        finally
        {
            if (File.Exists(zipPath)) File.Delete(zipPath);
        }
    }

    private static void Add(ZipArchive zip, string name)
    {
        var entry = zip.CreateEntry(name);
        using var w = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        w.Write("""<svg xmlns="http://www.w3.org/2000/svg" width="64" height="64"><circle/></svg>""");
    }
}

/// <summary>更新結果の文言。</summary>
public class UpdateResultTests
{
    [Fact]
    public void 件数と所要時間が要約に入る()
    {
        var result = new UpdateResult
        {
            FetchedItems = 125430,
            Pages = 72,
            Added = 0,
            Updated = 41200,
            Skipped = 5,
            Elapsed = TimeSpan.FromSeconds(184.2),
        };

        var message = result.BuildMessage();

        Assert.Contains("125,430", message);
        Assert.Contains("72 サービス", message);
        Assert.Contains("184.2 秒", message);
    }

    [Fact]
    public void 補足があれば改行して続ける()
    {
        var result = new UpdateResult();
        result.Notes.Add("補足1");
        result.Notes.Add("補足2");

        var lines = result.BuildMessage().Split(Environment.NewLine);

        Assert.Equal(3, lines.Length);
        Assert.Equal("補足1", lines[1]);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(50, 100, 50)]
    [InlineData(150, 100, 100)]
    public void 進捗の割合は0から100に収まる(int current, int total, int expected) =>
        Assert.Equal(expected, new UpdateProgress("取得", current, total).Percent);
}
