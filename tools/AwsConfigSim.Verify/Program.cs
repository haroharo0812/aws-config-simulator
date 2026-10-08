using System.Diagnostics;
using AwsConfigSim.Core;
using AwsConfigSim.Core.AwsApi;
using AwsConfigSim.Core.Data;
using AwsConfigSim.Core.Diagram;
using AwsConfigSim.Core.Models;
using AwsConfigSim.Core.Network;
using AwsConfigSim.Core.Rendering;

namespace AwsConfigSim.Verify;

/// <summary>
/// ローカル環境での通し検証。UI を起動せずに Core の機能 (3)(4)(5)(6) を実行し、
/// 結果を標準出力と build/ 配下の成果物で確認できるようにする。
/// </summary>
internal static class Program
{
    private static int _pass;
    private static int _fail;

    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        var conn = Environment.GetEnvironmentVariable("ACS_CONNSTR")
                   ?? @"Server=.\SQLEXPRESS;Database=AwsConfigSimDb;Integrated Security=true;TrustServerCertificate=true;";
        var outDir = args.FirstOrDefault() ?? Path.Combine(AppContext.BaseDirectory, "verify-out");
        Directory.CreateDirectory(outDir);

        // 工程の指定: icons / prices / app (一覧・詳細・構成図・保存)。
        // 何も指定しなければすべて実行する。
        var steps = args.Skip(1).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var all = steps.Count == 0;
        var runApp = all || steps.Contains("app");

        var svc = new SimulatorServices(conn, Path.Combine(outDir, "work"));

        Console.WriteLine("=== AWS 構成シミュレーター 通し検証 ===");
        Console.WriteLine($"接続先 : {conn}");
        Console.WriteLine($"出力先 : {outDir}");
        Console.WriteLine();

        Check("DB 接続", () =>
        {
            if (!svc.Factory.TryConnect(out var msg)) throw new InvalidOperationException(msg);
            return msg;
        });

        Check("マスター読込", () =>
        {
            var cats = svc.Master.GetCategories();
            var regions = svc.Master.GetRegions();
            if (cats.Count < 10) throw new InvalidOperationException($"カテゴリが少なすぎます: {cats.Count}");
            if (regions.Count < 5) throw new InvalidOperationException($"リージョンが少なすぎます: {regions.Count}");
            return $"カテゴリ {cats.Count} 件 / リージョン {regions.Count} 件";
        });

        if (all || steps.Contains("icons"))
            await CheckAsync("(4) 公式アイコン取得", () => DownloadIconsAsync(svc));

        if (all || steps.Contains("prices"))
            await CheckAsync("(3) サービス・価格更新", () => UpdatePricesAsync(svc));

        if (runApp)
        {
            RunAppChecks(svc, outDir);
        }

        if (all || steps.Contains("network"))
        {
            RunNetworkChecks(svc);
        }

        Check("更新履歴", () =>
        {
            var logs = svc.Logs.GetRecent(20);
            return logs.Count == 0 ? "履歴なし" : $"{logs.Count} 件 / 最新 {logs[0].UpdateType}:{logs[0].Status}";
        });

