using AwsConfigSim.Core.Models;
using AwsConfigSim.Core.Network;

namespace AwsConfigSim.Tests;

/// <summary>
/// 機能 (7)：経路の組み立て・到達性の判定・費用の算出。
/// DB を使わず、組み立てたマスターと差し替えた価格表で確かめる。
/// </summary>
public class NetworkSimulatorTests
{
    // ---------------------------------------------------------------- 試験用のマスター

    private static readonly DxLocation Ty2 = new()
    {
        DxLocationId = 1, LocationCode = "EqTY2", LocationName = "Equinix TY2, Tokyo",
        LocationNameJa = "Equinix TY2 (東京)", City = "東京", RegionCode = "ap-northeast-1",
        PriceSkuPrefix = "APN1-EqTY2", DedicatedSpeeds = "1G,10G,100G", AssumedRttMs = 2,
    };

    private static readonly DxLocation Os1 = new()
    {
        DxLocationId = 2, LocationCode = "EqOS1", LocationName = "Equinix OS1, Osaka",
        LocationNameJa = "Equinix OS1 (大阪)", City = "大阪", RegionCode = "ap-northeast-1",
        PriceSkuPrefix = "APN1-EqOS1", DedicatedSpeeds = "1G,10G,100G", AssumedRttMs = 12,
    };

    private static DxPartner Equinix()
    {
        var p = new DxPartner
        {
            DxPartnerId = 1, PartnerCode = "equinix", PartnerName = "Equinix, Inc.",
            PartnerNameJa = "Equinix (エクイニクス)", PartnerKind = "データセンター事業者",
        };
        // 公式表では TY2 / OS1 とも記号 F (ホスト型 50 Mbps〜25 Gbps)。
        p.Locations.Add(new DxPartnerLocation
        {
            DxPartnerId = 1, DxLocationId = 1, PartnerCode = "equinix", LocationCode = "EqTY2",
            SupportsDedicated = true, CapacitySymbol = "F", HostedMaxMbps = 25000,
        });
        p.Locations.Add(new DxPartnerLocation
        {
            DxPartnerId = 1, DxLocationId = 2, PartnerCode = "equinix", LocationCode = "EqOS1",
            SupportsDedicated = true, CapacitySymbol = "F", HostedMaxMbps = 25000,
        });
        return p;
    }

    private static DxPartner Colt()
    {
        var p = new DxPartner
        {
            DxPartnerId = 2, PartnerCode = "colt", PartnerName = "Colt Technology Services",
            PartnerNameJa = "Colt Technology Services", PartnerKind = "通信事業者",
        };
        // 公式表では記号 G (ホスト型 50 Mbps〜10 Gbps)。
        p.Locations.Add(new DxPartnerLocation
        {
            DxPartnerId = 2, DxLocationId = 1, PartnerCode = "colt", LocationCode = "EqTY2",
            SupportsDedicated = true, CapacitySymbol = "G", HostedMaxMbps = 10000,
        });
        return p;
    }

    private static DxPartner DedicatedOnly()
    {
        var p = new DxPartner
        {
            DxPartnerId = 3, PartnerCode = "arteria", PartnerName = "ARTERIA Networks",
            PartnerNameJa = "アルテリア・ネットワークス", PartnerKind = "通信事業者",
        };
        p.Locations.Add(new DxPartnerLocation
        {
            DxPartnerId = 3, DxLocationId = 1, PartnerCode = "arteria", LocationCode = "EqTY2",
            SupportsDedicated = true, CapacitySymbol = "", HostedMaxMbps = 0,
        });
        return p;
    }

    private static ConnectionMethod Method(string code, string nameJa, string category,
        decimal maxMbps = 0, decimal rtt = 0, bool needsDx = false,
        string encryption = "TLS", string transport = "TCP 443") => new()
        {
            MethodId = Math.Abs(code.GetHashCode() % 10000),
            MethodCode = code, MethodName = code, MethodNameJa = nameJa, Category = category,
            Summary = nameJa, Transport = transport, Encryption = encryption,
            MaxMbps = maxMbps, AssumedRttMs = rtt, NeedsDxLocation = needsDx,
        };

    private static DeviceProfile Device(string code, string nameJa, string category,
        decimal down, decimal up, decimal rtt, bool corporate) => new()
        {
            DeviceId = Math.Abs(code.GetHashCode() % 10000),
            DeviceCode = code, DeviceNameJa = nameJa, Category = category,
            AccessName = "試験用アクセス回線", DownlinkMbps = down, UplinkMbps = up,
            AssumedRttMs = rtt, IsCorporateNet = corporate, Summary = nameJa,
        };

