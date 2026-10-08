/* =====================================================================
   07_migration_network.sql
   機能 (7) ネットワーク疎通コスト・経路確認シミュレーション用のテーブル。

   ・Direct Connect のロケーションとデリバリーパートナー
   ・接続方式 (専用線 / VPN / インターネット / IoT / 仮想デスクトップ)
   ・デバイス種別 (社内 PC / 社外ノート / タブレット / IoT)
   ・デバイスと接続方式の組み合わせごとの可否
   ・シミュレーション結果 (シナリオと経路の区間)

   01_schema.sql を流し直した環境では実行不要。
   実行後は db/deploy.ps1 -SeedOnly でマスターを投入してください。
   ===================================================================== */
USE [$(DbName)];
GO

SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

/* ---------- Direct Connect ロケーション ---------- */
IF OBJECT_ID(N'dbo.m_dx_location', N'U') IS NULL
CREATE TABLE dbo.m_dx_location
(
    dx_location_id   INT IDENTITY(1,1) NOT NULL CONSTRAINT pk_m_dx_location PRIMARY KEY,
    location_code    NVARCHAR(20)  NOT NULL,   -- EqTY2 / ATTC1 など。価格 SKU の接頭辞に合わせる
    location_name    NVARCHAR(120) NOT NULL,
    location_name_ja NVARCHAR(120) NOT NULL,
    city             NVARCHAR(60)  NOT NULL,
    region_code      NVARCHAR(40)  NOT NULL,   -- 接続先 AWS リージョン
    price_sku_prefix NVARCHAR(40)  NOT NULL,   -- APN1-EqTY2 など
    dedicated_speeds NVARCHAR(60)  NOT NULL,   -- '1G,10G,100G'
    /* リージョンまでの想定片道遅延。公開値が無いため距離からの想定値。 */
    assumed_rtt_ms   DECIMAL(6,2)  NOT NULL CONSTRAINT df_m_dx_location_rtt DEFAULT 2,
    display_order    INT           NOT NULL CONSTRAINT df_m_dx_location_order DEFAULT 100,
    is_active        BIT           NOT NULL CONSTRAINT df_m_dx_location_active DEFAULT 1,
    CONSTRAINT uq_m_dx_location UNIQUE (location_code)
);
GO

/* ---------- Direct Connect デリバリーパートナー ---------- */
IF OBJECT_ID(N'dbo.m_dx_partner', N'U') IS NULL
CREATE TABLE dbo.m_dx_partner
(
    dx_partner_id   INT IDENTITY(1,1) NOT NULL CONSTRAINT pk_m_dx_partner PRIMARY KEY,
    partner_code    NVARCHAR(40)  NOT NULL,
    partner_name    NVARCHAR(120) NOT NULL,
    partner_name_ja NVARCHAR(120) NOT NULL,
    partner_kind    NVARCHAR(40)  NOT NULL,   -- データセンター事業者 / 通信事業者 / NaaS など
    summary         NVARCHAR(400) NULL,
    doc_url         NVARCHAR(400) NULL,
    display_order   INT           NOT NULL CONSTRAINT df_m_dx_partner_order DEFAULT 100,
    is_active       BIT           NOT NULL CONSTRAINT df_m_dx_partner_active DEFAULT 1,
    CONSTRAINT uq_m_dx_partner UNIQUE (partner_code)
);
GO

/* ---------- パートナー × ロケーション ----------
   capacity_symbol は AWS 公式パートナー表の記号。
     ''  : 専用接続のみ
     'H' : ホスト型接続 50 Mbps〜500 Mbps
     'G' : ホスト型接続 50 Mbps〜10 Gbps
     'F' : ホスト型接続 50 Mbps〜25 Gbps
*/
IF OBJECT_ID(N'dbo.m_dx_partner_location', N'U') IS NULL
CREATE TABLE dbo.m_dx_partner_location
(
    dx_partner_location_id INT IDENTITY(1,1) NOT NULL CONSTRAINT pk_m_dx_partner_location PRIMARY KEY,
    dx_partner_id        INT          NOT NULL,
    dx_location_id       INT          NOT NULL,
    supports_dedicated   BIT          NOT NULL CONSTRAINT df_m_dxpl_ded DEFAULT 0,
    capacity_symbol      NVARCHAR(2)  NOT NULL CONSTRAINT df_m_dxpl_sym DEFAULT N'',
    hosted_max_mbps      INT          NOT NULL CONSTRAINT df_m_dxpl_max DEFAULT 0,
    remarks              NVARCHAR(300) NULL,
    CONSTRAINT uq_m_dx_partner_location UNIQUE (dx_partner_id, dx_location_id),
    CONSTRAINT fk_m_dxpl_partner  FOREIGN KEY (dx_partner_id)  REFERENCES dbo.m_dx_partner(dx_partner_id) ON DELETE CASCADE,
    CONSTRAINT fk_m_dxpl_location FOREIGN KEY (dx_location_id) REFERENCES dbo.m_dx_location(dx_location_id) ON DELETE CASCADE
);
GO

