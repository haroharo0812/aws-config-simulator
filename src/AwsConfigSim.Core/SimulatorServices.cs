using AwsConfigSim.Core.AwsApi;
using AwsConfigSim.Core.Data;
using AwsConfigSim.Core.Models;
using AwsConfigSim.Core.Rendering;

namespace AwsConfigSim.Core;

/// <summary>
/// 画面から使う一式をまとめた入口。接続文字列 1 つで各リポジトリと更新処理を組み立てる。
/// </summary>
public sealed class SimulatorServices
{
    public SimulatorServices(string connectionString, string? workRoot = null)
    {
        Factory = new SqlConnectionFactory(connectionString);
        Master = new MasterRepository(Factory);
        Services = new ServiceRepository(Factory);
        Icons = new IconRepository(Factory);
        Architectures = new ArchitectureRepository(Factory);
        Logs = new UpdateLogRepository(Factory);
        Networks = new NetworkRepository(Factory);
        IconSource = new DbIconSource(Icons);
        WorkRoot = workRoot ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AwsConfigSim");
    }

    public SqlConnectionFactory Factory { get; }
    public MasterRepository Master { get; }
    public ServiceRepository Services { get; }
    public IconRepository Icons { get; }
    public ArchitectureRepository Architectures { get; }
    public UpdateLogRepository Logs { get; }

    /// <summary>機能 (7) ネットワーク経路シミュレーションのマスターとシナリオ。</summary>
    public NetworkRepository Networks { get; }
    public DbIconSource IconSource { get; }

    /// <summary>ZIP とアイコンの展開先。</summary>
    public string WorkRoot { get; }

    public string ExportRoot => Path.Combine(WorkRoot, "exports");

    private IReadOnlyDictionary<string, string?>? _settings;

    public IReadOnlyDictionary<string, string?> Settings => _settings ??= Master.GetSettings();

    public void ReloadSettings() => _settings = Master.GetSettings();

    public string GetSetting(string key, string fallback) =>
        Settings.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v! : fallback;

    public int GetIntSetting(string key, int fallback) =>
        int.TryParse(GetSetting(key, fallback.ToString()), out var v) ? v : fallback;

    public string DefaultCurrency => GetSetting("DefaultCurrency", Models.Currencies.Display);
    public string DefaultRegionName => GetSetting("DefaultRegion", "ap-northeast-1");
    public int HoursPerMonth => GetIntSetting("HoursPerMonth", 730);

    public AwsPriceListClient CreatePriceClient() => new(
        GetSetting("PriceListBaseUrl", AwsPriceListClient.DefaultBaseUrl),
        GetSetting("PriceListIndexPath", AwsPriceListClient.DefaultIndexPath));

    public AwsIconPackageClient CreateIconClient() => new(
        GetSetting("IconPageUrl", AwsIconPackageClient.DefaultPageUrl),
        GetSetting("IconZipUrlPattern", AwsIconPackageClient.DefaultUrlHint));

    public AwsCatalogUpdater CreateCatalogUpdater() => new(Factory, Logs);

    public AwsIconPackageInstaller CreateIconInstaller() => new(Icons, Services, Logs);

    /// <summary>1 サービスあたりに取り込む価格行の上限。</summary>
    public int MaxPriceRowsPerService =>
        GetIntSetting("MaxPriceRowsPerService", AwsCatalogUpdater.DefaultMaxRowsPerService);

    /// <summary>
    /// 円換算レート。AWS の定価は USD 建てなので、円で見たい場合だけ
    /// 利用者がレートを設定する。未設定なら null。
    /// </summary>
    public decimal? JpyPerUsd =>
        decimal.TryParse(GetSetting("JpyPerUsd", string.Empty), out var v) && v > 0 ? v : null;

    private Network.NetworkMasters? _networkMasters;

    /// <summary>ネットワーク関連のマスター。初回に読んで使い回す。</summary>
    public Network.NetworkMasters NetworkMasters =>
        _networkMasters ??= Network.NetworkMasters.Load(Networks);

    public void ReloadNetworkMasters() => _networkMasters = null;

    public Network.NetworkPathSimulator CreateNetworkSimulator() => new(NetworkMasters, Networks);

    public AwsRegion? FindRegion(string armRegionName) =>
        Master.GetRegions().FirstOrDefault(r =>
            string.Equals(r.ArmRegionName, armRegionName, StringComparison.OrdinalIgnoreCase));

    public AwsRegion DefaultRegion =>
        FindRegion(DefaultRegionName) ?? Master.GetRegions().First();
}