    private static readonly ConnectionMethod DxDedicated =
        Method("dx-dedicated", "Direct Connect 専用接続", "専用線", 100000, 2, true, "なし (MACsec を別途有効化可能)", "802.1Q VLAN / BGP");
    private static readonly ConnectionMethod DxHosted =
        Method("dx-hosted", "Direct Connect ホスト型接続", "専用線", 25000, 4, true, "なし", "802.1Q VLAN / BGP");
    private static readonly ConnectionMethod S2sVpn =
        Method("s2s-vpn", "Site-to-Site VPN", "VPN", 1250, 12, false, "IPsec", "UDP 500/4500");
    private static readonly ConnectionMethod ClientVpn =
        Method("client-vpn", "AWS Client VPN", "VPN", 0, 20, false, "TLS", "TCP/UDP 443 or 1194");
    private static readonly ConnectionMethod WsPcoip =
        Method("workspaces-pcoip", "WorkSpaces (PCoIP)", "仮想デスクトップ", 0, 0, false, "TLS / PCoIP", "TCP/UDP 4172");
    private static readonly ConnectionMethod WsDcv =
        Method("workspaces-dcv", "WorkSpaces (DCV)", "仮想デスクトップ", 0, 0, false, "TLS / QUIC", "TCP/UDP 4195");
    private static readonly ConnectionMethod IotMqtt =
        Method("iot-mqtt-tls", "IoT Core MQTT over TLS", "IoT", 0, 0, false, "TLS 1.2 / 1.3", "TCP 8883");
    private static readonly ConnectionMethod IotPrivateLink =
        Method("iot-privatelink", "IoT Core (VPC エンドポイント)", "IoT", 0, 3, false, "TLS 1.2 / 1.3", "TCP 8883");
    private static readonly ConnectionMethod Internet =
        Method("internet-public", "インターネット", "インターネット", 0, 25);

    private static readonly DeviceProfile HqPc = Device("hq-pc", "本社 PC", "社内端末", 1000, 1000, 3, true);
    private static readonly DeviceProfile IpadCorp = Device("ipad-corp", "iPad (社給)", "タブレット", 150, 40, 28, false);
    private static readonly DeviceProfile IotWifi = Device("iot-wifi", "IoT センサー", "IoT", 20, 10, 20, true);
    private static readonly DeviceProfile IotLte = Device("iot-lte", "IoT センサー (LTE-M)", "IoT", 0.3m, 0.1m, 200, false);

    private static NetworkMasters BuildMasters(params DeviceMethodSupport[] support)
    {
        var devices = new[] { HqPc, IpadCorp, IotWifi, IotLte };
        var methods = new[] { DxDedicated, DxHosted, S2sVpn, ClientVpn, WsPcoip, WsDcv, IotMqtt, IotPrivateLink, Internet };

        var all = new List<DeviceMethodSupport>(support);
        foreach (var d in devices)
        {
            foreach (var m in methods)
            {
                if (all.Any(s => s.DeviceCode == d.DeviceCode && s.MethodCode == m.MethodCode)) continue;
                all.Add(new DeviceMethodSupport
                {
                    DeviceCode = d.DeviceCode, MethodCode = m.MethodCode, SupportLevel = 2,
                });
            }
        }

        var circuits = new[]
        {
            new CircuitCostAssumption
            {
                AssumptionCode = "dx-access-tokyo", ItemName = "アクセス回線 (東京)",
                BandwidthMbps = 1000, MonthlyJpy = 280000, InitialJpy = 300000, Basis = "想定値",
            },
            new CircuitCostAssumption
            {
                AssumptionCode = "dx-access-tokyo", ItemName = "アクセス回線 (東京)",
                BandwidthMbps = 10000, MonthlyJpy = 900000, InitialJpy = 600000, Basis = "想定値",
            },
            new CircuitCostAssumption
            {
                AssumptionCode = "colocation-rack", ItemName = "ラック利用料",
                BandwidthMbps = 0, MonthlyJpy = 150000, InitialJpy = 200000, Basis = "想定値",
            },
            new CircuitCostAssumption
            {
                AssumptionCode = "partner-hosted", ItemName = "パートナー接続料",
                BandwidthMbps = 1000, MonthlyJpy = 150000, InitialJpy = 80000, Basis = "想定値",
            },
            new CircuitCostAssumption
            {
                AssumptionCode = "mobile-line", ItemName = "モバイル回線",
                BandwidthMbps = 0, MonthlyJpy = 4000, InitialJpy = 0, Basis = "想定値",
            },
            new CircuitCostAssumption
            {
                AssumptionCode = "lpwa-line", ItemName = "LPWA 回線",
                BandwidthMbps = 0, MonthlyJpy = 200, InitialJpy = 0, Basis = "想定値",
            },
            new CircuitCostAssumption
            {
                AssumptionCode = "internet-office", ItemName = "拠点インターネット",
                BandwidthMbps = 100, MonthlyJpy = 150000, InitialJpy = 100000, Basis = "想定値",
            },
        };

        return new NetworkMasters(
            new[] { Ty2, Os1 },
            new[] { Equinix(), Colt(), DedicatedOnly() },
            methods, devices, all, circuits);
    }

