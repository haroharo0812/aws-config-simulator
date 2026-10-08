using AwsConfigSim.Core.Models;

namespace AwsConfigSim.Core.Network;

/// <summary>
/// 機能 (7)：接続元・接続方式・ロケーション・パートナーから、
/// 経路の区間・到達性・月額費用を組み立てる。
///
/// 費用は可能なかぎり AWS Price List から取り込んだ実データを使い、
/// 価格 API に載らないもの (回線事業者の料金など) だけを想定値として扱う。
/// 想定値は <see cref="NetworkCostItem.IsAssumed"/> に印を付け、画面でも明示する。
/// </summary>
public sealed class NetworkPathSimulator
{
    private readonly NetworkMasters _masters;
    private readonly INetworkPriceLookup _prices;

    public NetworkPathSimulator(NetworkMasters masters, INetworkPriceLookup prices)
    {
        _masters = masters;
        _prices = prices;
    }

    /// <summary>月の時間数。AWS の時間課金はこの値で月額に直す。</summary>
    public const decimal HoursPerMonth = 730m;

    /// <summary>IoT Core のメッセージ課金の刻み (KB)。</summary>
    public const decimal IotMeteringKb = 5m;

    /// <summary>IoT Core が扱えるメッセージの上限 (KB)。</summary>
    public const decimal IotMaxMessageKb = 128m;

    /// <summary>AWS Verified Access のアプリケーション時間単価 (USD)。価格 API に無いため公開ページの値。</summary>
    public const decimal VerifiedAccessHourlyUsd = 0.27m;

    /// <summary>AWS Verified Access のデータ処理単価 (USD/GB)。</summary>
    public const decimal VerifiedAccessPerGbUsd = 0.02m;

    private const string VerifiedAccessSource = "https://aws.amazon.com/verified-access/pricing/";
    private const string WorkSpacesNetworkSource =
        "https://docs.aws.amazon.com/workspaces/latest/adminguide/workspaces-network-requirements.html";

    public NetworkScenarioResult Simulate(NetworkScenarioRequest request)
    {
        var device = _masters.FindDevice(request.DeviceCode)
            ?? throw new InvalidOperationException($"デバイス種別が見つかりません: {request.DeviceCode}");
        var method = _masters.FindMethod(request.MethodCode)
            ?? throw new InvalidOperationException($"接続方式が見つかりません: {request.MethodCode}");

        var location = _masters.FindLocation(request.DxLocationCode);
        var partner = _masters.FindPartner(request.DxPartnerCode);
        var partnerLocation = partner?.Locations.FirstOrDefault(l =>
            location is not null &&
            string.Equals(l.LocationCode, location.LocationCode, StringComparison.OrdinalIgnoreCase));

        var result = new NetworkScenarioResult
        {
            Request = request,
            Device = device,
            Method = method,
            Location = location,
            Partner = partner,
            PartnerLocation = partnerLocation,
        };

        BuildLegs(result);
        Evaluate(result);
        BuildCosts(result);

        for (var i = 0; i < result.Legs.Count; i++) result.Legs[i].SeqNo = i + 1;
        for (var i = 0; i < result.Costs.Count; i++) result.Costs[i].SeqNo = i + 1;

        return result;
    }

    // ---------------------------------------------------------------- 経路