/* ---------- 接続方式 ---------- */
IF OBJECT_ID(N'dbo.m_connection_method', N'U') IS NULL
CREATE TABLE dbo.m_connection_method
(
    method_id        INT IDENTITY(1,1) NOT NULL CONSTRAINT pk_m_connection_method PRIMARY KEY,
    method_code      NVARCHAR(40)  NOT NULL,
    method_name      NVARCHAR(120) NOT NULL,
    method_name_ja   NVARCHAR(120) NOT NULL,
    category         NVARCHAR(40)  NOT NULL,   -- 専用線 / VPN / インターネット / 仮想デスクトップ / IoT
    summary          NVARCHAR(400) NOT NULL,
    transport        NVARCHAR(160) NOT NULL,   -- 'TCP 8883' のようなプロトコルとポート
    encryption       NVARCHAR(120) NOT NULL,
    authentication   NVARCHAR(160) NULL,
    min_mbps         DECIMAL(12,4) NOT NULL CONSTRAINT df_m_cm_min DEFAULT 0,
    max_mbps         DECIMAL(12,4) NOT NULL CONSTRAINT df_m_cm_max DEFAULT 0,   -- 0 = 回線依存
    /* 接続方式そのものが上乗せする往復遅延の想定値 (公開値が無いため想定)。 */
    assumed_rtt_ms   DECIMAL(6,2)  NOT NULL CONSTRAINT df_m_cm_rtt DEFAULT 0,
    needs_dx_location BIT          NOT NULL CONSTRAINT df_m_cm_dx DEFAULT 0,
    is_private_path  BIT           NOT NULL CONSTRAINT df_m_cm_priv DEFAULT 0,
    doc_url          NVARCHAR(400) NULL,
    remarks          NVARCHAR(1000) NULL,
    display_order    INT           NOT NULL CONSTRAINT df_m_cm_order DEFAULT 100,
    is_active        BIT           NOT NULL CONSTRAINT df_m_cm_active DEFAULT 1,
    CONSTRAINT uq_m_connection_method UNIQUE (method_code)
);
GO

/* ---------- デバイス種別 ---------- */
IF OBJECT_ID(N'dbo.m_device_profile', N'U') IS NULL
CREATE TABLE dbo.m_device_profile
(
    device_id        INT IDENTITY(1,1) NOT NULL CONSTRAINT pk_m_device_profile PRIMARY KEY,
    device_code      NVARCHAR(40)  NOT NULL,
    device_name_ja   NVARCHAR(120) NOT NULL,
    category         NVARCHAR(40)  NOT NULL,   -- 社内端末 / 社外端末 / タブレット / IoT
    access_name      NVARCHAR(120) NOT NULL,   -- 代表的なアクセス回線
    downlink_mbps    DECIMAL(12,4) NOT NULL CONSTRAINT df_m_dp_down DEFAULT 0,
    uplink_mbps      DECIMAL(12,4) NOT NULL CONSTRAINT df_m_dp_up DEFAULT 0,
    /* アクセス回線側の往復遅延の想定値 (実測値ではない)。 */
    assumed_rtt_ms   DECIMAL(6,2)  NOT NULL CONSTRAINT df_m_dp_rtt DEFAULT 20,
    is_corporate_net BIT           NOT NULL CONSTRAINT df_m_dp_corp DEFAULT 0,
    summary          NVARCHAR(400) NOT NULL,
    remarks          NVARCHAR(1000) NULL,
    display_order    INT           NOT NULL CONSTRAINT df_m_dp_order DEFAULT 100,
    is_active        BIT           NOT NULL CONSTRAINT df_m_dp_active DEFAULT 1,
    CONSTRAINT uq_m_device_profile UNIQUE (device_code)
);
GO