        Console.WriteLine();
        Console.WriteLine($"=== 合格 {_pass} / 失敗 {_fail} ===");
        return _fail == 0 ? 0 : 1;
    }

    /// <summary>一覧・詳細・構成図・保存・書き出しの確認。DB へ構成を 1 件保存する。</summary>
    private static void RunAppChecks(SimulatorServices svc, string outDir)
    {
        Check("(1) サービス一覧", () =>
        {
            var region = svc.DefaultRegion;
            var rows = svc.Services.GetCatalog(new ServiceQuery
            {
                RegionId = region.RegionId,
                CurrencyCode = svc.DefaultCurrency,
            });
            var priced = rows.Count(r => r.RepresentativePrice is not null);
            if (rows.Count == 0) throw new InvalidOperationException("一覧が空です。");
            return $"{rows.Count} 件 (うち価格あり {priced} 件)";
        });

        Check("(2) サービス詳細", () =>
        {
            var region = svc.DefaultRegion;
            var target = svc.Services.GetCatalog(new ServiceQuery
            {
                RegionId = region.RegionId,
                CurrencyCode = svc.DefaultCurrency,
                Keyword = "Amazon EC2",
            }).FirstOrDefault() ?? throw new InvalidOperationException("Amazon EC2 が見つかりません。");

            var detail = svc.Services.GetById(target.Service.ServiceId)
                         ?? throw new InvalidOperationException("詳細が取得できません。");
            var prices = svc.Services.GetPrices(detail.ServiceId, region.RegionId, svc.DefaultCurrency);
            if (string.IsNullOrWhiteSpace(detail.Summary)) throw new InvalidOperationException("機能概要が空です。");
            return $"{detail.DisplayName} / 概要 {detail.Summary!.Length} 文字 / 価格 {prices.Count} 件";
        });

        Architecture? built = null;
        Check("(5) 構成図の自動生成", () =>
        {
            built = BuildSampleArchitecture(svc);
            if (built.Nodes.Count == 0) throw new InvalidOperationException("ノードがありません。");
            if (built.Edges.Count == 0) throw new InvalidOperationException("接続線がありません。");
            var overlap = CountOverlaps(built);
            if (overlap > 0) throw new InvalidOperationException($"ノードが {overlap} 箇所重なっています。");
            return $"ノード {built.Nodes.Count} / 線 {built.Edges.Count} / " +
                   $"{built.CanvasWidth}x{built.CanvasHeight} / 月額 {built.MonthlyTotal:N0} {built.CurrencyCode}";
        });

        Check("(6) 構成の保存と再読込", () =>
        {
            var arch = built ?? throw new InvalidOperationException("構成が未生成です。");
            arch.ArchitectureName = "検証用 3 層 Web 構成";
            var id = svc.Architectures.Save(arch);
            var loaded = svc.Architectures.Load(id) ?? throw new InvalidOperationException("再読込に失敗しました。");
            if (loaded.Nodes.Count != arch.Nodes.Count)
                throw new InvalidOperationException($"ノード数が一致しません: {loaded.Nodes.Count} != {arch.Nodes.Count}");
            if (loaded.Edges.Count != arch.Edges.Count)
                throw new InvalidOperationException($"線の数が一致しません: {loaded.Edges.Count} != {arch.Edges.Count}");
            if (Math.Abs(loaded.MonthlyTotal - arch.MonthlyTotal) > 0.01m)
                throw new InvalidOperationException("月額合計が一致しません。");
            return $"architecture_id={id} で保存・再読込に成功";
        });

        Check("(6) PNG / SVG 書き出し", () =>
        {
            var arch = built!;
            svc.IconSource.Preload(arch.Nodes.Where(n => n.IconId is not null).Select(n => n.IconId!.Value));

            var png = Path.Combine(outDir, "diagram.png");
            var svgPath = Path.Combine(outDir, "diagram.svg");
            var emfPath = Path.Combine(outDir, "diagram.emf");
            var sw = Stopwatch.StartNew();
            var pngSize = DiagramRenderer.SavePng(arch, svc.IconSource, png, scale: 2.0);
            var svgSize = DiagramRenderer.SaveSvg(arch, svc.IconSource, svgPath);
            var emfSize = DiagramRenderer.SaveEmf(arch, svc.IconSource, emfPath);
            sw.Stop();

            if (pngSize < 10_000) throw new InvalidOperationException($"PNG が小さすぎます: {pngSize} バイト");
            if (svgSize < 5_000) throw new InvalidOperationException($"SVG が小さすぎます: {svgSize} バイト");
            if (emfSize < 5_000) throw new InvalidOperationException($"EMF が小さすぎます: {emfSize} バイト");

            using var bmp = new System.Drawing.Bitmap(png);
            if (bmp.Width < arch.CanvasWidth) throw new InvalidOperationException("PNG の解像度が不足しています。");

            return $"PNG {pngSize / 1024.0:N0} KB ({bmp.Width}x{bmp.Height}) / SVG {svgSize / 1024.0:N0} KB / " +
                   $"EMF {emfSize / 1024.0:N0} KB / {sw.ElapsedMilliseconds} ms";
        });

    }

    private static async Task<string> DownloadIconsAsync(SimulatorServices svc)
    {
        using var client = svc.CreateIconClient();
        var installer = svc.CreateIconInstaller();
        var progress = new Progress<UpdateProgress>(p =>
        {
            if (p.Phase == "ダウンロード" && p.Percent % 25 != 0) return;
            Console.WriteLine($"      [{p.Phase}] {p.Detail}");
        });

        var result = await installer.InstallLatestAsync(client, svc.WorkRoot, progress);

        if (result.Status != UpdateStatuses.Success)
            throw new InvalidOperationException(result.BuildMessage());
        if (result.IconCount < 100)
            throw new InvalidOperationException($"アイコン件数が少なすぎます: {result.IconCount}");

        return $"{result.Location!.VersionTag} / {result.IconCount} 件 / {result.AssignedServices} サービスへ割当";
    }

    private static async Task<string> UpdatePricesAsync(SimulatorServices svc)
    {
        using var client = svc.CreatePriceClient();
        if (!await client.PingAsync()) throw new InvalidOperationException("Price List API に到達できません。");

        var updater = svc.CreateCatalogUpdater();
        var region = svc.DefaultRegion;
        var progress = new Progress<UpdateProgress>(p => Console.WriteLine($"      [{p.Phase}] {p.Detail}"));

        var result = await updater.UpdateAsync(
            region, svc.DefaultCurrency, client, progress, svc.MaxPriceRowsPerService);
        if (result.Status == UpdateStatuses.Failed) throw new InvalidOperationException(result.BuildMessage());

        return result.BuildMessage().Replace(Environment.NewLine, " / ");
    }

    /// <summary>典型的な 3 層 Web 構成を組み、各段が埋まる状態を作る。</summary>
    private static Architecture BuildSampleArchitecture(SimulatorServices svc)
    {
        var region = svc.DefaultRegion;
        var rows = svc.Services.GetCatalog(new ServiceQuery
        {
            RegionId = region.RegionId,
            CurrencyCode = svc.DefaultCurrency,
        }).ToDictionary(r => r.Service.ServiceCode, StringComparer.OrdinalIgnoreCase);

        var codes = new[]
        {
            "cloudfront", "route53",
            "vpc", "elb", "waf",
            "ecs", "eks", "lambda",
            "rds", "s3", "elasticache",
            "api-gateway", "sqs", "sagemaker",
            "iam", "kms",
            "cloudwatch", "cloudtrail",
        };

        var inputs = new List<DiagramInput>();
        foreach (var code in codes)
        {
            if (!rows.TryGetValue(code, out var row)) continue;
            var s = row.Service;
            inputs.Add(new DiagramInput
            {
                ServiceId = s.ServiceId,
                Label = s.DisplayName,
                LayerNo = s.LayerNo,
                CategoryOrder = s.CategoryOrder,
                CategoryName = s.CategoryName,
                IconId = s.IconId,
                IconKey = s.IconKey,
                UnitPrice = row.RepresentativePrice ?? 0m,
                BaseUnitPrice = row.BasePrice ?? 0m,
                UnitOfMeasure = row.RepresentativeUnit,
                SkuName = row.RepresentativeSku ?? s.DefaultSku,
                Quantity = 1m,
                MonthlyUnits = s.DefaultMonthlyUnits,
            });
        }

        return DiagramBuilder.Build(
            "検証用 3 層 Web 構成", inputs, region, svc.DefaultCurrency,
            description: "通し検証で自動生成した構成です。");
    }

    /// <summary>機能 (7)：経路の組み立て・到達性の判定・費用の算出を実データで確かめる。</summary>
    private static void RunNetworkChecks(SimulatorServices svc)
    {
        var masters = svc.NetworkMasters;
        var sim = svc.CreateNetworkSimulator();
        var region = svc.DefaultRegion;

        Check("(7) ネットワークマスター", () =>
        {
            if (masters.Locations.Count < 4) throw new InvalidOperationException($"DX ロケーションが少なすぎます: {masters.Locations.Count}");
            if (masters.Partners.Count < 10) throw new InvalidOperationException($"パートナーが少なすぎます: {masters.Partners.Count}");
            if (masters.Methods.Count < 15) throw new InvalidOperationException($"接続方式が少なすぎます: {masters.Methods.Count}");
            if (masters.Devices.Count < 10) throw new InvalidOperationException($"デバイス種別が少なすぎます: {masters.Devices.Count}");
            if (masters.Support.Count < masters.Devices.Count * masters.Methods.Count)
                throw new InvalidOperationException($"可否表に抜けがあります: {masters.Support.Count}");

            var equinix = masters.FindPartner("equinix") ?? throw new InvalidOperationException("Equinix がありません。");
            var ty2 = equinix.Locations.FirstOrDefault(l => l.LocationCode == "EqTY2")
                      ?? throw new InvalidOperationException("Equinix TY2 の対応がありません。");
            if (ty2.HostedMaxMbps != 25000) throw new InvalidOperationException($"Equinix TY2 の上限が想定と違います: {ty2.HostedMaxMbps}");

            var colt = masters.FindPartner("colt") ?? throw new InvalidOperationException("Colt がありません。");
            if (colt.Locations.Count < 3) throw new InvalidOperationException($"Colt の対応ロケーションが少なすぎます: {colt.Locations.Count}");

            return $"ロケーション {masters.Locations.Count} / パートナー {masters.Partners.Count} / "
                 + $"方式 {masters.Methods.Count} / デバイス {masters.Devices.Count} / 可否 {masters.Support.Count}";
        });

        Check("(7) Direct Connect 専用接続 (Equinix TY2 / 10G)", () =>
        {
            var r = sim.Simulate(NewRequest(svc, region, "hq-pc", "dx-dedicated", "EqTY2", "equinix", 10000));
            var port = r.Costs.FirstOrDefault(c => c.SkuName == "APN1-EqTY2-PortUsage:10G")
                       ?? throw new InvalidOperationException("ポート料金の行がありません。");
            if (port.UnitPrice <= 0) throw new InvalidOperationException("ポート単価が価格表から引けていません。");
            if (r.Legs.Count < 5) throw new InvalidOperationException($"経路の区間が少なすぎます: {r.Legs.Count}");
            if (r.AwsMonthly <= 0) throw new InvalidOperationException("AWS 費用が 0 です。");

            return $"区間 {r.Legs.Count} / 往復 {r.TotalRttMs:N0} ms / "
                 + $"AWS {r.AwsMonthly:N2} {r.Request.CurrencyCode} / 回線 {r.CircuitMonthlyJpy:N0} 円 / 判定 {r.Verdict}";
        });

        Check("(7) Colt のホスト型接続 (アット東京 / 1G)", () =>
        {
            var r = sim.Simulate(NewRequest(svc, region, "branch-pc", "dx-hosted", "ATTC1", "colt", 1000));
            var port = r.Costs.FirstOrDefault(c => c.SkuName == "APN1-ATTC1-HCPortUsage:1G")
                       ?? throw new InvalidOperationException("ホスト型ポート料金の行がありません。");
            if (port.UnitPrice <= 0) throw new InvalidOperationException("ホスト型の単価が価格表から引けていません。");

            return $"単価 {port.UnitPrice:N4} / AWS {r.AwsMonthly:N2} {r.Request.CurrencyCode} / 判定 {r.Verdict}";
        });

        Check("(7) 上限を超えるホスト型接続は不可と判定される", () =>
        {
            // Colt は容量記号 G (最大 10 Gbps)。25 Gbps を要求したら止まるはず。
            var req = NewRequest(svc, region, "branch-pc", "dx-hosted", "ATTC1", "colt", 10000);
            req.BandwidthMbps = 25000;
            var r = sim.Simulate(req);

            if (r.Verdict != "blocked") throw new InvalidOperationException($"不可と判定されませんでした: {r.Verdict}");
            var f = r.Findings.FirstOrDefault(x => x.Title.Contains("上限"))
                    ?? throw new InvalidOperationException("上限超過の指摘がありません。");
            return f.Title;
        });

        Check("(7) iPad から WorkSpaces (DCV は不可・PCoIP は可)", () =>
        {
            var dcv = sim.Simulate(NewRequest(svc, region, "ipad-corp", "workspaces-dcv"));
            if (dcv.Verdict != "blocked") throw new InvalidOperationException($"DCV が不可になっていません: {dcv.Verdict}");

            var pcoip = sim.Simulate(NewRequest(svc, region, "ipad-corp", "workspaces-pcoip"));
            if (pcoip.Verdict == "blocked") throw new InvalidOperationException("PCoIP が不可になっています。");

            return $"DCV={dcv.Verdict} / PCoIP={pcoip.Verdict} (往復 {pcoip.TotalRttMs:N0} ms) / "
                 + $"指摘: {string.Join(" | ", pcoip.Findings.Select(x => x.LevelLabel + ":" + x.Title))}";
        });

        Check("(7) iPad から Client VPN は条件付き", () =>
        {
            var r = sim.Simulate(NewRequest(svc, region, "ipad-corp", "client-vpn"));
            if (r.Verdict != "conditional") throw new InvalidOperationException($"条件付きになっていません: {r.Verdict}");

            var endpoint = r.Costs.FirstOrDefault(c => c.SkuName == "APN1-ClientVPN-EndpointHours")
                           ?? throw new InvalidOperationException("エンドポイント料金の行がありません。");
            if (endpoint.UnitPrice <= 0) throw new InvalidOperationException("Client VPN の単価が引けていません。");

            return $"判定 {r.Verdict} / 指摘 {r.Findings.Count} 件 / AWS {r.AwsMonthly:N2} {r.Request.CurrencyCode}";
        });

        Check("(7) IoT センサーから MQTT over TLS", () =>
        {
            var req = NewRequest(svc, region, "iot-wifi", "iot-mqtt-tls");
            req.DeviceCount = 500;
            req.MessagesPerDevicePerDay = 1440;
            req.MessageSizeKb = 1;
            var r = sim.Simulate(req);

            var msg = r.Costs.FirstOrDefault(c => c.SkuName == "APN1-Messages")
                      ?? throw new InvalidOperationException("メッセージ課金の行がありません。");
            if (msg.UnitPrice <= 0) throw new InvalidOperationException("IoT のメッセージ単価が引けていません。");
            if (msg.Quantity != 500m * 1440m * 30m)
                throw new InvalidOperationException($"メッセージ件数が合いません: {msg.Quantity}");

            return $"メッセージ {msg.Quantity:N0} 件 / AWS {r.AwsMonthly:N2} {r.Request.CurrencyCode} / 判定 {r.Verdict} / "
                 + $"指摘: {string.Join(" | ", r.Findings.Select(x => x.LevelLabel + ":" + x.Title))}";
        });

        Check("(7) LoRaWAN センサーは MQTT 直結を不可と判定", () =>
        {
            var blocked = sim.Simulate(NewRequest(svc, region, "iot-lora", "iot-mqtt-tls"));
            if (blocked.Verdict != "blocked") throw new InvalidOperationException($"不可になっていません: {blocked.Verdict}");

            var ok = sim.Simulate(NewRequest(svc, region, "iot-lora", "iot-lorawan"));
            if (ok.Verdict == "blocked") throw new InvalidOperationException("LoRaWAN が不可になっています。");

            return $"MQTT 直結={blocked.Verdict} / LoRaWAN={ok.Verdict} / AWS {ok.AwsMonthly:N2} {ok.Request.CurrencyCode}";
        });

        Check("(7) シナリオの保存と読み戻し", () =>
        {
            var req = NewRequest(svc, region, "hq-pc", "dx-dedicated", "EqTY2", "equinix", 10000);
            req.ScenarioName = "検証用シナリオ " + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            req.Description = "通し検証で作成";

            var r = sim.Simulate(req);
            var id = svc.Networks.Save(r);

            var loaded = svc.Networks.LoadRequest(id)
                         ?? throw new InvalidOperationException("読み戻せません。");
            if (loaded.MethodCode != req.MethodCode || loaded.DxPartnerCode != req.DxPartnerCode)
                throw new InvalidOperationException("読み戻した条件が一致しません。");

            var list = svc.Networks.GetScenarios();
            if (list.All(x => x.ScenarioId != id)) throw new InvalidOperationException("一覧に出てきません。");

            svc.Networks.Delete(id);
            return $"scenario_id={id} で保存・読み戻し・削除に成功";
        });
    }

    private static NetworkScenarioRequest NewRequest(
        SimulatorServices svc, AwsRegion region, string device, string method,
        string? location = null, string? partner = null, decimal bandwidth = 1000) => new()
    {
        RegionId = region.RegionId,
        RegionName = region.ArmRegionName,
        CurrencyCode = svc.DefaultCurrency,
        DeviceCode = device,
        MethodCode = method,
        DxLocationCode = location,
        DxPartnerCode = partner,
        BandwidthMbps = bandwidth,
        MonthlyGb = 500,
        DeviceCount = 10,
        ConnectedHoursPerDay = 8,
        MessagesPerDevicePerDay = 1440,
        MessageSizeKb = 1,
    };

    private static int CountOverlaps(Architecture arch)
    {
        var n = arch.Nodes;
        var count = 0;
        for (var i = 0; i < n.Count; i++)
            for (var j = i + 1; j < n.Count; j++)
                if (n[i].PosX < n[j].Right && n[j].PosX < n[i].Right &&
                    n[i].PosY < n[j].Bottom && n[j].PosY < n[i].Bottom)
                    count++;
        return count;
    }

    private static void Check(string name, Func<string> action)
    {
        Console.Write($"  {name} ... ");
        try
        {
            var detail = action();
            _pass++;
            Console.WriteLine($"OK   {detail}");
        }
        catch (Exception ex)
        {
            _fail++;
            Console.WriteLine($"NG   {ex.Message}");
        }
    }

    private static async Task CheckAsync(string name, Func<Task<string>> action)
    {
        Console.WriteLine($"  {name} ...");
        try
        {
            var detail = await action();
            _pass++;
            Console.WriteLine($"    OK   {detail}");
        }
        catch (Exception ex)
        {
            _fail++;
            Console.WriteLine($"    NG   {ex.Message}");
        }
    }
}