    private void BuildLegs(NetworkScenarioResult r)
    {
        var req = r.Request;
        var device = r.Device!;
        var method = r.Method!;

        Add(r, device.DeviceNameJa, "端末", device.Summary, 0, 0, false, false);

        // 拠点をまるごと AWS につなぐ方式では、アクセス回線の太さは契約帯域そのもの。
        // 端末 1 台の LAN 速度ではなく契約帯域で見ないと、意味のない細りの警告が出る。
        var accessBandwidth = EffectiveAccessMbps(req, device, method);
        var siteCircuit = IsSiteCircuit(method);

        Add(r, device.AccessName, "アクセス回線",
            siteCircuit
                ? $"拠点の契約帯域 {Fmt(req.BandwidthMbps)} Mbps (端末側は下り {Fmt(device.DownlinkMbps)} / 上り {Fmt(device.UplinkMbps)} Mbps の想定)"
                : $"下り {Fmt(device.DownlinkMbps)} Mbps / 上り {Fmt(device.UplinkMbps)} Mbps (想定)",
            device.AssumedRttMs, accessBandwidth, EncryptsPayload(method), true);

        switch (method.MethodCode)
        {
            case "dx-dedicated":
            case "dx-hosted":
            case "s2s-vpn-over-dx":
                BuildDxLegs(r);
                break;

            case "s2s-vpn":
            case "s2s-vpn-lbt":
                // IPsec トンネルがこの区間の上を通るので、運ばれるデータは暗号化されている。
                Add(r, "インターネット (拠点ルーター経由)", "インターネット",
                    "経路は ISP 任せのため遅延と品質は保証されない", method.AssumedRttMs * 0.5m,
                    accessBandwidth, true, true);
                Add(r, "IPsec トンネル", "VPN",
                    $"{method.Transport} / {method.Encryption}。1 トンネル最大 {Fmt(method.MaxMbps)} Mbps",
                    method.AssumedRttMs * 0.5m, method.MaxMbps, true, true);
                Add(r, "Virtual Private Gateway / Transit Gateway", "AWS",
                    "VPC へ到達", 0, 0, true, false);
                break;

            case "client-vpn":
                Add(r, "インターネット", "インターネット",
                    "利用者の回線から AWS まで", method.AssumedRttMs * 0.6m, accessBandwidth, true, true);
                Add(r, "Client VPN エンドポイント", "VPN",
                    $"{method.Transport} / {method.Encryption}", method.AssumedRttMs * 0.4m, 0, true, true);
                Add(r, "関連付けたサブネット (VPC)", "AWS", "VPC と社内網へ到達", 0, 0, true, false);
                break;

            case "verified-access":
                Add(r, "インターネット", "インターネット",
                    "ブラウザーから HTTPS で到達", method.AssumedRttMs * 0.6m, accessBandwidth, true, true);
                Add(r, "Verified Access エンドポイント", "ゼロトラスト",
                    "リクエストごとに利用者と端末の状態を評価", method.AssumedRttMs * 0.4m, 0, true, true);
                Add(r, "業務アプリケーション (ALB / NLB)", "AWS", "アプリへ到達", 0, 0, true, false);
                break;

            case "cloudfront":
                Add(r, "インターネット (国内エッジまで)", "インターネット",
                    "最寄りのエッジロケーションで TLS を終端", method.AssumedRttMs, accessBandwidth, true, true);
                Add(r, "CloudFront エッジ (日本)", "AWS", "キャッシュヒット時はここで応答", 0, 0, true, false);
                Add(r, "AWS バックボーン → オリジン", "AWS",
                    "インターネットを経由せずオリジンへ運ぶ", 0, 0, true, false);
                break;

            case "workspaces-pcoip":
            case "workspaces-dcv":
                Add(r, "インターネット", "インターネット",
                    $"{method.Transport}。VPC 内への VPN では接続できず、パブリック IP への到達が必要",
                    0, accessBandwidth, true, true);
                Add(r, "WorkSpaces ストリーミングゲートウェイ", "AWS",
                    method.MethodCode == "workspaces-dcv"
                        ? "UDP (QUIC) を優先し、通らない場合は TCP に落ちる"
                        : "PCoIP で画面を転送する",
                    0, 0, true, false);
                Add(r, "WorkSpace (仮想デスクトップ)", "AWS", "デスクトップ本体", 0, 0, true, false);
                break;

            case "iot-privatelink":
                BuildDxLegs(r, privateIot: true);
                Add(r, "IoT Core VPC エンドポイント", "AWS",
                    "インターフェイス型エンドポイント (com.amazonaws.<region>.iot.data)",
                    method.AssumedRttMs, 0, true, false);
                break;

            case "iot-lorawan":
                Add(r, "LoRaWAN 無線区間", "無線",
                    "センサー → LoRaWAN ゲートウェイ。データレートは数十 kbps 以下",
                    device.AssumedRttMs * 0.5m, device.UplinkMbps, true, true);
                Add(r, "LoRaWAN ゲートウェイ", "ゲートウェイ",
                    "LNS は WSS、CUPS は HTTPS で AWS に接続", 10, 0, true, true);
                Add(r, "AWS IoT Core for LoRaWAN", "AWS",
                    "ネットワークサーバー → ルールエンジン", 0, 0, true, false);
                break;

            case "iot-greengrass":
                Add(r, "IoT Greengrass ゲートウェイ", "ゲートウェイ",
                    "現場で集約・前処理し、回線断の間もローカルで動く", 2, 0, true, true);
                Add(r, "インターネット", "インターネット",
                    "MQTT over TLS (TCP 8883)", method.AssumedRttMs, accessBandwidth, true, true);
                Add(r, "AWS IoT Core", "AWS", "メッセージブローカー → ルールエンジン", 0, 0, true, false);
                break;

            default:   // internet-public, iot-mqtt-*, iot-https
                Add(r, "インターネット", "インターネット", method.Transport,
                    method.AssumedRttMs, accessBandwidth, true, true);
                Add(r, method.Category == "IoT" ? "AWS IoT Core エンドポイント" : "AWS パブリックエンドポイント",
                    "AWS", method.Transport, 0, 0, true, false);
                break;
        }
    }

    /// <summary>Direct Connect を通る経路の区間を足す。</summary>
    private void BuildDxLegs(NetworkScenarioResult r, bool privateIot = false)
    {
        var req = r.Request;
        var method = r.Method!;
        var location = r.Location;
        var partner = r.Partner;
        var partnerLocation = r.PartnerLocation;

        var hosted = method.MethodCode == "dx-hosted" ||
                     (privateIot && partnerLocation is { HostedMaxMbps: > 0 });

        if (partner is not null)
        {
            var capacity = partnerLocation is null ? "対応状況が未確認"
                : partnerLocation.HostedMaxMbps > 0
                    ? $"ホスト型接続 最大 {Fmt(partnerLocation.HostedMaxMbps)} Mbps"
                    : "専用接続のみ";
            Add(r, $"{partner.PartnerNameJa} の回線", "パートナー網",
                $"{partner.PartnerKind} / {capacity}", 3, req.BandwidthMbps, false, true);
        }

        if (location is not null)
        {
            Add(r, location.LocationNameJa, "DX ロケーション",
                hosted
                    ? $"パートナーのポートから分割された {Fmt(req.BandwidthMbps)} Mbps を受け取る"
                    : $"自社ルーターと AWS を {Fmt(req.BandwidthMbps)} Mbps の物理ポートで相互接続",
                location.AssumedRttMs, req.BandwidthMbps, false, true);
        }

        if (method.MethodCode == "s2s-vpn-over-dx")
        {
            Add(r, "IPsec トンネル (パブリック VIF 上)", "VPN",
                $"{method.Encryption}。1 トンネル最大 {Fmt(method.MaxMbps)} Mbps",
                method.AssumedRttMs, method.MaxMbps, true, true);
        }

        Add(r, privateIot ? "VPC (Direct Connect Gateway 経由)" : "Virtual Private Gateway / Transit Gateway",
            "AWS", "VPC へ到達", 0, 0, method.MethodCode == "s2s-vpn-over-dx", false);
    }

    /// <summary>拠点をまるごとつなぐ方式か。帯域の入力が「拠点の契約帯域」として効くのはこの場合だけ。</summary>
    public static bool IsSiteCircuit(ConnectionMethod method) =>
        method.NeedsDxLocation || method.MethodCode is "s2s-vpn" or "s2s-vpn-lbt";

    /// <summary>
    /// アクセス回線として見るべき帯域。
    /// 拠点回線なら契約帯域、端末からの接続ならその端末の回線速度。
    /// 端末側の方式で契約帯域を混ぜると、ありもしない細りの警告が出てしまう。
    /// </summary>
    public static decimal EffectiveAccessMbps(
        NetworkScenarioRequest req, DeviceProfile device, ConnectionMethod method) =>
        IsSiteCircuit(method)
            ? req.BandwidthMbps
            : method.Category == "IoT" ? device.UplinkMbps : device.DownlinkMbps;

