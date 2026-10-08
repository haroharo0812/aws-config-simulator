using AwsConfigSim.Core.Data;
using AwsConfigSim.Core.Models;

namespace AwsConfigSim.Core.Network;

/// <summary>価格表から単価を引くための入口。テストで差し替えられるように切り出している。</summary>
public interface INetworkPriceLookup
{
    /// <summary>SKU 名が完全一致する従量課金の単価。見つからなければ null。</summary>
    decimal? FindUnitPrice(string serviceCode, string skuName, int regionId, string currencyCode);
}

/// <summary>
/// シミュレーションに使うマスター一式。
/// 1 回読んで使い回す。画面を開くたびに DB を引かないための入れ物でもある。
/// </summary>
public sealed class NetworkMasters
{
    public NetworkMasters(
        IReadOnlyList<DxLocation> locations,
        IReadOnlyList<DxPartner> partners,
        IReadOnlyList<ConnectionMethod> methods,
        IReadOnlyList<DeviceProfile> devices,
        IReadOnlyList<DeviceMethodSupport> support,
        IReadOnlyList<CircuitCostAssumption> circuits)
    {
        Locations = locations;
        Partners = partners;
        Methods = methods;
        Devices = devices;
        Support = support;
        Circuits = circuits;
    }

    public IReadOnlyList<DxLocation> Locations { get; }
    public IReadOnlyList<DxPartner> Partners { get; }
    public IReadOnlyList<ConnectionMethod> Methods { get; }
    public IReadOnlyList<DeviceProfile> Devices { get; }
    public IReadOnlyList<DeviceMethodSupport> Support { get; }
    public IReadOnlyList<CircuitCostAssumption> Circuits { get; }

    public static NetworkMasters Load(NetworkRepository repo) => new(
        repo.GetLocations(), repo.GetPartners(), repo.GetMethods(),
        repo.GetDevices(), repo.GetSupportMatrix(), repo.GetCircuitAssumptions());

    public DeviceProfile? FindDevice(string? code) =>
        Devices.FirstOrDefault(d => string.Equals(d.DeviceCode, code, StringComparison.OrdinalIgnoreCase));

    public ConnectionMethod? FindMethod(string? code) =>
        Methods.FirstOrDefault(m => string.Equals(m.MethodCode, code, StringComparison.OrdinalIgnoreCase));

    public DxLocation? FindLocation(string? code) =>
        Locations.FirstOrDefault(l => string.Equals(l.LocationCode, code, StringComparison.OrdinalIgnoreCase));

    public DxPartner? FindPartner(string? code) =>
        Partners.FirstOrDefault(p => string.Equals(p.PartnerCode, code, StringComparison.OrdinalIgnoreCase));

    public DeviceMethodSupport? FindSupport(string deviceCode, string methodCode) =>
        Support.FirstOrDefault(s =>
            string.Equals(s.DeviceCode, deviceCode, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(s.MethodCode, methodCode, StringComparison.OrdinalIgnoreCase));

    /// <summary>そのデバイスで「可」または「条件付き」の接続方式。</summary>
    public IReadOnlyList<ConnectionMethod> MethodsFor(string deviceCode, bool includeBlocked = true)
    {
        var levels = Support
            .Where(s => string.Equals(s.DeviceCode, deviceCode, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(s => s.MethodCode, s => s.SupportLevel, StringComparer.OrdinalIgnoreCase);

        return Methods
            .Where(m => includeBlocked || (levels.TryGetValue(m.MethodCode, out var lv) && lv > 0))
            .ToList();
    }

    /// <summary>そのロケーションに対応するパートナー。接続モデルで絞り込める。</summary>
    public IReadOnlyList<DxPartner> PartnersAt(string locationCode, bool hostedOnly = false) =>
        Partners
            .Where(p => p.Locations.Any(l =>
                string.Equals(l.LocationCode, locationCode, StringComparison.OrdinalIgnoreCase) &&
                (!hostedOnly || l.HostedMaxMbps > 0)))
            .ToList();

    /// <summary>想定費用を、指定帯域以上でいちばん近いものから選ぶ。</summary>
    public CircuitCostAssumption? FindCircuit(string assumptionCode, decimal bandwidthMbps)
    {
        var rows = Circuits
            .Where(c => string.Equals(c.AssumptionCode, assumptionCode, StringComparison.OrdinalIgnoreCase))
            .OrderBy(c => c.BandwidthMbps)
            .ToList();

        if (rows.Count == 0) return null;
        return rows.FirstOrDefault(c => c.BandwidthMbps >= bandwidthMbps) ?? rows[^1];
    }
}