    /// <summary>価格表の代わり。SKU 名と単価の辞書を返すだけ。</summary>
    private sealed class StubPrices : INetworkPriceLookup
    {
        private readonly Dictionary<string, decimal> _map;

        public StubPrices(params (string Sku, decimal Price)[] rows) =>
            _map = rows.ToDictionary(x => x.Sku, x => x.Price, StringComparer.OrdinalIgnoreCase);

        public List<string> Asked { get; } = new();

        public decimal? FindUnitPrice(string serviceCode, string skuName, int regionId, string currencyCode)
        {
            Asked.Add(skuName);
            return _map.TryGetValue(skuName, out var v) ? v : null;
        }
    }

    private static NetworkScenarioRequest Request(string device, string method,
        string? location = null, string? partner = null, decimal bandwidth = 1000) => new()
        {
            RegionId = 1, RegionName = "ap-northeast-1", CurrencyCode = "USD",
            DeviceCode = device, MethodCode = method,
            DxLocationCode = location, DxPartnerCode = partner,
            BandwidthMbps = bandwidth, MonthlyGb = 500, DeviceCount = 10,
            ConnectedHoursPerDay = 8, MessagesPerDevicePerDay = 1440, MessageSizeKb = 1,
        };

    // ---------------------------------------------------------------- 経路

    [Fact]
    public void 専用接続の経路はパートナー網とDXロケーションを通る()
    {
        var sim = new NetworkPathSimulator(BuildMasters(), new StubPrices());
        var r = sim.Simulate(Request("hq-pc", "dx-dedicated", "EqTY2", "equinix", 10000));

        Assert.Contains(r.Legs, l => l.LegKind == "端末");
        Assert.Contains(r.Legs, l => l.LegKind == "アクセス回線");
        Assert.Contains(r.Legs, l => l.LegKind == "パートナー網" && l.LegName.Contains("Equinix"));
        Assert.Contains(r.Legs, l => l.LegKind == "DX ロケーション" && l.LegName.Contains("TY2"));
        Assert.Contains(r.Legs, l => l.LegKind == "AWS");

        // 区間の番号は 1 から連番になる。
        Assert.Equal(Enumerable.Range(1, r.Legs.Count), r.Legs.Select(l => l.SeqNo));
    }

    [Fact]
    public void 往復遅延は端末と方式とロケーションの合計になる()
    {
        var sim = new NetworkPathSimulator(BuildMasters(), new StubPrices());

        var tokyo = sim.Simulate(Request("hq-pc", "dx-dedicated", "EqTY2", "equinix", 10000));
        var osaka = sim.Simulate(Request("hq-pc", "dx-dedicated", "EqOS1", "equinix", 10000));

        // 大阪のロケーションのほうが東京より遠い想定なので、合計も大きくなる。
        Assert.True(osaka.TotalRttMs > tokyo.TotalRttMs);
        Assert.Equal(HqPc.AssumedRttMs + 3 + Ty2.AssumedRttMs, tokyo.TotalRttMs);
    }

    [Fact]
    public void 拠点回線では契約帯域が経路の太さになる()
    {
        var sim = new NetworkPathSimulator(BuildMasters(), new StubPrices());
        var r = sim.Simulate(Request("hq-pc", "dx-dedicated", "EqTY2", "equinix", 10000));

        var access = r.Legs.Single(l => l.LegKind == "アクセス回線");
        Assert.Equal(10000m, access.BandwidthMbps);
        Assert.DoesNotContain(r.Findings, f => f.Title.Contains("細い区間"));
    }