    /// <summary>
    /// その接続方式がデータそのものを暗号化するか。
    /// アクセス回線のような物理区間は、上に載る方式が暗号化していれば暗号化された通信を運ぶ。
    /// </summary>
    public static bool EncryptsPayload(ConnectionMethod method) =>
        !method.Encryption.StartsWith("なし", StringComparison.Ordinal);

    private static void Add(NetworkScenarioResult r, string name, string kind, string? detail,
                            decimal rtt, decimal bandwidth, bool encrypted, bool assumed) =>
        r.Legs.Add(new NetworkLeg
        {
            LegName = name,
            LegKind = kind,
            Detail = detail,
            RttMs = rtt,
            BandwidthMbps = bandwidth,
            IsEncrypted = encrypted,
            IsAssumed = assumed,
        });

    // ---------------------------------------------------------------- 判定

    private void Evaluate(NetworkScenarioResult r)
    {
        var req = r.Request;
        var device = r.Device!;
        var method = r.Method!;

        // 1. デバイスと接続方式の組み合わせ
        var support = _masters.FindSupport(device.DeviceCode, method.MethodCode);
        if (support is null)
        {
            r.Findings.Add(new NetworkFinding
            {
                Level = NetworkFindingLevel.Warning,
                Title = "対応可否が登録されていません",
                Detail = $"{device.DeviceNameJa} と {method.MethodNameJa} の組み合わせは可否表にありません。実機で確認してください。",
                IsAssumed = true,
            });
        }
        else if (support.SupportLevel == 0)
        {
            r.Findings.Add(new NetworkFinding
            {
                Level = NetworkFindingLevel.Blocker,
                Title = $"{method.MethodNameJa} は {device.DeviceNameJa} では使えません",
                Detail = support.ConditionNote ?? string.Empty,
                SourceUrl = support.SourceUrl,
                IsAssumed = support.IsAssumed,
            });
        }
        else if (support.SupportLevel == 1)
        {
            r.Findings.Add(new NetworkFinding
            {
                Level = NetworkFindingLevel.Warning,
                Title = $"{method.MethodNameJa} は条件付きで使えます",
                Detail = support.ConditionNote ?? string.Empty,
                SourceUrl = support.SourceUrl,
                IsAssumed = support.IsAssumed,
            });
        }

        // 2. Direct Connect の前提
        if (method.NeedsDxLocation)
        {
            if (r.Location is null)
            {
                r.Findings.Add(new NetworkFinding
                {
                    Level = NetworkFindingLevel.Blocker,
                    Title = "DX ロケーションが選ばれていません",
                    Detail = $"{method.MethodNameJa} には接続するロケーションの指定が要ります。",
                });
            }

            if (r.Partner is not null && r.PartnerLocation is null && r.Location is not null)
            {
                r.Findings.Add(new NetworkFinding
                {
                    Level = NetworkFindingLevel.Blocker,
                    Title = $"{r.Partner.PartnerNameJa} は {r.Location.LocationNameJa} に対応していません",
                    Detail = "AWS 公式のパートナー表に、この組み合わせの記載がありません。別のロケーションかパートナーを選んでください。",
                    SourceUrl = "https://aws.amazon.com/jp/directconnect/partners/",
                });
            }

            if (r.PartnerLocation is not null)
            {
                if (method.MethodCode == "dx-hosted")
                {
                    if (r.PartnerLocation.HostedMaxMbps <= 0)
                    {
                        r.Findings.Add(new NetworkFinding
                        {
                            Level = NetworkFindingLevel.Blocker,
                            Title = $"{r.Partner!.PartnerNameJa} はこのロケーションでホスト型接続を提供していません",
                            Detail = "このロケーションでは専用接続のみの対応です。専用接続を選ぶか、ホスト型に対応したパートナーを選んでください。",
                            SourceUrl = "https://aws.amazon.com/jp/directconnect/partners/",
                        });
                    }
                    else if (req.BandwidthMbps > r.PartnerLocation.HostedMaxMbps)
                    {
                        r.Findings.Add(new NetworkFinding
                        {
                            Level = NetworkFindingLevel.Blocker,
                            Title = "ホスト型接続の上限を超えています",
                            Detail = $"{r.Partner!.PartnerNameJa} が {r.Location!.LocationNameJa} で提供できるのは最大 "
                                   + $"{Fmt(r.PartnerLocation.HostedMaxMbps)} Mbps です "
                                   + $"(容量記号 {r.PartnerLocation.CapacitySymbol})。要求は {Fmt(req.BandwidthMbps)} Mbps。",
                            SourceUrl = "https://aws.amazon.com/jp/directconnect/partners/",
                        });
                    }
                }

                if (method.MethodCode is "dx-dedicated" or "s2s-vpn-over-dx" && !r.PartnerLocation.SupportsDedicated)
                {
                    r.Findings.Add(new NetworkFinding
                    {
                        Level = NetworkFindingLevel.Blocker,
                        Title = $"{r.Partner!.PartnerNameJa} はこのロケーションで専用接続に対応していません",
                        Detail = "ホスト型接続を選ぶか、専用接続に対応したパートナーを選んでください。",
                        SourceUrl = "https://aws.amazon.com/jp/directconnect/partners/",
                    });
                }
            }

            if (method.MethodCode is "dx-dedicated" or "s2s-vpn-over-dx" &&
                req.BandwidthMbps is not (1000m or 10000m or 100000m))
            {
                r.Findings.Add(new NetworkFinding
                {
                    Level = NetworkFindingLevel.Blocker,
                    Title = "専用接続のポート速度が選べない値です",
                    Detail = $"専用接続は 1 Gbps / 10 Gbps / 100 Gbps のいずれかです。要求は {Fmt(req.BandwidthMbps)} Mbps。"
                           + "細かい帯域が必要ならホスト型接続を選んでください。",
                    SourceUrl = "https://aws.amazon.com/jp/directconnect/",
                });
            }

            if (!device.IsCorporateNet && method.MethodCode != "iot-privatelink")
            {
                r.Findings.Add(new NetworkFinding
                {
                    Level = NetworkFindingLevel.Warning,
                    Title = "社外の端末から Direct Connect には直接のれません",
                    Detail = $"{device.DeviceNameJa} は社外のインターネット回線を使う前提です。"
                           + "いったん社内網に入る経路 (リモートアクセス VPN や仮想デスクトップ) が別に要ります。",
                    IsAssumed = true,
                });
            }
        }

        // 3. 帯域
        if (method.MaxMbps > 0 && req.BandwidthMbps > method.MaxMbps)
        {
            r.Findings.Add(new NetworkFinding
            {
                Level = NetworkFindingLevel.Warning,
                Title = "接続方式の上限帯域を超えています",
                Detail = $"{method.MethodNameJa} の上限は {Fmt(method.MaxMbps)} Mbps です。"
                       + "複数の接続を束ねる (ECMP / LAG) か、より太い方式に変えてください。",
                SourceUrl = method.DocUrl,
            });
        }

        // 細りの判定は、その方式で意味のある基準帯域と比べる。
        // 端末からの接続では端末の回線がそのまま基準なので、比べても意味がない。
        var baseline = EffectiveAccessMbps(req, device, method);
        var bottleneck = r.BottleneckLeg;
        if (bottleneck is not null && baseline > 0 && bottleneck.BandwidthMbps < baseline)
        {
            r.Findings.Add(new NetworkFinding
            {
                Level = NetworkFindingLevel.Warning,
                Title = "経路の途中に細い区間があります",
                Detail = $"いちばん細いのは「{bottleneck.LegName}」の {Fmt(bottleneck.BandwidthMbps)} Mbps です。"
                       + $"基準にしている {Fmt(baseline)} Mbps を出し切れません。",
                IsAssumed = true,
            });
        }

        // 4. 往復遅延 (WorkSpaces は AWS が明確なしきい値を出している)
        var rtt = r.TotalRttMs;
        if (method.MethodCode == "workspaces-pcoip")
        {
            var (level, text) = rtt switch
            {
                > 375 => (NetworkFindingLevel.Blocker, "375 ms を超えると WorkSpaces クライアントの接続は切断されます。"),
                > 200 => (NetworkFindingLevel.Warning, "200〜375 ms は品質が低下します。"),
                > 100 => (NetworkFindingLevel.Warning, "100〜200 ms は利用できますが影響が出ます。"),
                _ => (NetworkFindingLevel.Info, "100 ms 未満で推奨の範囲に入っています。"),
            };
            r.Findings.Add(new NetworkFinding
            {
                Level = level,
                Title = $"PCoIP の往復遅延 想定 {rtt:N0} ms",
                Detail = text + " (AWS 推奨値: 100 ms 未満)",
                SourceUrl = WorkSpacesNetworkSource,
                IsAssumed = true,
            });
        }
        else if (method.MethodCode == "workspaces-dcv")
        {
            var (level, text) = rtt switch
            {
                > 400 => (NetworkFindingLevel.Blocker, "400 ms を超えると実用的ではありません。"),
                > 250 => (NetworkFindingLevel.Warning, "250〜400 ms は品質が低下します。"),
                _ => (NetworkFindingLevel.Info, "250 ms 未満で推奨の範囲に入っています。"),
            };
            r.Findings.Add(new NetworkFinding
            {
                Level = level,
                Title = $"DCV の往復遅延 想定 {rtt:N0} ms",
                Detail = text + " (AWS 推奨値: 250 ms 未満)",
                SourceUrl = WorkSpacesNetworkSource,
                IsAssumed = true,
            });
        }

        // 5. 暗号化
        if (!r.IsFullyEncrypted)
        {
            r.Findings.Add(new NetworkFinding
            {
                Level = NetworkFindingLevel.Warning,
                Title = "経路が暗号化されていない区間があります",
                Detail = method.MethodCode.StartsWith("dx-", StringComparison.Ordinal)
                    ? "Direct Connect は既定では暗号化されません。要件があれば MACsec か Direct Connect 上の Site-to-Site VPN を併用してください。"
                    : "暗号化されない区間があります。要件を確認してください。",
                SourceUrl = method.DocUrl,
            });
        }

        // 6. IoT の制約
        if (method.Category == "IoT")
        {
            if (req.MessageSizeKb > IotMaxMessageKb)
            {
                r.Findings.Add(new NetworkFinding
                {
                    Level = NetworkFindingLevel.Blocker,
                    Title = "メッセージが大きすぎます",
                    Detail = $"AWS IoT Core が扱えるのは 1 メッセージ {IotMaxMessageKb:N0} KB までです。"
                           + $"指定は {req.MessageSizeKb:N1} KB。分割するか S3 へ直接送ってください。",
                    SourceUrl = "https://aws.amazon.com/iot-core/pricing/",
                });
            }
            else if (req.MessageSizeKb > IotMeteringKb)
            {
                r.Findings.Add(new NetworkFinding
                {
                    Level = NetworkFindingLevel.Info,
                    Title = "メッセージ課金の刻みを超えています",
                    Detail = $"課金は {IotMeteringKb:N0} KB 単位です。{req.MessageSizeKb:N1} KB のメッセージは "
                           + $"{Math.Ceiling(req.MessageSizeKb / IotMeteringKb):N0} 件分として数えられます。",
                    SourceUrl = "https://aws.amazon.com/iot-core/pricing/",
                });
            }

            var uplinkMbps = device.UplinkMbps;
            var requiredMbps = req.DeviceCount * req.MessagesPerDevicePerDay * req.MessageSizeKb * 8m
                               / (24m * 60m * 60m) / 1000m;
            if (uplinkMbps > 0 && requiredMbps > uplinkMbps)
            {
                r.Findings.Add(new NetworkFinding
                {
                    Level = NetworkFindingLevel.Warning,
                    Title = "上り帯域が足りません",
                    Detail = $"{req.DeviceCount:N0} 台が {req.MessagesPerDevicePerDay:N0} 件/日 × {req.MessageSizeKb:N1} KB を送ると "
                           + $"平均 {requiredMbps:N3} Mbps 必要ですが、想定の上り帯域は {Fmt(uplinkMbps)} Mbps です。"
                           + "送信間隔を広げるか、ゲートウェイで集約してください。",
                    IsAssumed = true,
                });
            }

            if (method.MethodCode == "iot-privatelink" && req.DeviceCount > 100_000)
            {
                r.Findings.Add(new NetworkFinding
                {
                    Level = NetworkFindingLevel.Warning,
                    Title = "VPC エンドポイント 1 つの同時接続数を超えています",
                    Detail = $"1 エンドポイントあたり 10 万台までです。{req.DeviceCount:N0} 台ならエンドポイントを複数作り、"
                           + "重み付け DNS レコードで振り分けてください。",
                    SourceUrl = "https://docs.aws.amazon.com/iot/latest/developerguide/IoTCore-VPC.html",
                });
            }

            if (method.MethodCode == "iot-privatelink")
            {
                r.Findings.Add(new NetworkFinding
                {
                    Level = NetworkFindingLevel.Info,
                    Title = "MQTT のキープアライブは 230 秒に丸められます",
                    Detail = "VPC エンドポイント経由では、これより長いキープアライブを指定しても 230 秒に短縮されます。"
                           + "また、データプレーンはプライベート DNS が自動で有効にならないため、"
                           + "Route 53 のプライベートホストゾーンに別名レコードを作る必要があります。",
                    SourceUrl = "https://docs.aws.amazon.com/iot/latest/developerguide/IoTCore-VPC.html",
                });
            }

            if (method.MethodCode == "iot-lorawan")
            {
                r.Findings.Add(new NetworkFinding
                {
                    Level = NetworkFindingLevel.Info,
                    Title = "東京リージョンで利用できます",
                    Detail = "AWS IoT Core for LoRaWAN は ap-northeast-1 に対応しています。"
                           + "なお AWS IoT Core for Amazon Sidewalk は us-east-1 でのみ利用でき、国内構成では選べません。",
                    SourceUrl = "https://docs.aws.amazon.com/general/latest/gr/iot-lorawan.html",
                });
            }
        }

        // 7. WorkSpaces の別枠の費用
        if (method.Category == "仮想デスクトップ")
        {
            r.Findings.Add(new NetworkFinding
            {
                Level = NetworkFindingLevel.Info,
                Title = "WorkSpace 本体の料金は別に発生します",
                Detail = "ここで出している費用は通信にかかる分だけです。バンドルの月額または時間課金は "
                       + "(1) サービス一覧の Amazon WorkSpaces で確認してください。",
                SourceUrl = "https://aws.amazon.com/workspaces/pricing/",
            });
        }
    }

