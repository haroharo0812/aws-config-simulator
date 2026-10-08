using AwsConfigSim.Core.Models;
using AwsConfigSim.Core.Network;
using Microsoft.Data.SqlClient;

namespace AwsConfigSim.Core.Data;

/// <summary>
/// 機能 (7) ネットワーク経路シミュレーションのマスターとシナリオの読み書き。
/// </summary>
public sealed class NetworkRepository : INetworkPriceLookup
{
    private readonly SqlConnectionFactory _factory;

    public NetworkRepository(SqlConnectionFactory factory) => _factory = factory;

    // ---------------------------------------------------------------- マスター

    public IReadOnlyList<DxLocation> GetLocations()
    {
        const string sql = """
            SET NOCOUNT ON;
            SELECT dx_location_id, location_code, location_name, location_name_ja, city,
                   region_code, price_sku_prefix, dedicated_speeds, assumed_rtt_ms, display_order
            FROM dbo.m_dx_location WHERE is_active = 1
            ORDER BY display_order, location_code;
            """;

        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        using var r = cmd.ExecuteReader();

        var list = new List<DxLocation>();
        while (r.Read())
        {
            list.Add(new DxLocation
            {
                DxLocationId = r.GetInt32(0),
                LocationCode = r.GetString(1),
                LocationName = r.GetString(2),
                LocationNameJa = r.GetString(3),
                City = r.GetString(4),
                RegionCode = r.GetString(5),
                PriceSkuPrefix = r.GetString(6),
                DedicatedSpeeds = r.GetString(7),
                AssumedRttMs = r.GetDecimal(8),
                DisplayOrder = r.GetInt32(9),
            });
        }
        return list;
    }

    /// <summary>パートナーを、対応ロケーションつきで返す。</summary>
    public IReadOnlyList<DxPartner> GetPartners()
    {
        const string sql = """
            SET NOCOUNT ON;
            SELECT dx_partner_id, partner_code, partner_name, partner_name_ja, partner_kind,
                   summary, doc_url, display_order
            FROM dbo.m_dx_partner WHERE is_active = 1
            ORDER BY display_order, partner_code;

            SELECT pl.dx_partner_id, pl.dx_location_id, p.partner_code, l.location_code,
                   pl.supports_dedicated, pl.capacity_symbol, pl.hosted_max_mbps, pl.remarks
            FROM dbo.m_dx_partner_location AS pl
            INNER JOIN dbo.m_dx_partner  AS p ON p.dx_partner_id  = pl.dx_partner_id
            INNER JOIN dbo.m_dx_location AS l ON l.dx_location_id = pl.dx_location_id
            ORDER BY pl.dx_partner_id, l.display_order;
            """;

        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        using var r = cmd.ExecuteReader();

        var partners = new List<DxPartner>();
        var byId = new Dictionary<int, DxPartner>();
        while (r.Read())
        {
            var p = new DxPartner
            {
                DxPartnerId = r.GetInt32(0),
                PartnerCode = r.GetString(1),
                PartnerName = r.GetString(2),
                PartnerNameJa = r.GetString(3),
                PartnerKind = r.GetString(4),
                Summary = r.GetNullableString(5),
                DocUrl = r.GetNullableString(6),
                DisplayOrder = r.GetInt32(7),
            };
            partners.Add(p);
            byId[p.DxPartnerId] = p;
        }

        if (r.NextResult())
        {
            while (r.Read())
            {
                var link = new DxPartnerLocation
                {
                    DxPartnerId = r.GetInt32(0),
                    DxLocationId = r.GetInt32(1),
                    PartnerCode = r.GetString(2),
                    LocationCode = r.GetString(3),
                    SupportsDedicated = r.GetBoolean(4),
                    CapacitySymbol = r.GetString(5),
                    HostedMaxMbps = r.GetInt32(6),
                    Remarks = r.GetNullableString(7),
                };
                if (byId.TryGetValue(link.DxPartnerId, out var p)) p.Locations.Add(link);
            }
        }

        return partners;
    }

