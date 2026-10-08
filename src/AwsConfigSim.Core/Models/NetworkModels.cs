namespace AwsConfigSim.Core.Models;

/// <summary>Direct Connect のロケーション。価格 SKU の接頭辞を持つので費用を実データから引ける。</summary>
public sealed class DxLocation
{
    public int DxLocationId { get; init; }
    public string LocationCode { get; init; } = string.Empty;
    public string LocationName { get; init; } = string.Empty;
    public string LocationNameJa { get; init; } = string.Empty;
    public string City { get; init; } = string.Empty;
    public string RegionCode { get; init; } = string.Empty;
    public string PriceSkuPrefix { get; init; } = string.Empty;
    public string DedicatedSpeeds { get; init; } = string.Empty;

    /// <summary>ロケーションからリージョンまでの往復遅延の想定値。公開値が無いため距離からの推定。</summary>
    public decimal AssumedRttMs { get; init; }

    public int DisplayOrder { get; init; }

    public override string ToString() => LocationNameJa;
}

/// <summary>Direct Connect のデリバリーパートナー。</summary>
public sealed class DxPartner
{
    public int DxPartnerId { get; init; }
    public string PartnerCode { get; init; } = string.Empty;
    public string PartnerName { get; init; } = string.Empty;
    public string PartnerNameJa { get; init; } = string.Empty;
    public string PartnerKind { get; init; } = string.Empty;
    public string? Summary { get; init; }
    public string? DocUrl { get; init; }
    public int DisplayOrder { get; init; }

    /// <summary>このパートナーが対応するロケーション。</summary>
    public List<DxPartnerLocation> Locations { get; } = new();

    public override string ToString() => PartnerNameJa;
}

/// <summary>パートナーとロケーションの組み合わせ。対応できる接続モデルを持つ。</summary>
public sealed class DxPartnerLocation
{
    public int DxPartnerId { get; init; }
    public int DxLocationId { get; init; }
    public string PartnerCode { get; init; } = string.Empty;
    public string LocationCode { get; init; } = string.Empty;
    public bool SupportsDedicated { get; init; }

    /// <summary>AWS 公式パートナー表の容量記号。'' / H / G / F。</summary>
    public string CapacitySymbol { get; init; } = string.Empty;

    /// <summary>ホスト型接続の上限 (Mbps)。0 ならホスト型の提供なし。</summary>
    public int HostedMaxMbps { get; init; }

    public string? Remarks { get; init; }
}

/// <summary>接続方式。専用線・VPN・インターネット・仮想デスクトップ・IoT を同じ形で扱う。</summary>
public sealed class ConnectionMethod
{
    public int MethodId { get; init; }
    public string MethodCode { get; init; } = string.Empty;
    public string MethodName { get; init; } = string.Empty;
    public string MethodNameJa { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string Transport { get; init; } = string.Empty;
    public string Encryption { get; init; } = string.Empty;
    public string? Authentication { get; init; }
    public decimal MinMbps { get; init; }

    /// <summary>方式としての上限帯域。0 は「回線しだい」。</summary>
    public decimal MaxMbps { get; init; }

    /// <summary>方式が上乗せする往復遅延の想定値。</summary>
    public decimal AssumedRttMs { get; init; }

    public bool NeedsDxLocation { get; init; }
    public bool IsPrivatePath { get; init; }
    public string? DocUrl { get; init; }
    public string? Remarks { get; init; }
    public int DisplayOrder { get; init; }

    public override string ToString() => MethodNameJa;
}

/// <summary>接続元のデバイス種別。</summary>
public sealed class DeviceProfile
{
    public int DeviceId { get; init; }
    public string DeviceCode { get; init; } = string.Empty;
    public string DeviceNameJa { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string AccessName { get; init; } = string.Empty;
    public decimal DownlinkMbps { get; init; }
    public decimal UplinkMbps { get; init; }

    /// <summary>アクセス回線側の往復遅延の想定値。</summary>
    public decimal AssumedRttMs { get; init; }

    /// <summary>社内網にいるか。Direct Connect を経路に入れられるかの判断に使う。</summary>
    public bool IsCorporateNet { get; init; }

    public string Summary { get; init; } = string.Empty;
    public string? Remarks { get; init; }
    public int DisplayOrder { get; init; }

    public override string ToString() => DeviceNameJa;
}

/// <summary>デバイスと接続方式の組み合わせの可否。</summary>
public sealed class DeviceMethodSupport
{
    public int DeviceId { get; init; }
    public int MethodId { get; init; }
    public string DeviceCode { get; init; } = string.Empty;
    public string MethodCode { get; init; } = string.Empty;