    // ---------------------------------------------------------------- 費用

    private void BuildCosts(NetworkScenarioResult r)
    {
        var req = r.Request;
        var method = r.Method!;
        var device = r.Device!;
        var paths = NetworkRedundancy.PathCount(req.Redundancy);

        switch (method.MethodCode)
        {
            case "dx-dedicated":
                AddDxPortCost(r, hosted: false, paths);
                AddDxTransferCost(r);
                AddCircuitCost(r, AccessCode(r), req.BandwidthMbps, paths, "DX ロケーションまでのアクセス回線");
                AddCircuitCost(r, "colocation-rack", 0, paths, "DX ロケーションのラックとクロスコネクト");
                break;

            case "dx-hosted":
                AddDxPortCost(r, hosted: true, paths);
                AddDxTransferCost(r);
                AddCircuitCost(r, AccessCode(r), req.BandwidthMbps, paths, "DX ロケーションまでのアクセス回線");
                AddCircuitCost(r, "partner-hosted", req.BandwidthMbps, paths, "パートナーの接続サービス料");
                break;

            case "s2s-vpn-over-dx":
                AddDxPortCost(r, hosted: false, paths);
                AddVpnConnectionCost(r, paths);
                AddDxTransferCost(r);
                AddCircuitCost(r, AccessCode(r), req.BandwidthMbps, paths, "DX ロケーションまでのアクセス回線");
                AddCircuitCost(r, "colocation-rack", 0, paths, "DX ロケーションのラックとクロスコネクト");
                break;

            case "s2s-vpn":
            case "s2s-vpn-lbt":
                AddVpnConnectionCost(r, paths);
                AddInternetTransferCost(r);
                AddCircuitCost(r, req.BandwidthMbps >= 100 ? "internet-office" : "internet-ftth",
                    req.BandwidthMbps, paths, "拠点のインターネット回線");
                break;

            case "client-vpn":
                AddClientVpnCost(r, paths);
                AddInternetTransferCost(r);
                AddDeviceLineCost(r);
                break;

            case "verified-access":
                AddVerifiedAccessCost(r);
                AddDeviceLineCost(r);
                break;

            case "cloudfront":
                AddCloudFrontCost(r);
                AddDeviceLineCost(r);
                break;

            case "workspaces-pcoip":
            case "workspaces-dcv":
                AddInternetTransferCost(r);
                AddDeviceLineCost(r);
                break;

            case "iot-privatelink":
                AddVpcEndpointCost(r);
                AddIotMessageCost(r);
                AddDxTransferCost(r);
                break;

            case "iot-lorawan":
                AddLoRaWanCost(r);
                AddCircuitCost(r, "lorawan-gateway", 0, Math.Max(1, req.DeviceCount / 100),
                    "LoRaWAN ゲートウェイ (想定 100 台に 1 台)");
                break;

            case "iot-greengrass":
                AddIotMessageCost(r);
                AddInternetTransferCost(r);
                break;

            default:   // internet-public, iot-mqtt-*, iot-https
                if (method.Category == "IoT")
                {
                    AddIotMessageCost(r);
                    AddDeviceLineCost(r);
                }
                AddInternetTransferCost(r);
                break;
        }
    }