    [Fact]
    public void 端末からの接続では端末の回線速度が経路の太さになる()
    {
        var sim = new NetworkPathSimulator(BuildMasters(), new StubPrices());

        // 契約帯域に大きな値を入れても、端末側の方式では使われない。
        var r = sim.Simulate(Request("ipad-corp", "internet-public", bandwidth: 10000));

        var access = r.Legs.Single(l => l.LegKind == "アクセス回線");
        Assert.Equal(IpadCorp.DownlinkMbps, access.BandwidthMbps);
        Assert.DoesNotContain(r.Findings, f => f.Title.Contains("細い区間"));
    }

    [Fact]
    public void 暗号化しない方式では指摘が出る()
    {
        var sim = new NetworkPathSimulator(BuildMasters(), new StubPrices());

        var dx = sim.Simulate(Request("hq-pc", "dx-dedicated", "EqTY2", "equinix", 10000));
        Assert.False(dx.IsFullyEncrypted);
        Assert.Contains(dx.Findings, f => f.Title.Contains("暗号化"));

        var vpn = sim.Simulate(Request("hq-pc", "s2s-vpn", bandwidth: 1000));
        Assert.True(vpn.IsFullyEncrypted);
        Assert.DoesNotContain(vpn.Findings, f => f.Title.Contains("暗号化"));
    }

    // ---------------------------------------------------------------- 到達性

    [Fact]
    public void 可否表で不可の組み合わせは不可と判定される()
    {
        var masters = BuildMasters(new DeviceMethodSupport
        {
            DeviceCode = "ipad-corp", MethodCode = "workspaces-dcv", SupportLevel = 0,
            ConditionNote = "iPad のネイティブクライアントは DCV に対応していない。",
            SourceUrl = "https://docs.aws.amazon.com/workspaces/latest/userguide/amazon-workspaces-ipad-client.html",
        });
        var sim = new NetworkPathSimulator(masters, new StubPrices());

        var r = sim.Simulate(Request("ipad-corp", "workspaces-dcv"));

        Assert.Equal("blocked", r.Verdict);
        var f = Assert.Single(r.Findings, x => x.Level == NetworkFindingLevel.Blocker);
        Assert.Contains("DCV", f.Detail);
        Assert.NotNull(f.SourceUrl);
    }

    [Fact]
    public void 可否表で条件付きの組み合わせは条件付きになる()
    {
        var masters = BuildMasters(new DeviceMethodSupport
        {
            DeviceCode = "ipad-corp", MethodCode = "client-vpn", SupportLevel = 1,
            ConditionNote = "AWS 提供クライアントは Windows / macOS / Linux 専用。",
        });
        var sim = new NetworkPathSimulator(masters, new StubPrices());

        var r = sim.Simulate(Request("ipad-corp", "client-vpn"));

        Assert.Equal("conditional", r.Verdict);
        Assert.Contains(r.Findings, f => f.Level == NetworkFindingLevel.Warning && f.Detail.Contains("Windows"));
    }

    [Fact]
    public void ホスト型接続の上限を超えると不可になる()
    {
        var sim = new NetworkPathSimulator(BuildMasters(), new StubPrices());

        // Colt は記号 G なので上限 10 Gbps。
        var ok = sim.Simulate(Request("hq-pc", "dx-hosted", "EqTY2", "colt", 10000));
        Assert.DoesNotContain(ok.Findings, f => f.Title.Contains("上限"));

        var ng = sim.Simulate(Request("hq-pc", "dx-hosted", "EqTY2", "colt", 25000));
        Assert.Equal("blocked", ng.Verdict);
        Assert.Contains(ng.Findings, f => f.Title.Contains("上限") && f.Level == NetworkFindingLevel.Blocker);
    }

    [Fact]
    public void 記号Fのパートナーなら25Gbpsまで通る()
    {
        var sim = new NetworkPathSimulator(BuildMasters(), new StubPrices());
        var r = sim.Simulate(Request("hq-pc", "dx-hosted", "EqTY2", "equinix", 25000));

        Assert.DoesNotContain(r.Findings, f => f.Title.Contains("上限"));
    }

    [Fact]
    public void 専用接続に対応しないパートナーでは不可になる()
    {
        var sim = new NetworkPathSimulator(BuildMasters(), new StubPrices());
        var r = sim.Simulate(Request("hq-pc", "dx-dedicated", "EqTY2", "arteria", 10000));

        // この試験用パートナーは専用接続に対応しているので通る。
        Assert.DoesNotContain(r.Findings, f => f.Title.Contains("専用接続に対応していません"));

        // ホスト型は提供していないので止まる。
        var hosted = sim.Simulate(Request("hq-pc", "dx-hosted", "EqTY2", "arteria", 1000));
        Assert.Equal("blocked", hosted.Verdict);
        Assert.Contains(hosted.Findings, f => f.Title.Contains("ホスト型接続を提供していません"));
    }