    public IReadOnlyList<ConnectionMethod> GetMethods()
    {
        const string sql = """
            SET NOCOUNT ON;
            SELECT method_id, method_code, method_name, method_name_ja, category, summary,
                   transport, encryption, authentication, min_mbps, max_mbps, assumed_rtt_ms,
                   needs_dx_location, is_private_path, doc_url, remarks, display_order
            FROM dbo.m_connection_method WHERE is_active = 1
            ORDER BY display_order, method_code;
            """;

        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        using var r = cmd.ExecuteReader();

        var list = new List<ConnectionMethod>();
        while (r.Read())
        {
            list.Add(new ConnectionMethod
            {
                MethodId = r.GetInt32(0),
                MethodCode = r.GetString(1),
                MethodName = r.GetString(2),
                MethodNameJa = r.GetString(3),
                Category = r.GetString(4),
                Summary = r.GetString(5),
                Transport = r.GetString(6),
                Encryption = r.GetString(7),
                Authentication = r.GetNullableString(8),
                MinMbps = r.GetDecimal(9),
                MaxMbps = r.GetDecimal(10),
                AssumedRttMs = r.GetDecimal(11),
                NeedsDxLocation = r.GetBoolean(12),
                IsPrivatePath = r.GetBoolean(13),
                DocUrl = r.GetNullableString(14),
                Remarks = r.GetNullableString(15),
                DisplayOrder = r.GetInt32(16),
            });
        }
        return list;
    }

    public IReadOnlyList<DeviceProfile> GetDevices()
    {
        const string sql = """
            SET NOCOUNT ON;
            SELECT device_id, device_code, device_name_ja, category, access_name,
                   downlink_mbps, uplink_mbps, assumed_rtt_ms, is_corporate_net,
                   summary, remarks, display_order
            FROM dbo.m_device_profile WHERE is_active = 1
            ORDER BY display_order, device_code;
            """;

        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        using var r = cmd.ExecuteReader();

        var list = new List<DeviceProfile>();
        while (r.Read())
        {
            list.Add(new DeviceProfile
            {
                DeviceId = r.GetInt32(0),
                DeviceCode = r.GetString(1),
                DeviceNameJa = r.GetString(2),
                Category = r.GetString(3),
                AccessName = r.GetString(4),
                DownlinkMbps = r.GetDecimal(5),
                UplinkMbps = r.GetDecimal(6),
                AssumedRttMs = r.GetDecimal(7),
                IsCorporateNet = r.GetBoolean(8),
                Summary = r.GetString(9),
                Remarks = r.GetNullableString(10),
                DisplayOrder = r.GetInt32(11),
            });
        }
        return list;
    }

    public IReadOnlyList<DeviceMethodSupport> GetSupportMatrix()
    {
        const string sql = """
            SET NOCOUNT ON;
            SELECT s.device_id, s.method_id, d.device_code, m.method_code,
                   s.support_level, s.condition_note, s.source_url, s.is_assumed
            FROM dbo.m_device_method_support AS s
            INNER JOIN dbo.m_device_profile    AS d ON d.device_id = s.device_id
            INNER JOIN dbo.m_connection_method AS m ON m.method_id = s.method_id
            ORDER BY d.display_order, m.display_order;
            """;

        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        using var r = cmd.ExecuteReader();

        var list = new List<DeviceMethodSupport>();
        while (r.Read())
        {
            list.Add(new DeviceMethodSupport
            {
                DeviceId = r.GetInt32(0),
                MethodId = r.GetInt32(1),
                DeviceCode = r.GetString(2),
                MethodCode = r.GetString(3),
                SupportLevel = r.GetByte(4),
                ConditionNote = r.GetNullableString(5),
                SourceUrl = r.GetNullableString(6),
                IsAssumed = r.GetBoolean(7),
            });
        }
        return list;
    }

    public IReadOnlyList<CircuitCostAssumption> GetCircuitAssumptions()
    {
        const string sql = """
            SET NOCOUNT ON;
            SELECT assumption_id, assumption_code, item_name, bandwidth_mbps,
                   monthly_jpy, initial_jpy, basis
            FROM dbo.m_circuit_cost_assumption
            ORDER BY assumption_code, bandwidth_mbps;
            """;

        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        using var r = cmd.ExecuteReader();

        var list = new List<CircuitCostAssumption>();
        while (r.Read())
        {
            list.Add(new CircuitCostAssumption
            {
                AssumptionId = r.GetInt32(0),
                AssumptionCode = r.GetString(1),
                ItemName = r.GetString(2),
                BandwidthMbps = r.GetInt32(3),
                MonthlyJpy = r.GetDecimal(4),
                InitialJpy = r.GetDecimal(5),
                Basis = r.GetString(6),
            });
        }
        return list;
    }