    /// <summary>0 = 不可 / 1 = 条件付き / 2 = 可。</summary>
    public int SupportLevel { get; init; }

    public string? ConditionNote { get; init; }
    public string? SourceUrl { get; init; }

    /// <summary>公開情報で裏が取れていない判断。画面に「想定」と出す。</summary>
    public bool IsAssumed { get; init; }

    public string LevelLabel => SupportLevel switch
    {
        2 => "可",
        1 => "条件付き",
        _ => "不可",
    };
}

/// <summary>AWS の価格 API に載らない回線費用の想定値。</summary>
public sealed class CircuitCostAssumption
{
    public int AssumptionId { get; init; }
    public string AssumptionCode { get; init; } = string.Empty;
    public string ItemName { get; init; } = string.Empty;
    public int BandwidthMbps { get; init; }
    public decimal MonthlyJpy { get; init; }
    public decimal InitialJpy { get; init; }
    public string Basis { get; init; } = string.Empty;
}

/// <summary>経路の 1 区間。</summary>
public sealed class NetworkLeg
{
    public int SeqNo { get; set; }
    public string LegName { get; set; } = string.Empty;

    /// <summary>端末 / アクセス回線 / パートナー網 / DX ロケーション / インターネット / AWS。</summary>
    public string LegKind { get; set; } = string.Empty;

    public string? Detail { get; set; }
    public decimal RttMs { get; set; }

    /// <summary>この区間の帯域上限。0 は上限なし (AWS 内部など)。</summary>
    public decimal BandwidthMbps { get; set; }

    public bool IsEncrypted { get; set; }

    /// <summary>遅延や帯域が想定値かどうか。</summary>
    public bool IsAssumed { get; set; }
}

/// <summary>費用の 1 行。</summary>
public sealed class NetworkCostItem
{
    public int SeqNo { get; set; }
    public string ItemName { get; set; } = string.Empty;

    /// <summary>AWS / 回線事業者。</summary>
    public string Payer { get; set; } = string.Empty;

    public string? SkuName { get; set; }
    public string? UnitName { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Quantity { get; set; }
    public decimal MonthlyCost { get; set; }
    public string CurrencyCode { get; set; } = Currencies.Base;

    /// <summary>価格 API から引けず想定値を使った行。</summary>
    public bool IsAssumed { get; set; }

    public string? Basis { get; set; }
}

/// <summary>判定の重み。</summary>
public enum NetworkFindingLevel
{
    /// <summary>参考情報。</summary>
    Info = 0,

    /// <summary>条件付きで成立する。</summary>
    Warning = 1,

    /// <summary>そのままでは成立しない。</summary>
    Blocker = 2,
}

/// <summary>到達性や品質についての指摘 1 件。</summary>
public sealed class NetworkFinding
{
    public NetworkFindingLevel Level { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public string? SourceUrl { get; init; }

    /// <summary>公開情報で裏が取れていない判断。</summary>
    public bool IsAssumed { get; init; }

    public string LevelLabel => Level switch
    {
        NetworkFindingLevel.Blocker => "不可",
        NetworkFindingLevel.Warning => "注意",
        _ => "情報",
    };
}

/// <summary>冗長構成の取り方。</summary>
public static class NetworkRedundancy
{
    public const string Single = "single";
    public const string ActiveStandby = "active-standby";
    public const string ActiveActive = "active-active";

    public static readonly string[] All = { Single, ActiveStandby, ActiveActive };

    public static string Label(string code) => code switch
    {
        ActiveStandby => "冗長化 (現用・予備)",
        ActiveActive => "冗長化 (両系現用)",
        _ => "単一構成",
    };

    /// <summary>必要なポート数・接続数。</summary>
    public static int PathCount(string code) => code == Single ? 1 : 2;
}

/// <summary>シミュレーションの入力。</summary>
public sealed class NetworkScenarioRequest
{
    public string ScenarioName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int RegionId { get; set; }
    public string RegionName { get; set; } = string.Empty;
    public string CurrencyCode { get; set; } = Currencies.Base;

    public string DeviceCode { get; set; } = string.Empty;
    public string MethodCode { get; set; } = string.Empty;
    public string? DxLocationCode { get; set; }
    public string? DxPartnerCode { get; set; }

    /// <summary>Direct Connect のポート速度、または回線の契約帯域 (Mbps)。</summary>
    public decimal BandwidthMbps { get; set; } = 1000;

    /// <summary>AWS からの月間の下り通信量 (GB)。</summary>
    public decimal MonthlyGb { get; set; } = 100;