    [Fact]
    public void パートナーが対応しないロケーションは不可になる()
    {
        var sim = new NetworkPathSimulator(BuildMasters(), new StubPrices());

        // Colt は試験用マスターでは TY2 のみ。大阪を選ぶと止まる。
        var r = sim.Simulate(Request("hq-pc", "dx-hosted", "EqOS1", "colt", 1000));

        Assert.Equal("blocked", r.Verdict);
        Assert.Contains(r.Findings, f => f.Title.Contains("対応していません"));
    }

    [Theory]
    [InlineData(1000, false)]
    [InlineData(10000, false)]
    [InlineData(100000, false)]
    [InlineData(500, true)]
    [InlineData(2000, true)]
    public void 専用接続のポート速度は1G10G100Gだけ(int mbps, bool blocked)
    {
        var sim = new NetworkPathSimulator(BuildMasters(), new StubPrices());
        var r = sim.Simulate(Request("hq-pc", "dx-dedicated", "EqTY2", "equinix", mbps));

        Assert.Equal(blocked, r.Findings.Any(f => f.Title.Contains("ポート速度")));
    }

    [Fact]
    public void 社外の端末で専用線を選ぶと注意が出る()
    {
        var sim = new NetworkPathSimulator(BuildMasters(), new StubPrices());
        var r = sim.Simulate(Request("ipad-corp", "dx-dedicated", "EqTY2", "equinix", 10000));

        Assert.Contains(r.Findings, f => f.Title.Contains("社外の端末"));
    }

    [Theory]
    [InlineData(50, NetworkFindingLevel.Info)]
    [InlineData(150, NetworkFindingLevel.Warning)]
    [InlineData(300, NetworkFindingLevel.Warning)]
    [InlineData(400, NetworkFindingLevel.Blocker)]
    public void PCoIPの遅延はAWSのしきい値で判定する(int deviceRtt, NetworkFindingLevel expected)
    {
        var device = Device("slow", "試験端末", "タブレット", 100, 50, deviceRtt, false);
        var masters = new NetworkMasters(
            new[] { Ty2 }, new[] { Equinix() },
            new[] { WsPcoip, WsDcv },
            new[] { device },
            new[]
            {
                new DeviceMethodSupport { DeviceCode = "slow", MethodCode = "workspaces-pcoip", SupportLevel = 2 },
                new DeviceMethodSupport { DeviceCode = "slow", MethodCode = "workspaces-dcv", SupportLevel = 2 },
            },
            Array.Empty<CircuitCostAssumption>());

        var sim = new NetworkPathSimulator(masters, new StubPrices());
        var r = sim.Simulate(Request("slow", "workspaces-pcoip"));

        var finding = Assert.Single(r.Findings, f => f.Title.Contains("PCoIP の往復遅延"));
        Assert.Equal(expected, finding.Level);
    }

    [Theory]
    [InlineData(200, NetworkFindingLevel.Info)]
    [InlineData(300, NetworkFindingLevel.Warning)]
    [InlineData(450, NetworkFindingLevel.Blocker)]
    public void DCVの遅延はPCoIPより緩いしきい値で判定する(int deviceRtt, NetworkFindingLevel expected)
    {
        var device = Device("slow", "試験端末", "社外端末", 100, 50, deviceRtt, false);
        var masters = new NetworkMasters(
            new[] { Ty2 }, new[] { Equinix() },
            new[] { WsDcv }, new[] { device },
            new[] { new DeviceMethodSupport { DeviceCode = "slow", MethodCode = "workspaces-dcv", SupportLevel = 2 } },
            Array.Empty<CircuitCostAssumption>());

        var sim = new NetworkPathSimulator(masters, new StubPrices());
        var r = sim.Simulate(Request("slow", "workspaces-dcv"));

        var finding = Assert.Single(r.Findings, f => f.Title.Contains("DCV の往復遅延"));
        Assert.Equal(expected, finding.Level);
    }

    // ---------------------------------------------------------------- IoT