    /// <summary>アクセス回線の想定費用の区分。東京圏か地方かでざっくり分ける。</summary>
    private static string AccessCode(NetworkScenarioResult r) =>
        r.Location is not null && (r.Location.City == "東京" || r.Location.City == "印西")
            ? "dx-access-tokyo"
            : "dx-access-regional";

    private void AddDxPortCost(NetworkScenarioResult r, bool hosted, int paths)
    {
        var location = r.Location;
        if (location is null) return;

        var label = hosted ? HostedSpeedLabel(r.Request.BandwidthMbps) : DedicatedSpeedLabel(r.Request.BandwidthMbps);
        if (label is null) return;

        var sku = $"{location.PriceSkuPrefix}-{(hosted ? "HCPortUsage" : "PortUsage")}:{label}";
        var unit = _prices.FindUnitPrice("direct-connect", sku, r.Request.RegionId, r.Request.CurrencyCode);

        AddCost(r, new NetworkCostItem
        {
            ItemName = hosted
                ? $"Direct Connect ホスト型接続 ポート時間 ({label} × {paths} 本)"
                : $"Direct Connect 専用接続 ポート時間 ({label} × {paths} 本)",
            Payer = "AWS",
            SkuName = sku,
            UnitName = "時間",
            UnitPrice = unit ?? 0,
            Quantity = HoursPerMonth * paths,
            MonthlyCost = (unit ?? 0) * HoursPerMonth * paths,
            CurrencyCode = r.Request.CurrencyCode,
            IsAssumed = unit is null,
            Basis = unit is null
                ? $"価格表に {sku} がありません。(3) 最新の AWS 利用料に更新を実行してください。"
                : $"{location.LocationNameJa} のポート単価 × {HoursPerMonth:N0} 時間 × {paths} 本",
        });
    }