    /// <summary>端末数 (同時接続数) または IoT 機器の台数。</summary>
    public int DeviceCount { get; set; } = 1;

    public string Redundancy { get; set; } = NetworkRedundancy.Single;

    /// <summary>1 台あたりの 1 日の接続時間。Client VPN と IoT の課金に使う。</summary>
    public decimal ConnectedHoursPerDay { get; set; } = 8;

    /// <summary>IoT: 1 台が 1 日に送るメッセージ数。</summary>
    public decimal MessagesPerDevicePerDay { get; set; } = 1440;

    /// <summary>IoT: 1 メッセージの大きさ (KB)。課金は 5 KB 単位。</summary>
    public decimal MessageSizeKb { get; set; } = 1;
}

/// <summary>シミュレーションの結果。</summary>
public sealed class NetworkScenarioResult
{
    public NetworkScenarioRequest Request { get; init; } = new();
    public DeviceProfile? Device { get; init; }
    public ConnectionMethod? Method { get; init; }
    public DxLocation? Location { get; init; }
    public DxPartner? Partner { get; init; }
    public DxPartnerLocation? PartnerLocation { get; init; }

    public List<NetworkLeg> Legs { get; } = new();
    public List<NetworkCostItem> Costs { get; } = new();
    public List<NetworkFinding> Findings { get; } = new();

    /// <summary>経路全体の往復遅延の想定値。</summary>
    public decimal TotalRttMs => Legs.Sum(l => l.RttMs);

    /// <summary>経路の中でいちばん細い区間 (Mbps)。0 の区間は上限なしとみなす。</summary>
    public decimal BottleneckMbps
    {
        get
        {
            var limited = Legs.Where(l => l.BandwidthMbps > 0).ToList();
            return limited.Count == 0 ? 0 : limited.Min(l => l.BandwidthMbps);
        }
    }

    public NetworkLeg? BottleneckLeg
    {
        get
        {
            var limited = Legs.Where(l => l.BandwidthMbps > 0).ToList();
            return limited.Count == 0 ? null : limited.OrderBy(l => l.BandwidthMbps).First();
        }
    }

    /// <summary>
    /// 経路全体でデータが暗号化されるか。
    /// 端末そのものと AWS 内部は判定から外す。物理的なアクセス回線も、
    /// 上に載る方式が暗号化していれば暗号化済みとして扱う。
    /// </summary>
    public bool IsFullyEncrypted =>
        Legs.Where(l => l.LegKind is not ("端末" or "AWS")).All(l => l.IsEncrypted);

    public decimal AwsMonthly => Costs.Where(c => c.Payer == "AWS").Sum(c => c.MonthlyCost);

    public decimal CircuitMonthlyJpy => Costs.Where(c => c.Payer == "回線事業者").Sum(c => c.MonthlyCost);

    /// <summary>ok / conditional / blocked。</summary>
    public string Verdict =>
        Findings.Any(f => f.Level == NetworkFindingLevel.Blocker) ? "blocked"
        : Findings.Any(f => f.Level == NetworkFindingLevel.Warning) ? "conditional"
        : "ok";

    public string VerdictLabel => Verdict switch
    {
        "blocked" => "この組み合わせでは到達できません",
        "conditional" => "条件付きで到達できます",
        _ => "到達できます",
    };
}

/// <summary>保存したシナリオの一覧行。</summary>
public sealed class NetworkScenarioSummary
{
    public int ScenarioId { get; init; }
    public string ScenarioName { get; init; } = string.Empty;
    public string? Description { get; init; }
    public string DeviceCode { get; init; } = string.Empty;
    public string? DeviceNameJa { get; init; }
    public string MethodCode { get; init; } = string.Empty;
    public string? MethodNameJa { get; init; }
    public string? MethodCategory { get; init; }
    public string? DxLocationCode { get; init; }
    public string? LocationNameJa { get; init; }
    public string? DxPartnerCode { get; init; }
    public string? PartnerNameJa { get; init; }
    public decimal BandwidthMbps { get; init; }
    public decimal MonthlyGb { get; init; }
    public int DeviceCount { get; init; }
    public string Redundancy { get; init; } = NetworkRedundancy.Single;
    public string CurrencyCode { get; init; } = Currencies.Base;
    public decimal TotalRttMs { get; init; }
    public decimal AwsMonthly { get; init; }
    public decimal CircuitMonthlyJpy { get; init; }
    public string Verdict { get; init; } = "ok";
    public string? RegionLabel { get; init; }
    public int LegCount { get; init; }
    public int CostCount { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
}