    [Fact]
    public void IoTのメッセージが128KBを超えると不可になる()
    {
        var sim = new NetworkPathSimulator(BuildMasters(), new StubPrices());
        var req = Request("iot-wifi", "iot-mqtt-tls");
        req.MessageSizeKb = 200;

        var r = sim.Simulate(req);

        Assert.Equal("blocked", r.Verdict);
        Assert.Contains(r.Findings, f => f.Title.Contains("メッセージが大きすぎます"));
    }

    [Fact]
    public void IoTのメッセージ課金は5KB単位で数える()
    {
        var prices = new StubPrices(("APN1-Messages", 0.00000096m), ("APN1-ConnectionMinutes", 0.000000096m));
        var sim = new NetworkPathSimulator(BuildMasters(), prices);

        var req = Request("iot-wifi", "iot-mqtt-tls");
        req.DeviceCount = 100;
        req.MessagesPerDevicePerDay = 1000;
        req.MessageSizeKb = 12;      // 5 KB 単位で 3 ブロック

        var r = sim.Simulate(req);

        var msg = Assert.Single(r.Costs, c => c.SkuName == "APN1-Messages");
        Assert.Equal(100m * 1000m * 30m * 3m, msg.Quantity);
        Assert.Contains(r.Findings, f => f.Title.Contains("課金の刻み"));
    }

    [Fact]
    public void 上り帯域が足りないIoT構成では注意が出る()
    {
        var sim = new NetworkPathSimulator(BuildMasters(), new StubPrices());

        var req = Request("iot-lte", "iot-mqtt-tls");
        req.DeviceCount = 5000;
        req.MessagesPerDevicePerDay = 86400;   // 1 秒に 1 件
        req.MessageSizeKb = 1;

        var r = sim.Simulate(req);

        Assert.Contains(r.Findings, f => f.Title.Contains("上り帯域が足りません"));
    }

    [Fact]
    public void VPCエンドポイントは10万台を超えると注意が出る()
    {
        var sim = new NetworkPathSimulator(BuildMasters(), new StubPrices());

        var few = Request("iot-wifi", "iot-privatelink", "EqTY2", "equinix", 1000);
        few.DeviceCount = 50_000;
        Assert.DoesNotContain(sim.Simulate(few).Findings, f => f.Title.Contains("同時接続数"));

        var many = Request("iot-wifi", "iot-privatelink", "EqTY2", "equinix", 1000);
        many.DeviceCount = 150_000;
        Assert.Contains(sim.Simulate(many).Findings, f => f.Title.Contains("同時接続数"));
    }

    [Fact]
    public void VPCエンドポイントではキープアライブの注意が必ず出る()
    {
        var sim = new NetworkPathSimulator(BuildMasters(), new StubPrices());
        var r = sim.Simulate(Request("iot-wifi", "iot-privatelink", "EqTY2", "equinix", 1000));

        Assert.Contains(r.Findings, f => f.Title.Contains("キープアライブ"));
    }

    // ---------------------------------------------------------------- 費用

    [Fact]
    public void 専用接続の費用はロケーション別のSKUから引く()
    {
        var prices = new StubPrices(
            ("APN1-EqTY2-PortUsage:10G", 2.142m),
            ("APN1-EqTY2-DataXfer-Out", 0.041m));
        var sim = new NetworkPathSimulator(BuildMasters(), prices);

        var r = sim.Simulate(Request("hq-pc", "dx-dedicated", "EqTY2", "equinix", 10000));

        var port = Assert.Single(r.Costs, c => c.SkuName == "APN1-EqTY2-PortUsage:10G");
        Assert.Equal(2.142m * 730m, port.MonthlyCost);
        Assert.False(port.IsAssumed);

        var dto = Assert.Single(r.Costs, c => c.SkuName == "APN1-EqTY2-DataXfer-Out");
        Assert.Equal(0.041m * 500m, dto.MonthlyCost);

        // 回線側は想定値なので印が付く。
        Assert.All(r.Costs.Where(c => c.Payer == "回線事業者"), c => Assert.True(c.IsAssumed));
        Assert.True(r.CircuitMonthlyJpy > 0);
    }