    private void AddDxTransferCost(NetworkScenarioResult r)
    {
        var location = r.Location;
        if (location is null || r.Request.MonthlyGb <= 0) return;

        var sku = $"{location.PriceSkuPrefix}-DataXfer-Out";
        var unit = _prices.FindUnitPrice("direct-connect", sku, r.Request.RegionId, r.Request.CurrencyCode);

        AddCost(r, new NetworkCostItem
        {
            ItemName = "Direct Connect 経由の下り通信料",
            Payer = "AWS",
            SkuName = sku,
            UnitName = "GB",
            UnitPrice = unit ?? 0,
            Quantity = r.Request.MonthlyGb,
            MonthlyCost = (unit ?? 0) * r.Request.MonthlyGb,
            CurrencyCode = r.Request.CurrencyCode,
            IsAssumed = unit is null,
            Basis = "AWS から拠点へ出る通信。AWS への上り通信は無料。",
        });
    }

    private void AddVpnConnectionCost(NetworkScenarioResult r, int paths)
    {
        const string sku = "APN1-VPN-Usage-Hours:ipsec.1";
        var unit = _prices.FindUnitPrice("vpc", sku, r.Request.RegionId, r.Request.CurrencyCode);
        var lbt = r.Method!.MethodCode == "s2s-vpn-lbt";

        AddCost(r, new NetworkCostItem
        {
            ItemName = $"Site-to-Site VPN 接続時間 ({paths} 接続)",
            Payer = "AWS",
            SkuName = sku,
            UnitName = "時間",
            UnitPrice = unit ?? 0,
            Quantity = HoursPerMonth * paths,
            MonthlyCost = (unit ?? 0) * HoursPerMonth * paths,
            CurrencyCode = r.Request.CurrencyCode,
            IsAssumed = unit is null || lbt,
            Basis = lbt
                ? "大容量トンネルは標準トンネルと単価が異なります。ここでは標準トンネルの単価で計算しているため、実際はこれより高くなります。"
                : "1 接続あたり 2 本のトンネルが張られ、課金は接続単位。",
        });
    }

    private void AddClientVpnCost(NetworkScenarioResult r, int paths)
    {
        var req = r.Request;
        var subnets = Math.Max(1, paths);

        var endpointSku = "APN1-ClientVPN-EndpointHours";
        var endpointUnit = _prices.FindUnitPrice("vpc", endpointSku, req.RegionId, req.CurrencyCode);
        AddCost(r, new NetworkCostItem
        {
            ItemName = $"Client VPN エンドポイントの関連付け ({subnets} サブネット)",
            Payer = "AWS",
            SkuName = endpointSku,
            UnitName = "時間",
            UnitPrice = endpointUnit ?? 0,
            Quantity = HoursPerMonth * subnets,
            MonthlyCost = (endpointUnit ?? 0) * HoursPerMonth * subnets,
            CurrencyCode = req.CurrencyCode,
            IsAssumed = endpointUnit is null,
            Basis = "関連付けたサブネットの数だけ、常時かかる。",
        });

        var connHours = req.DeviceCount * req.ConnectedHoursPerDay * 30m;
        var connSku = "APN1-ClientVPN-ConnectionHours";
        var connUnit = _prices.FindUnitPrice("vpc", connSku, req.RegionId, req.CurrencyCode);
        AddCost(r, new NetworkCostItem
        {
            ItemName = $"Client VPN 接続時間 ({req.DeviceCount:N0} 台 × {req.ConnectedHoursPerDay:N0} 時間/日)",
            Payer = "AWS",
            SkuName = connSku,
            UnitName = "時間",
            UnitPrice = connUnit ?? 0,
            Quantity = connHours,
            MonthlyCost = (connUnit ?? 0) * connHours,
            CurrencyCode = req.CurrencyCode,
            IsAssumed = connUnit is null,
            Basis = "接続している時間だけかかる。1 か月 30 日で計算。",
        });

        var eipSku = "APN1-PublicIPv4:InUseAddress";
        var eipUnit = _prices.FindUnitPrice("vpc", eipSku, req.RegionId, req.CurrencyCode);
        AddCost(r, new NetworkCostItem
        {
            ItemName = $"パブリック IPv4 アドレス ({subnets} 個)",
            Payer = "AWS",
            SkuName = eipSku,
            UnitName = "時間",
            UnitPrice = eipUnit ?? 0,
            Quantity = HoursPerMonth * subnets,
            MonthlyCost = (eipUnit ?? 0) * HoursPerMonth * subnets,
            CurrencyCode = req.CurrencyCode,
            IsAssumed = eipUnit is null,
            Basis = "インターネットゲートウェイのある VPC にエンドポイントを関連付けると、"
                  + "Client VPN のネットワークインターフェイスに Elastic IP が付き、使用中の IPv4 として課金される。",
        });
    }