    /// <summary>
    /// 価格表から、SKU 名が完全一致する従量課金の単価を引く。
    /// 同じ SKU に段階料金の行が複数あるときは最初の段 (下限が最小) を採る。
    /// </summary>
    public decimal? FindUnitPrice(string serviceCode, string skuName, int regionId, string currencyCode)
    {
        const string sql = """
            SET NOCOUNT ON;
            DECLARE @globalRegionId INT =
                (SELECT region_id FROM dbo.m_region WHERE arm_region_name = N'global');

            SELECT TOP (1) p.retail_price, p.unit_of_measure
            FROM dbo.t_service_price AS p
            INNER JOIN dbo.m_service AS s ON s.service_id = p.service_id
            WHERE s.service_code = @serviceCode
              AND p.sku_name = @skuName
              AND (p.region_id = @regionId OR p.region_id = @globalRegionId)
              AND p.currency_code = @currency
              AND p.price_type = @onDemand
              AND p.reservation_term = N''
            ORDER BY CASE WHEN p.region_id = @regionId THEN 0 ELSE 1 END,
                     p.tier_minimum_units,
                     p.retail_price DESC;
            """;

        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@serviceCode", serviceCode);
        cmd.Parameters.AddWithValue("@skuName", skuName);
        cmd.Parameters.AddWithValue("@regionId", regionId);
        cmd.Parameters.AddWithValue("@currency", currencyCode);
        cmd.Parameters.AddWithValue("@onDemand", PriceTypes.OnDemand);

        using var r = cmd.ExecuteReader();
        return r.Read() ? r.GetDecimal(0) : null;
    }

    // ---------------------------------------------------------------- シナリオ

    public IReadOnlyList<NetworkScenarioSummary> GetScenarios(int limit = 200)
    {
        const string sql = """
            SET NOCOUNT ON;
            SELECT TOP (@limit)
                   scenario_id, scenario_name, description, device_code, device_name_ja,
                   method_code, method_name_ja, method_category, dx_location_code, location_name_ja,
                   dx_partner_code, partner_name_ja, bandwidth_mbps, monthly_gb, device_count,
                   redundancy, currency_code, total_rtt_ms, aws_monthly, circuit_monthly_jpy,
                   verdict, region_label, leg_count, cost_count, created_at, updated_at
            FROM dbo.v_network_scenario_summary
            ORDER BY updated_at DESC, scenario_id DESC;
            """;

        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@limit", limit);
        using var r = cmd.ExecuteReader();

        var list = new List<NetworkScenarioSummary>();
        while (r.Read())
        {
            list.Add(new NetworkScenarioSummary
            {
                ScenarioId = r.GetInt32(0),
                ScenarioName = r.GetString(1),
                Description = r.GetNullableString(2),
                DeviceCode = r.GetString(3),
                DeviceNameJa = r.GetNullableString(4),
                MethodCode = r.GetString(5),
                MethodNameJa = r.GetNullableString(6),
                MethodCategory = r.GetNullableString(7),
                DxLocationCode = r.GetNullableString(8),
                LocationNameJa = r.GetNullableString(9),
                DxPartnerCode = r.GetNullableString(10),
                PartnerNameJa = r.GetNullableString(11),
                BandwidthMbps = r.GetDecimal(12),
                MonthlyGb = r.GetDecimal(13),
                DeviceCount = r.GetInt32(14),
                Redundancy = r.GetString(15),
                CurrencyCode = r.GetString(16).Trim(),
                TotalRttMs = r.GetDecimal(17),
                AwsMonthly = r.GetDecimal(18),
                CircuitMonthlyJpy = r.GetDecimal(19),
                Verdict = r.GetString(20),
                RegionLabel = r.GetNullableString(21),
                LegCount = r.GetInt32(22),
                CostCount = r.GetInt32(23),
                CreatedAt = r.GetDateTime(24),
                UpdatedAt = r.GetDateTime(25),
            });
        }
        return list;
    }