/* ---------- デバイス × 接続方式 の可否 ----------
   support_level  0 = 不可 / 1 = 条件付き / 2 = 可
*/
IF OBJECT_ID(N'dbo.m_device_method_support', N'U') IS NULL
CREATE TABLE dbo.m_device_method_support
(
    support_id     INT IDENTITY(1,1) NOT NULL CONSTRAINT pk_m_device_method_support PRIMARY KEY,
    device_id      INT           NOT NULL,
    method_id      INT           NOT NULL,
    support_level  TINYINT       NOT NULL CONSTRAINT df_m_dms_level DEFAULT 2,
    condition_note NVARCHAR(1000) NULL,
    source_url     NVARCHAR(400) NULL,
    /* 公開情報で裏が取れていない判断は 1。画面と帳票で「想定」と明示する。 */
    is_assumed     BIT           NOT NULL CONSTRAINT df_m_dms_assumed DEFAULT 0,
    CONSTRAINT uq_m_device_method_support UNIQUE (device_id, method_id),
    CONSTRAINT ck_m_dms_level CHECK (support_level IN (0, 1, 2)),
    CONSTRAINT fk_m_dms_device FOREIGN KEY (device_id) REFERENCES dbo.m_device_profile(device_id) ON DELETE CASCADE,
    CONSTRAINT fk_m_dms_method FOREIGN KEY (method_id) REFERENCES dbo.m_connection_method(method_id) ON DELETE CASCADE
);
GO

/* ---------- 回線事業者側の費用の想定値 ----------
   AWS の価格 API には載らない「自社から DX ロケーションまでの回線費用」。
   公開定価が無いので代表的な水準を想定値として持ち、画面で必ず想定と明示する。
*/
IF OBJECT_ID(N'dbo.m_circuit_cost_assumption', N'U') IS NULL
CREATE TABLE dbo.m_circuit_cost_assumption
(
    assumption_id    INT IDENTITY(1,1) NOT NULL CONSTRAINT pk_m_circuit_cost PRIMARY KEY,
    assumption_code  NVARCHAR(60)  NOT NULL,
    item_name        NVARCHAR(160) NOT NULL,
    bandwidth_mbps   INT           NOT NULL,
    monthly_jpy      DECIMAL(18,2) NOT NULL,
    initial_jpy      DECIMAL(18,2) NOT NULL CONSTRAINT df_m_cc_init DEFAULT 0,
    basis            NVARCHAR(400) NOT NULL,
    CONSTRAINT uq_m_circuit_cost UNIQUE (assumption_code, bandwidth_mbps)
);
GO

/* ---------- 保存したシナリオ ---------- */
IF OBJECT_ID(N'dbo.t_network_scenario', N'U') IS NULL
CREATE TABLE dbo.t_network_scenario
(
    scenario_id      INT IDENTITY(1,1) NOT NULL CONSTRAINT pk_t_network_scenario PRIMARY KEY,
    scenario_name    NVARCHAR(160) NOT NULL,
    description      NVARCHAR(1000) NULL,
    region_id        INT           NULL,
    device_code      NVARCHAR(40)  NOT NULL,
    method_code      NVARCHAR(40)  NOT NULL,
    dx_location_code NVARCHAR(20)  NULL,
    dx_partner_code  NVARCHAR(40)  NULL,
    bandwidth_mbps   DECIMAL(12,4) NOT NULL CONSTRAINT df_t_ns_bw DEFAULT 0,
    monthly_gb       DECIMAL(18,4) NOT NULL CONSTRAINT df_t_ns_gb DEFAULT 0,
    device_count     INT           NOT NULL CONSTRAINT df_t_ns_dev DEFAULT 1,
    redundancy       NVARCHAR(20)  NOT NULL CONSTRAINT df_t_ns_red DEFAULT N'single',
    currency_code    NCHAR(3)      NOT NULL CONSTRAINT df_t_ns_cur DEFAULT N'USD',
    total_rtt_ms     DECIMAL(8,2)  NOT NULL CONSTRAINT df_t_ns_rtt DEFAULT 0,
    aws_monthly      DECIMAL(28,12) NOT NULL CONSTRAINT df_t_ns_aws DEFAULT 0,
    circuit_monthly_jpy DECIMAL(18,2) NOT NULL CONSTRAINT df_t_ns_cir DEFAULT 0,
    verdict          NVARCHAR(20)  NOT NULL CONSTRAINT df_t_ns_verdict DEFAULT N'ok',
    created_at       DATETIME2(0)  NOT NULL CONSTRAINT df_t_ns_created DEFAULT SYSDATETIME(),
    updated_at       DATETIME2(0)  NOT NULL CONSTRAINT df_t_ns_updated DEFAULT SYSDATETIME(),
    CONSTRAINT uq_t_network_scenario UNIQUE (scenario_name),
    CONSTRAINT ck_t_ns_verdict CHECK (verdict IN (N'ok', N'conditional', N'blocked')),
    CONSTRAINT fk_t_ns_region FOREIGN KEY (region_id) REFERENCES dbo.m_region(region_id)
);
GO