    [Fact]
    public void 冗長構成にするとポート数と回線数が2倍になる()
    {
        var prices = new StubPrices(("APN1-EqTY2-PortUsage:10G", 2.142m));
        var sim = new NetworkPathSimulator(BuildMasters(), prices);

        var single = sim.Simulate(Request("hq-pc", "dx-dedicated", "EqTY2", "equinix", 10000));
        var dualRequest = Request("hq-pc", "dx-dedicated", "EqTY2", "equinix", 10000);
        dualRequest.Redundancy = NetworkRedundancy.ActiveActive;
        var dual = sim.Simulate(dualRequest);

        var a = single.Costs.Single(c => c.SkuName == "APN1-EqTY2-PortUsage:10G").MonthlyCost;
        var b = dual.Costs.Single(c => c.SkuName == "APN1-EqTY2-PortUsage:10G").MonthlyCost;
        Assert.Equal(a * 2, b);
        Assert.Equal(single.CircuitMonthlyJpy * 2, dual.CircuitMonthlyJpy);
    }

    [Fact]
    public void ホスト型接続は要求帯域以上でいちばん近い速度のSKUを使う()
    {
        var prices = new StubPrices(("APN1-EqTY2-HCPortUsage:500M", 0.19m));
        var sim = new NetworkPathSimulator(BuildMasters(), prices);

        var r = sim.Simulate(Request("hq-pc", "dx-hosted", "EqTY2", "colt", 400));

        // 400 Mbps は 400M の段があるので 400M を選ぶ。
        Assert.Contains(prices.Asked, s => s == "APN1-EqTY2-HCPortUsage:400M");
    }

    [Theory]
    [InlineData(50, "50M")]
    [InlineData(80, "100M")]
    [InlineData(1000, "1G")]
    [InlineData(1500, "2G")]
    [InlineData(10000, "10G")]
    [InlineData(20000, "25G")]
    public void ホスト型接続の速度ラベル(decimal mbps, string expected) =>
        Assert.Equal(expected, NetworkPathSimulator.HostedSpeedLabel(mbps));

    [Theory]
    [InlineData(1000, "1G")]
    [InlineData(10000, "10G")]
    [InlineData(100000, "100G")]
    [InlineData(2000, null)]
    public void 専用接続の速度ラベル(decimal mbps, string? expected) =>
        Assert.Equal(expected, NetworkPathSimulator.DedicatedSpeedLabel(mbps));

    [Fact]
    public void 価格表に無いSKUは想定扱いになり金額は0になる()
    {
        var sim = new NetworkPathSimulator(BuildMasters(), new StubPrices());
        var r = sim.Simulate(Request("hq-pc", "dx-dedicated", "EqTY2", "equinix", 10000));

        var port = Assert.Single(r.Costs, c => c.SkuName == "APN1-EqTY2-PortUsage:10G");
        Assert.True(port.IsAssumed);
        Assert.Equal(0m, port.MonthlyCost);
        Assert.Contains("更新", port.Basis);
    }

    [Fact]
    public void ClientVPNはエンドポイントと接続時間とEIPを積む()
    {
        var prices = new StubPrices(
            ("APN1-ClientVPN-EndpointHours", 0.15m),
            ("APN1-ClientVPN-ConnectionHours", 0.05m),
            ("APN1-PublicIPv4:InUseAddress", 0.005m),
            ("APN1-DataTransfer-Out-Bytes", 0.114m));
        var sim = new NetworkPathSimulator(BuildMasters(), prices);

        var req = Request("ipad-corp", "client-vpn");
        req.DeviceCount = 50;
        req.ConnectedHoursPerDay = 8;
        var r = sim.Simulate(req);

        var endpoint = Assert.Single(r.Costs, c => c.SkuName == "APN1-ClientVPN-EndpointHours");
        Assert.Equal(0.15m * 730m, endpoint.MonthlyCost);

        var conn = Assert.Single(r.Costs, c => c.SkuName == "APN1-ClientVPN-ConnectionHours");
        Assert.Equal(50m * 8m * 30m, conn.Quantity);
        Assert.Equal(0.05m * 50m * 8m * 30m, conn.MonthlyCost);

        Assert.Contains(r.Costs, c => c.SkuName == "APN1-PublicIPv4:InUseAddress");

        // タブレットなのでモバイル回線の想定費用も積む。
        Assert.Contains(r.Costs, c => c.Payer == "回線事業者" && c.ItemName.Contains("通信費"));
    }