    private void AddVerifiedAccessCost(NetworkScenarioResult r)
    {
        var req = r.Request;

        AddCost(r, new NetworkCostItem
        {
            ItemName = "Verified Access アプリケーション時間 (1 アプリ)",
            Payer = "AWS",
            SkuName = null,
            UnitName = "時間",
            UnitPrice = VerifiedAccessHourlyUsd,
            Quantity = HoursPerMonth,
            MonthlyCost = VerifiedAccessHourlyUsd * HoursPerMonth,
            CurrencyCode = req.CurrencyCode,
            IsAssumed = true,
            Basis = $"Verified Access は Price List API に offerCode がないため、公開ページの第 1 段階の単価 "
                  + $"{VerifiedAccessHourlyUsd:N2} USD/時 を使った想定値。東京リージョンの単価は未公開。出典: {VerifiedAccessSource}",
        });

        AddCost(r, new NetworkCostItem
        {
            ItemName = "Verified Access データ処理",
            Payer = "AWS",
            SkuName = null,
            UnitName = "GB",
            UnitPrice = VerifiedAccessPerGbUsd,
            Quantity = req.MonthlyGb,
            MonthlyCost = VerifiedAccessPerGbUsd * req.MonthlyGb,
            CurrencyCode = req.CurrencyCode,
            IsAssumed = true,
            Basis = $"公開ページの単価 {VerifiedAccessPerGbUsd:N2} USD/GB を使った想定値。出典: {VerifiedAccessSource}",
        });
    }

    private void AddCloudFrontCost(NetworkScenarioResult r)
    {
        var req = r.Request;
        var sku = "JP-DataTransfer-Out-Bytes";
        var unit = _prices.FindUnitPrice("cloudfront", sku, req.RegionId, req.CurrencyCode);

        AddCost(r, new NetworkCostItem
        {
            ItemName = "CloudFront 下り通信料 (日本)",
            Payer = "AWS",
            SkuName = sku,
            UnitName = "GB",
            UnitPrice = unit ?? 0,
            Quantity = req.MonthlyGb,
            MonthlyCost = (unit ?? 0) * req.MonthlyGb,
            CurrencyCode = req.CurrencyCode,
            IsAssumed = unit is null,
            Basis = "日本のエッジロケーションからの下り。段階料金の第 1 段階の単価。",
        });

        var reqSku = "JP-Requests-HTTPS-Proxy";
        var reqUnit = _prices.FindUnitPrice("cloudfront", reqSku, req.RegionId, req.CurrencyCode);
        var requests = req.MonthlyGb * 1024m * 10m;   // 1 リクエスト 100 KB と想定
        AddCost(r, new NetworkCostItem
        {
            ItemName = "CloudFront HTTPS リクエスト",
            Payer = "AWS",
            SkuName = reqSku,
            UnitName = "リクエスト",
            UnitPrice = reqUnit ?? 0,
            Quantity = requests,
            MonthlyCost = (reqUnit ?? 0) * requests,
            CurrencyCode = req.CurrencyCode,
            IsAssumed = true,
            Basis = "1 リクエストあたり 100 KB と想定して件数を見積もっている。実際の平均オブジェクトサイズで変わる。",
        });
    }

    private void AddVpcEndpointCost(NetworkScenarioResult r)
    {
        var req = r.Request;
        var endpoints = 2;   // 2 つの AZ に置く前提

        var hourSku = "APN1-VpcEndpoint-Hours";
        var hourUnit = _prices.FindUnitPrice("vpc", hourSku, req.RegionId, req.CurrencyCode);
        AddCost(r, new NetworkCostItem
        {
            ItemName = $"IoT Core VPC エンドポイント ({endpoints} AZ)",
            Payer = "AWS",
            SkuName = hourSku,
            UnitName = "時間",
            UnitPrice = hourUnit ?? 0,
            Quantity = HoursPerMonth * endpoints,
            MonthlyCost = (hourUnit ?? 0) * HoursPerMonth * endpoints,
            CurrencyCode = req.CurrencyCode,
            IsAssumed = hourUnit is null,
            Basis = "インターフェイス型エンドポイントは、配置した AZ の数だけ時間課金される。2 AZ を想定。",
        });

        var byteSku = "APN1-VpcEndpoint-Bytes";
        var byteUnit = _prices.FindUnitPrice("vpc", byteSku, req.RegionId, req.CurrencyCode);
        AddCost(r, new NetworkCostItem
        {
            ItemName = "VPC エンドポイントのデータ処理",
            Payer = "AWS",
            SkuName = byteSku,
            UnitName = "GB",
            UnitPrice = byteUnit ?? 0,
            Quantity = req.MonthlyGb,
            MonthlyCost = (byteUnit ?? 0) * req.MonthlyGb,
            CurrencyCode = req.CurrencyCode,
            IsAssumed = byteUnit is null,
            Basis = "エンドポイントを通ったデータ量。段階料金の第 1 段階の単価。",
        });
    }

    private void AddIotMessageCost(NetworkScenarioResult r)
    {
        var req = r.Request;
        var blocks = Math.Max(1m, Math.Ceiling(req.MessageSizeKb / IotMeteringKb));
        var messages = req.DeviceCount * req.MessagesPerDevicePerDay * 30m * blocks;

        var msgSku = "APN1-Messages";
        var msgUnit = _prices.FindUnitPrice("iot-core", msgSku, req.RegionId, req.CurrencyCode);
        AddCost(r, new NetworkCostItem
        {
            ItemName = "IoT Core メッセージング",
            Payer = "AWS",
            SkuName = msgSku,
            UnitName = "メッセージ",
            UnitPrice = msgUnit ?? 0,
            Quantity = messages,
            MonthlyCost = (msgUnit ?? 0) * messages,
            CurrencyCode = req.CurrencyCode,
            IsAssumed = msgUnit is null,
            Basis = $"{req.DeviceCount:N0} 台 × {req.MessagesPerDevicePerDay:N0} 件/日 × 30 日 × "
                  + $"{blocks:N0} ({IotMeteringKb:N0} KB 単位の課金ブロック数)",
        });

        var connMinutes = req.DeviceCount * req.ConnectedHoursPerDay * 60m * 30m;
        var connSku = "APN1-ConnectionMinutes";
        var connUnit = _prices.FindUnitPrice("iot-core", connSku, req.RegionId, req.CurrencyCode);
        AddCost(r, new NetworkCostItem
        {
            ItemName = "IoT Core 接続時間",
            Payer = "AWS",
            SkuName = connSku,
            UnitName = "分",
            UnitPrice = connUnit ?? 0,
            Quantity = connMinutes,
            MonthlyCost = (connUnit ?? 0) * connMinutes,
            CurrencyCode = req.CurrencyCode,
            IsAssumed = connUnit is null,
            Basis = $"{req.DeviceCount:N0} 台 × {req.ConnectedHoursPerDay:N0} 時間/日 × 60 分 × 30 日。1 分単位で課金される。",
        });
    }