/* ---------- シナリオの経路の区間 ---------- */
IF OBJECT_ID(N'dbo.t_network_scenario_leg', N'U') IS NULL
CREATE TABLE dbo.t_network_scenario_leg
(
    leg_id        INT IDENTITY(1,1) NOT NULL CONSTRAINT pk_t_network_leg PRIMARY KEY,
    scenario_id   INT           NOT NULL,
    seq_no        INT           NOT NULL,
    leg_name      NVARCHAR(160) NOT NULL,
    leg_kind      NVARCHAR(40)  NOT NULL,   -- 端末 / アクセス回線 / パートナー網 / DXロケーション / AWS
    detail        NVARCHAR(400) NULL,
    rtt_ms        DECIMAL(8,2)  NOT NULL CONSTRAINT df_t_nl_rtt DEFAULT 0,
    bandwidth_mbps DECIMAL(12,4) NOT NULL CONSTRAINT df_t_nl_bw DEFAULT 0,
    is_encrypted  BIT           NOT NULL CONSTRAINT df_t_nl_enc DEFAULT 0,
    is_assumed    BIT           NOT NULL CONSTRAINT df_t_nl_assumed DEFAULT 0,
    CONSTRAINT uq_t_network_leg UNIQUE (scenario_id, seq_no),
    CONSTRAINT fk_t_nl_scenario FOREIGN KEY (scenario_id) REFERENCES dbo.t_network_scenario(scenario_id) ON DELETE CASCADE
);
GO

/* ---------- シナリオの費用明細 ---------- */
IF OBJECT_ID(N'dbo.t_network_scenario_cost', N'U') IS NULL
CREATE TABLE dbo.t_network_scenario_cost
(
    cost_id       INT IDENTITY(1,1) NOT NULL CONSTRAINT pk_t_network_cost PRIMARY KEY,
    scenario_id   INT           NOT NULL,
    seq_no        INT           NOT NULL,
    item_name     NVARCHAR(200) NOT NULL,
    payer         NVARCHAR(20)  NOT NULL,   -- AWS / 回線事業者
    sku_name      NVARCHAR(200) NULL,
    unit_name     NVARCHAR(60)  NULL,
    unit_price    DECIMAL(28,12) NOT NULL CONSTRAINT df_t_nc_up DEFAULT 0,
    quantity      DECIMAL(18,4) NOT NULL CONSTRAINT df_t_nc_qty DEFAULT 0,
    monthly_cost  DECIMAL(28,12) NOT NULL CONSTRAINT df_t_nc_cost DEFAULT 0,
    currency_code NCHAR(3)      NOT NULL CONSTRAINT df_t_nc_cur DEFAULT N'USD',
    is_assumed    BIT           NOT NULL CONSTRAINT df_t_nc_assumed DEFAULT 0,
    basis         NVARCHAR(400) NULL,
    CONSTRAINT uq_t_network_cost UNIQUE (scenario_id, seq_no),
    CONSTRAINT fk_t_nc_scenario FOREIGN KEY (scenario_id) REFERENCES dbo.t_network_scenario(scenario_id) ON DELETE CASCADE
);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'ix_t_network_scenario_updated')
    CREATE INDEX ix_t_network_scenario_updated ON dbo.t_network_scenario (updated_at DESC);
GO

IF OBJECT_ID(N'dbo.v_network_scenario_summary', N'V') IS NOT NULL
    DROP VIEW dbo.v_network_scenario_summary;
GO

CREATE VIEW dbo.v_network_scenario_summary
AS
SELECT  s.scenario_id,
        s.scenario_name,
        s.description,
        s.device_code,
        d.device_name_ja,
        s.method_code,
        m.method_name_ja,
        m.category AS method_category,
        s.dx_location_code,
        l.location_name_ja,
        s.dx_partner_code,
        p.partner_name_ja,
        s.bandwidth_mbps,
        s.monthly_gb,
        s.device_count,
        s.redundancy,
        s.currency_code,
        s.total_rtt_ms,
        s.aws_monthly,
        s.circuit_monthly_jpy,
        s.verdict,
        s.created_at,
        s.updated_at,
        r.arm_region_name,
        r.region_label,
        (SELECT COUNT(*) FROM dbo.t_network_scenario_leg g WHERE g.scenario_id = s.scenario_id) AS leg_count,
        (SELECT COUNT(*) FROM dbo.t_network_scenario_cost c WHERE c.scenario_id = s.scenario_id) AS cost_count
FROM dbo.t_network_scenario AS s
LEFT JOIN dbo.m_region           AS r ON r.region_id = s.region_id
LEFT JOIN dbo.m_device_profile   AS d ON d.device_code = s.device_code
LEFT JOIN dbo.m_connection_method AS m ON m.method_code = s.method_code
LEFT JOIN dbo.m_dx_location      AS l ON l.location_code = s.dx_location_code
LEFT JOIN dbo.m_dx_partner       AS p ON p.partner_code = s.dx_partner_code;
GO

PRINT N'network simulation tables created';
GO