    [Fact]
    public void VerifiedAccessは価格APIに無いので想定扱いにする()
    {
        var sim = new NetworkPathSimulator(BuildMasters(
            new DeviceMethodSupport { DeviceCode = "ipad-corp", MethodCode = "verified-access", SupportLevel = 2 }),
            new StubPrices());

        var masters = new NetworkMasters(
            new[] { Ty2 }, new[] { Equinix() },
            new[] { Method("verified-access", "AWS Verified Access", "ゼロトラスト", 0, 10) },
            new[] { IpadCorp },
            new[] { new DeviceMethodSupport { DeviceCode = "ipad-corp", MethodCode = "verified-access", SupportLevel = 2 } },
            Array.Empty<CircuitCostAssumption>());

        var r = new NetworkPathSimulator(masters, new StubPrices())
            .Simulate(Request("ipad-corp", "verified-access"));

        Assert.All(r.Costs.Where(c => c.Payer == "AWS"), c =>
        {
            Assert.True(c.IsAssumed);
            Assert.Contains("verified-access", c.Basis ?? string.Empty);
        });
        Assert.Equal(NetworkPathSimulator.VerifiedAccessHourlyUsd * 730m,
            r.Costs.First(c => c.ItemName.Contains("アプリケーション時間")).MonthlyCost);
    }

    [Fact]
    public void AWSと回線事業者の合計は別々に集計される()
    {
        var prices = new StubPrices(
            ("APN1-EqTY2-PortUsage:10G", 2m),
            ("APN1-EqTY2-DataXfer-Out", 0.04m));
        var sim = new NetworkPathSimulator(BuildMasters(), prices);

        var r = sim.Simulate(Request("hq-pc", "dx-dedicated", "EqTY2", "equinix", 10000));

        Assert.Equal(r.Costs.Where(c => c.Payer == "AWS").Sum(c => c.MonthlyCost), r.AwsMonthly);
        Assert.Equal(r.Costs.Where(c => c.Payer == "回線事業者").Sum(c => c.MonthlyCost), r.CircuitMonthlyJpy);
        Assert.All(r.Costs.Where(c => c.Payer == "AWS"), c => Assert.Equal("USD", c.CurrencyCode));
        Assert.All(r.Costs.Where(c => c.Payer == "回線事業者"), c => Assert.Equal("JPY", c.CurrencyCode));
    }

    [Fact]
    public void 費用の明細には根拠が入る()
    {
        var prices = new StubPrices(("APN1-EqTY2-PortUsage:10G", 2m));
        var sim = new NetworkPathSimulator(BuildMasters(), prices);

        var r = sim.Simulate(Request("hq-pc", "dx-dedicated", "EqTY2", "equinix", 10000));

        Assert.All(r.Costs, c => Assert.False(string.IsNullOrWhiteSpace(c.Basis)));
        Assert.Equal(Enumerable.Range(1, r.Costs.Count), r.Costs.Select(c => c.SeqNo));
    }

    // ---------------------------------------------------------------- マスターの絞り込み

    [Fact]
    public void ロケーションに対応するパートナーだけ返す()
    {
        var masters = BuildMasters();

        var ty2 = masters.PartnersAt("EqTY2");
        Assert.Equal(3, ty2.Count);

        var os1 = masters.PartnersAt("EqOS1");
        Assert.Single(os1);
        Assert.Equal("equinix", os1[0].PartnerCode);
    }

    [Fact]
    public void ホスト型だけで絞るとホスト型非対応のパートナーは出ない()
    {
        var masters = BuildMasters();
        var hosted = masters.PartnersAt("EqTY2", hostedOnly: true);

        Assert.Equal(2, hosted.Count);
        Assert.DoesNotContain(hosted, p => p.PartnerCode == "arteria");
    }

    [Fact]
    public void 想定費用は要求帯域以上でいちばん近いものを選ぶ()
    {
        var masters = BuildMasters();

        Assert.Equal(280000m, masters.FindCircuit("dx-access-tokyo", 500)!.MonthlyJpy);
        Assert.Equal(280000m, masters.FindCircuit("dx-access-tokyo", 1000)!.MonthlyJpy);
        Assert.Equal(900000m, masters.FindCircuit("dx-access-tokyo", 1001)!.MonthlyJpy);

        // 上限を超える要求は最大の行に寄せる。
        Assert.Equal(900000m, masters.FindCircuit("dx-access-tokyo", 100000)!.MonthlyJpy);
        Assert.Null(masters.FindCircuit("not-exist", 100));
    }

    [Fact]
    public void 知らないデバイスや方式を指定すると例外になる()
    {
        var sim = new NetworkPathSimulator(BuildMasters(), new StubPrices());

        Assert.Throws<InvalidOperationException>(() => sim.Simulate(Request("unknown", "internet-public")));
        Assert.Throws<InvalidOperationException>(() => sim.Simulate(Request("hq-pc", "unknown")));
    }
}