    private void AddLoRaWanCost(NetworkScenarioResult r)
    {
        var req = r.Request;
        var messages = req.DeviceCount * req.MessagesPerDevicePerDay * 30m;

        var msgSku = "APN1-LoRaWAN-Messages";
        var msgUnit = _prices.FindUnitPrice("iot-core", msgSku, req.RegionId, req.CurrencyCode);
        AddCost(r, new NetworkCostItem
        {
            ItemName = "IoT Core for LoRaWAN メッセージ",
            Payer = "AWS",
            SkuName = msgSku,
            UnitName = "メッセージ",
            UnitPrice = msgUnit ?? 0,
            Quantity = messages,
            MonthlyCost = (msgUnit ?? 0) * messages,
            CurrencyCode = req.CurrencyCode,
            IsAssumed = msgUnit is null,
            Basis = $"{req.DeviceCount:N0} 台 × {req.MessagesPerDevicePerDay:N0} 件/日 × 30 日",
        });

        var subSku = "APN1-LoRaWAN-ConnectivitySubscription";
        var subUnit = _prices.FindUnitPrice("iot-core", subSku, req.RegionId, req.CurrencyCode);
        if (subUnit is not null)
        {
            AddCost(r, new NetworkCostItem
            {
                ItemName = "LoRaWAN デバイス接続のサブスクリプション",
                Payer = "AWS",
                SkuName = subSku,
                UnitName = "サブスクリプション",
                UnitPrice = subUnit.Value,
                Quantity = req.DeviceCount,
                MonthlyCost = subUnit.Value * req.DeviceCount,
                CurrencyCode = req.CurrencyCode,
                Basis = "デバイス単位のサブスクリプション料。",
            });
        }
    }

    private void AddInternetTransferCost(NetworkScenarioResult r)
    {
        var req = r.Request;
        if (req.MonthlyGb <= 0) return;

        var sku = "APN1-DataTransfer-Out-Bytes";
        var unit = _prices.FindUnitPrice("data-transfer", sku, req.RegionId, req.CurrencyCode);

        AddCost(r, new NetworkCostItem
        {
            ItemName = "インターネットへの下り通信料",
            Payer = "AWS",
            SkuName = sku,
            UnitName = "GB",
            UnitPrice = unit ?? 0,
            Quantity = req.MonthlyGb,
            MonthlyCost = (unit ?? 0) * req.MonthlyGb,
            CurrencyCode = req.CurrencyCode,
            IsAssumed = unit is null,
            Basis = "AWS からインターネットへ出る通信。段階料金の第 1 段階の単価。無料枠は差し引いていない。",
        });
    }

    /// <summary>端末側の回線費用 (モバイル回線や LPWA)。</summary>
    private void AddDeviceLineCost(NetworkScenarioResult r)
    {
        var device = r.Device!;
        var code = device.DeviceCode switch
        {
            "iot-lte" => "lpwa-line",
            "mobile-pc" or "ipad-corp" or "ipad-byod" or "android-tab" or "smartphone" => "mobile-line",
            _ => null,
        };
        if (code is null) return;

        AddCircuitCost(r, code, 0, r.Request.DeviceCount, $"{device.DeviceNameJa} の通信費");
    }

    private void AddCircuitCost(NetworkScenarioResult r, string assumptionCode, decimal bandwidth,
                                int count, string label)
    {
        var row = _masters.FindCircuit(assumptionCode, bandwidth);
        if (row is null || count <= 0) return;

        AddCost(r, new NetworkCostItem
        {
            ItemName = $"{label} ({row.ItemName} × {count:N0})",
            Payer = "回線事業者",
            SkuName = null,
            UnitName = "月",
            UnitPrice = row.MonthlyJpy,
            Quantity = count,
            MonthlyCost = row.MonthlyJpy * count,
            CurrencyCode = "JPY",
            IsAssumed = true,
            Basis = row.Basis + (row.InitialJpy > 0 ? $" 初期費用の想定は 1 本あたり {row.InitialJpy:N0} 円。" : string.Empty),
        });
    }

    private static void AddCost(NetworkScenarioResult r, NetworkCostItem item)
    {
        item.MonthlyCost = decimal.Round(item.MonthlyCost, 4, MidpointRounding.AwayFromZero);
        r.Costs.Add(item);
    }

    // ---------------------------------------------------------------- 補助

    /// <summary>専用接続のポート速度のラベル。価格 SKU の末尾に使う。</summary>
    public static string? DedicatedSpeedLabel(decimal mbps) => mbps switch
    {
        1000m => "1G",
        10000m => "10G",
        100000m => "100G",
        _ => null,
    };

    /// <summary>ホスト型接続の速度ラベル。要求帯域以上でいちばん近いものを選ぶ。</summary>
    public static string? HostedSpeedLabel(decimal mbps)
    {
        var tiers = new (decimal Mbps, string Label)[]
        {
            (50, "50M"), (100, "100M"), (200, "200M"), (300, "300M"), (400, "400M"), (500, "500M"),
            (1000, "1G"), (2000, "2G"), (5000, "5G"), (10000, "10G"), (25000, "25G"),
        };
        foreach (var t in tiers)
        {
            if (mbps <= t.Mbps) return t.Label;
        }
        return null;
    }

    private static string Fmt(decimal v) =>
        v == decimal.Truncate(v) ? v.ToString("N0") : v.ToString("N2");
}