    public bool ScenarioNameExists(string name, int? exceptId = null)
    {
        const string sql = """
            SET NOCOUNT ON;
            SELECT COUNT(*) FROM dbo.t_network_scenario
            WHERE scenario_name = @name AND (@exceptId IS NULL OR scenario_id <> @exceptId);
            """;

        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@name", name);
        cmd.Parameters.AddWithValue("@exceptId", (object?)exceptId ?? DBNull.Value);
        return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
    }

    /// <summary>
    /// シナリオを保存する。経路と費用はいったん消してから入れ直す。
    /// 区間の番号と費用の明細は入れ替わりが多く、差分更新にすると対応付けが壊れやすいため。
    /// </summary>
    public int Save(NetworkScenarioResult result, int? scenarioId = null)
    {
        var req = result.Request;

        using var cn = _factory.CreateOpen();
        using var tx = cn.BeginTransaction();
        try
        {
            int id;
            if (scenarioId is null)
            {
                const string insert = """
                    SET NOCOUNT ON;
                    INSERT INTO dbo.t_network_scenario
                        (scenario_name, description, region_id, device_code, method_code,
                         dx_location_code, dx_partner_code, bandwidth_mbps, monthly_gb, device_count,
                         redundancy, currency_code, total_rtt_ms, aws_monthly, circuit_monthly_jpy, verdict)
                    VALUES
                        (@name, @desc, @region, @device, @method, @loc, @partner, @bw, @gb, @count,
                         @red, @cur, @rtt, @aws, @circuit, @verdict);
                    SELECT CAST(SCOPE_IDENTITY() AS INT);
                    """;
                using var cmd = new SqlCommand(insert, cn, tx);
                BindHeader(cmd, result);
                id = Convert.ToInt32(cmd.ExecuteScalar());
            }
            else
            {
                const string update = """
                    SET NOCOUNT ON;
                    UPDATE dbo.t_network_scenario SET
                        scenario_name = @name, description = @desc, region_id = @region,
                        device_code = @device, method_code = @method, dx_location_code = @loc,
                        dx_partner_code = @partner, bandwidth_mbps = @bw, monthly_gb = @gb,
                        device_count = @count, redundancy = @red, currency_code = @cur,
                        total_rtt_ms = @rtt, aws_monthly = @aws, circuit_monthly_jpy = @circuit,
                        verdict = @verdict, updated_at = SYSDATETIME()
                    WHERE scenario_id = @id;

                    DELETE FROM dbo.t_network_scenario_leg  WHERE scenario_id = @id;
                    DELETE FROM dbo.t_network_scenario_cost WHERE scenario_id = @id;
                    """;
                using var cmd = new SqlCommand(update, cn, tx);
                BindHeader(cmd, result);
                cmd.Parameters.AddWithValue("@id", scenarioId.Value);
                cmd.ExecuteNonQuery();
                id = scenarioId.Value;
            }

            foreach (var leg in result.Legs)
            {
                const string legSql = """
                    SET NOCOUNT ON;
                    INSERT INTO dbo.t_network_scenario_leg
                        (scenario_id, seq_no, leg_name, leg_kind, detail, rtt_ms, bandwidth_mbps,
                         is_encrypted, is_assumed)
                    VALUES (@sid, @seq, @name, @kind, @detail, @rtt, @bw, @enc, @assumed);
                    """;
                using var cmd = new SqlCommand(legSql, cn, tx);
                cmd.Parameters.AddWithValue("@sid", id);
                cmd.Parameters.AddWithValue("@seq", leg.SeqNo);
                cmd.Parameters.AddWithValue("@name", leg.LegName);
                cmd.Parameters.AddWithValue("@kind", leg.LegKind);
                cmd.Parameters.AddWithValue("@detail", (object?)leg.Detail ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@rtt", leg.RttMs);
                cmd.Parameters.AddWithValue("@bw", leg.BandwidthMbps);
                cmd.Parameters.AddWithValue("@enc", leg.IsEncrypted);
                cmd.Parameters.AddWithValue("@assumed", leg.IsAssumed);
                cmd.ExecuteNonQuery();
            }

            foreach (var cost in result.Costs)
            {
                const string costSql = """
                    SET NOCOUNT ON;
                    INSERT INTO dbo.t_network_scenario_cost
                        (scenario_id, seq_no, item_name, payer, sku_name, unit_name,
                         unit_price, quantity, monthly_cost, currency_code, is_assumed, basis)
                    VALUES (@sid, @seq, @name, @payer, @sku, @unit, @up, @qty, @cost, @cur, @assumed, @basis);
                    """;
                using var cmd = new SqlCommand(costSql, cn, tx);
                cmd.Parameters.AddWithValue("@sid", id);
                cmd.Parameters.AddWithValue("@seq", cost.SeqNo);
                cmd.Parameters.AddWithValue("@name", cost.ItemName);
                cmd.Parameters.AddWithValue("@payer", cost.Payer);
                cmd.Parameters.AddWithValue("@sku", (object?)cost.SkuName ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@unit", (object?)cost.UnitName ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@up", cost.UnitPrice);
                cmd.Parameters.AddWithValue("@qty", cost.Quantity);
                cmd.Parameters.AddWithValue("@cost", cost.MonthlyCost);
                cmd.Parameters.AddWithValue("@cur", cost.CurrencyCode);
                cmd.Parameters.AddWithValue("@assumed", cost.IsAssumed);
                cmd.Parameters.AddWithValue("@basis", (object?)cost.Basis ?? DBNull.Value);
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
            return id;
        }
        catch
        {
            tx.Rollback();
            throw;
        }

        void BindHeader(SqlCommand cmd, NetworkScenarioResult res)
        {
            cmd.Parameters.AddWithValue("@name", res.Request.ScenarioName);
            cmd.Parameters.AddWithValue("@desc", (object?)res.Request.Description ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@region", res.Request.RegionId > 0 ? res.Request.RegionId : DBNull.Value);
            cmd.Parameters.AddWithValue("@device", res.Request.DeviceCode);
            cmd.Parameters.AddWithValue("@method", res.Request.MethodCode);
            cmd.Parameters.AddWithValue("@loc", (object?)res.Request.DxLocationCode ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@partner", (object?)res.Request.DxPartnerCode ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@bw", res.Request.BandwidthMbps);
            cmd.Parameters.AddWithValue("@gb", res.Request.MonthlyGb);
            cmd.Parameters.AddWithValue("@count", res.Request.DeviceCount);
            cmd.Parameters.AddWithValue("@red", res.Request.Redundancy);
            cmd.Parameters.AddWithValue("@cur", res.Request.CurrencyCode);
            cmd.Parameters.AddWithValue("@rtt", res.TotalRttMs);
            cmd.Parameters.AddWithValue("@aws", res.AwsMonthly);
            cmd.Parameters.AddWithValue("@circuit", res.CircuitMonthlyJpy);
            cmd.Parameters.AddWithValue("@verdict", res.Verdict);
        }
    }

    /// <summary>保存済みシナリオの入力条件を読み戻す。経路と費用は再計算する。</summary>
    public NetworkScenarioRequest? LoadRequest(int scenarioId)
    {
        const string sql = """
            SET NOCOUNT ON;
            SELECT s.scenario_name, s.description, ISNULL(s.region_id, 0), s.device_code, s.method_code,
                   s.dx_location_code, s.dx_partner_code, s.bandwidth_mbps, s.monthly_gb,
                   s.device_count, s.redundancy, s.currency_code, ISNULL(r.arm_region_name, N'')
            FROM dbo.t_network_scenario AS s
            LEFT JOIN dbo.m_region AS r ON r.region_id = s.region_id
            WHERE s.scenario_id = @id;
            """;

        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@id", scenarioId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;

        return new NetworkScenarioRequest
        {
            ScenarioName = r.GetString(0),
            Description = r.GetNullableString(1),
            RegionId = r.GetInt32(2),
            DeviceCode = r.GetString(3),
            MethodCode = r.GetString(4),
            DxLocationCode = r.GetNullableString(5),
            DxPartnerCode = r.GetNullableString(6),
            BandwidthMbps = r.GetDecimal(7),
            MonthlyGb = r.GetDecimal(8),
            DeviceCount = r.GetInt32(9),
            Redundancy = r.GetString(10),
            CurrencyCode = r.GetString(11).Trim(),
            RegionName = r.GetString(12),
        };
    }

    public void Delete(int scenarioId)
    {
        const string sql = "SET NOCOUNT ON; DELETE FROM dbo.t_network_scenario WHERE scenario_id = @id;";
        using var cn = _factory.CreateOpen();
        using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@id", scenarioId);
        cmd.ExecuteNonQuery();
    }
}
