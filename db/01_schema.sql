/* ============================================================
   AwsConfigSimDb : schema
   AWS Configuration Simulation System
   ============================================================ */
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

IF DB_ID(N'$(DbName)') IS NULL
BEGIN
    DECLARE @sql NVARCHAR(400) = N'CREATE DATABASE [$(DbName)]';
    EXEC sp_executesql @sql;
END
GO

/* SQL Server Express は新しい DB を AUTO_CLOSE ON で作る。使っていない間に DB が閉じ、
   アプリを起動するたびに開き直して数秒遅れるので OFF にする（既にある DB にも効く） */
IF EXISTS (SELECT 1 FROM sys.databases WHERE name = N'$(DbName)' AND is_auto_close_on = 1)
    ALTER DATABASE [$(DbName)] SET AUTO_CLOSE OFF;
GO

USE [$(DbName)];
GO

SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

/* ---------- drop (order matters) ---------- */
IF OBJECT_ID(N'dbo.v_network_scenario_summary', 'V') IS NOT NULL DROP VIEW dbo.v_network_scenario_summary;
IF OBJECT_ID(N'dbo.v_architecture_summary', 'V') IS NOT NULL DROP VIEW dbo.v_architecture_summary;
IF OBJECT_ID(N'dbo.v_service_catalog', 'V')      IS NOT NULL DROP VIEW dbo.v_service_catalog;
GO
IF OBJECT_ID(N'dbo.t_network_scenario_cost', 'U') IS NOT NULL DROP TABLE dbo.t_network_scenario_cost;
IF OBJECT_ID(N'dbo.t_network_scenario_leg', 'U')  IS NOT NULL DROP TABLE dbo.t_network_scenario_leg;
IF OBJECT_ID(N'dbo.t_network_scenario', 'U')      IS NOT NULL DROP TABLE dbo.t_network_scenario;
IF OBJECT_ID(N'dbo.m_device_method_support', 'U') IS NOT NULL DROP TABLE dbo.m_device_method_support;
IF OBJECT_ID(N'dbo.m_circuit_cost_assumption', 'U') IS NOT NULL DROP TABLE dbo.m_circuit_cost_assumption;
IF OBJECT_ID(N'dbo.m_device_profile', 'U')        IS NOT NULL DROP TABLE dbo.m_device_profile;
IF OBJECT_ID(N'dbo.m_connection_method', 'U')     IS NOT NULL DROP TABLE dbo.m_connection_method;
IF OBJECT_ID(N'dbo.m_dx_partner_location', 'U')   IS NOT NULL DROP TABLE dbo.m_dx_partner_location;
IF OBJECT_ID(N'dbo.m_dx_partner', 'U')            IS NOT NULL DROP TABLE dbo.m_dx_partner;
IF OBJECT_ID(N'dbo.m_dx_location', 'U')           IS NOT NULL DROP TABLE dbo.m_dx_location;
IF OBJECT_ID(N'dbo.t_architecture_export', 'U') IS NOT NULL DROP TABLE dbo.t_architecture_export;
IF OBJECT_ID(N'dbo.t_architecture_edge', 'U')   IS NOT NULL DROP TABLE dbo.t_architecture_edge;
IF OBJECT_ID(N'dbo.t_architecture_node', 'U')   IS NOT NULL DROP TABLE dbo.t_architecture_node;
IF OBJECT_ID(N'dbo.t_architecture', 'U')        IS NOT NULL DROP TABLE dbo.t_architecture;
IF OBJECT_ID(N'dbo.t_service_price', 'U')       IS NOT NULL DROP TABLE dbo.t_service_price;
IF OBJECT_ID(N'dbo.t_update_log', 'U')          IS NOT NULL DROP TABLE dbo.t_update_log;
IF OBJECT_ID(N'dbo.m_service', 'U')             IS NOT NULL DROP TABLE dbo.m_service;
IF OBJECT_ID(N'dbo.t_icon', 'U')                IS NOT NULL DROP TABLE dbo.t_icon;
IF OBJECT_ID(N'dbo.t_icon_package', 'U')        IS NOT NULL DROP TABLE dbo.t_icon_package;
IF OBJECT_ID(N'dbo.m_region', 'U')              IS NOT NULL DROP TABLE dbo.m_region;
IF OBJECT_ID(N'dbo.m_service_category', 'U')    IS NOT NULL DROP TABLE dbo.m_service_category;
IF OBJECT_ID(N'dbo.m_app_setting', 'U')         IS NOT NULL DROP TABLE dbo.m_app_setting;
GO

/* ---------- m_app_setting ---------- */
CREATE TABLE dbo.m_app_setting
(
    setting_key   NVARCHAR(80)  NOT NULL CONSTRAINT pk_m_app_setting PRIMARY KEY,
    setting_value NVARCHAR(400) NULL,
    remarks       NVARCHAR(200) NULL,
    updated_at    DATETIME2(0)  NOT NULL CONSTRAINT df_m_app_setting_upd DEFAULT SYSDATETIME()
);
GO

/* ---------- m_service_category ----------
   layer_no : layer index used by the automatic diagram layout
              0=Global/Edge 1=Network 2=Compute/App 3=Data
              4=Integration/AI 5=Security/Identity 6=Ops/Management
*/
CREATE TABLE dbo.m_service_category
(
    category_id   INT           NOT NULL IDENTITY(1,1) CONSTRAINT pk_m_service_category PRIMARY KEY,
    category_code NVARCHAR(60)  NOT NULL,
    category_name NVARCHAR(120) NOT NULL,
    icon_folder   NVARCHAR(120) NULL,
    layer_no      INT           NOT NULL CONSTRAINT df_m_service_category_layer DEFAULT 2,
    display_order INT           NOT NULL CONSTRAINT df_m_service_category_ord DEFAULT 100,
    is_active     BIT           NOT NULL CONSTRAINT df_m_service_category_act DEFAULT 1,
    CONSTRAINT uq_m_service_category_code UNIQUE (category_code),
    CONSTRAINT ck_m_service_category_layer CHECK (layer_no BETWEEN 0 AND 6)
);
GO

/* ---------- m_region ---------- */
CREATE TABLE dbo.m_region
(
    region_id       INT           NOT NULL IDENTITY(1,1) CONSTRAINT pk_m_region PRIMARY KEY,
    arm_region_name NVARCHAR(60)  NOT NULL,
    region_label    NVARCHAR(120) NOT NULL,
    geography       NVARCHAR(60)  NULL,
    display_order   INT           NOT NULL CONSTRAINT df_m_region_ord DEFAULT 100,
    is_active       BIT           NOT NULL CONSTRAINT df_m_region_act DEFAULT 1,
    CONSTRAINT uq_m_region_arm UNIQUE (arm_region_name)
);
GO

/* ---------- t_icon_package ---------- */
CREATE TABLE dbo.t_icon_package
(
    package_id    INT           NOT NULL IDENTITY(1,1) CONSTRAINT pk_t_icon_package PRIMARY KEY,
    version_tag   NVARCHAR(40)  NOT NULL,
    source_url    NVARCHAR(500) NOT NULL,
    file_size     BIGINT        NOT NULL CONSTRAINT df_t_icon_package_size DEFAULT 0,
    icon_count    INT           NOT NULL CONSTRAINT df_t_icon_package_cnt DEFAULT 0,
    extract_path  NVARCHAR(500) NULL,
    content_hash  NVARCHAR(64)  NULL,
    is_current    BIT           NOT NULL CONSTRAINT df_t_icon_package_cur DEFAULT 0,
    downloaded_at DATETIME2(0)  NOT NULL CONSTRAINT df_t_icon_package_dl DEFAULT SYSDATETIME()
);
GO

/* ---------- t_icon ---------- */
CREATE TABLE dbo.t_icon
(
    icon_id      INT            NOT NULL IDENTITY(1,1) CONSTRAINT pk_t_icon PRIMARY KEY,
    package_id   INT            NOT NULL,
    file_name    NVARCHAR(300)  NOT NULL,
    icon_folder  NVARCHAR(120)  NOT NULL CONSTRAINT df_t_icon_folder DEFAULT N'',
    icon_number  NVARCHAR(20)   NULL,
    icon_key     NVARCHAR(200)  NOT NULL,
    icon_title   NVARCHAR(200)  NOT NULL,
    svg_content  NVARCHAR(MAX)  NULL,
    file_path    NVARCHAR(500)  NULL,
    content_hash NVARCHAR(64)   NULL,
    created_at   DATETIME2(0)   NOT NULL CONSTRAINT df_t_icon_created DEFAULT SYSDATETIME(),
    CONSTRAINT fk_t_icon_package FOREIGN KEY (package_id)
        REFERENCES dbo.t_icon_package (package_id) ON DELETE CASCADE,
    CONSTRAINT uq_t_icon_pkg_file UNIQUE (package_id, icon_folder, file_name)
);
GO
CREATE INDEX ix_t_icon_key ON dbo.t_icon (icon_key) INCLUDE (package_id, icon_title);
GO

/* ---------- m_service ---------- */
CREATE TABLE dbo.m_service
(
    service_id      INT            NOT NULL IDENTITY(1,1) CONSTRAINT pk_m_service PRIMARY KEY,
    service_code    NVARCHAR(160)  NOT NULL,
    service_name    NVARCHAR(200)  NOT NULL,
    display_name_ja NVARCHAR(200)  NULL,
    category_id     INT            NOT NULL,
    service_family  NVARCHAR(100)  NULL,
    summary         NVARCHAR(400)  NULL,
    description     NVARCHAR(MAX)  NULL,
    doc_url         NVARCHAR(400)  NULL,
    icon_key        NVARCHAR(200)  NULL,
    icon_id         INT            NULL,
    default_sku     NVARCHAR(200)  NULL,
    default_unit    NVARCHAR(60)   NULL,
    default_monthly_units DECIMAL(18,4) NOT NULL CONSTRAINT df_m_service_units DEFAULT 1,
    is_seed         BIT            NOT NULL CONSTRAINT df_m_service_seed DEFAULT 0,
    is_active       BIT            NOT NULL CONSTRAINT df_m_service_act DEFAULT 1,
    created_at      DATETIME2(0)   NOT NULL CONSTRAINT df_m_service_created DEFAULT SYSDATETIME(),
    updated_at      DATETIME2(0)   NOT NULL CONSTRAINT df_m_service_updated DEFAULT SYSDATETIME(),
    CONSTRAINT uq_m_service_code UNIQUE (service_code),
    CONSTRAINT fk_m_service_category FOREIGN KEY (category_id)
        REFERENCES dbo.m_service_category (category_id),
    CONSTRAINT fk_m_service_icon FOREIGN KEY (icon_id)
        REFERENCES dbo.t_icon (icon_id)
);
GO
CREATE INDEX ix_m_service_name ON dbo.m_service (service_name);
CREATE INDEX ix_m_service_category ON dbo.m_service (category_id) INCLUDE (service_name, summary);
GO

/* ---------- t_service_price ---------- */
CREATE TABLE dbo.t_service_price
(
    price_id           BIGINT         NOT NULL IDENTITY(1,1) CONSTRAINT pk_t_service_price PRIMARY KEY,
    service_id         INT            NOT NULL,
    region_id          INT            NOT NULL,
    meter_id           NVARCHAR(60)   NOT NULL CONSTRAINT df_t_service_price_meter DEFAULT N'',
    meter_name         NVARCHAR(200)  NULL,
    sku_name           NVARCHAR(200)  NOT NULL CONSTRAINT df_t_service_price_sku DEFAULT N'',
    product_name       NVARCHAR(300)  NULL,
    arm_sku_name       NVARCHAR(200)  NULL,
    price_type         NVARCHAR(40)   NOT NULL CONSTRAINT df_t_service_price_type DEFAULT N'OnDemand',
    reservation_term   NVARCHAR(40)   NOT NULL CONSTRAINT df_t_service_price_term DEFAULT N'',
    unit_of_measure    NVARCHAR(60)   NULL,
    retail_price       DECIMAL(28,12) NOT NULL CONSTRAINT df_t_service_price_retail DEFAULT 0,
    unit_price         DECIMAL(28,12) NOT NULL CONSTRAINT df_t_service_price_unit DEFAULT 0,
    currency_code      NCHAR(3)       NOT NULL CONSTRAINT df_t_service_price_cur DEFAULT N'JPY',
    tier_minimum_units DECIMAL(28,12) NOT NULL CONSTRAINT df_t_service_price_tier DEFAULT 0,
    is_primary_region  BIT            NOT NULL CONSTRAINT df_t_service_price_prim DEFAULT 0,
    effective_start    DATETIME2(0)   NULL,
    source             NVARCHAR(30)   NOT NULL CONSTRAINT df_t_service_price_src DEFAULT N'seed',
    fetched_at         DATETIME2(0)   NOT NULL CONSTRAINT df_t_service_price_fetched DEFAULT SYSDATETIME(),
    CONSTRAINT fk_t_service_price_service FOREIGN KEY (service_id)
        REFERENCES dbo.m_service (service_id) ON DELETE CASCADE,
    CONSTRAINT fk_t_service_price_region FOREIGN KEY (region_id)
        REFERENCES dbo.m_region (region_id),
    CONSTRAINT uq_t_service_price UNIQUE
        (service_id, region_id, meter_id, sku_name, price_type, reservation_term, currency_code)
);
GO
CREATE INDEX ix_t_service_price_lookup
    ON dbo.t_service_price (service_id, region_id, currency_code, price_type)
    INCLUDE (retail_price, unit_of_measure, sku_name);
GO

/* ---------- t_update_log ---------- */
CREATE TABLE dbo.t_update_log
(
    log_id        BIGINT        NOT NULL IDENTITY(1,1) CONSTRAINT pk_t_update_log PRIMARY KEY,
    update_type   NVARCHAR(40)  NOT NULL,
    status        NVARCHAR(20)  NOT NULL,
    started_at    DATETIME2(0)  NOT NULL,
    finished_at   DATETIME2(0)  NULL,
    added_count   INT           NOT NULL CONSTRAINT df_t_update_log_add DEFAULT 0,
    updated_count INT           NOT NULL CONSTRAINT df_t_update_log_upd DEFAULT 0,
    skipped_count INT           NOT NULL CONSTRAINT df_t_update_log_skp DEFAULT 0,
    message       NVARCHAR(MAX) NULL
);
GO
CREATE INDEX ix_t_update_log_started ON dbo.t_update_log (started_at DESC);
GO

/* ---------- t_architecture ---------- */
CREATE TABLE dbo.t_architecture
(
    architecture_id   INT            NOT NULL IDENTITY(1,1) CONSTRAINT pk_t_architecture PRIMARY KEY,
    architecture_name NVARCHAR(200)  NOT NULL,
    description       NVARCHAR(MAX)  NULL,
    region_id         INT            NULL,
    currency_code     NCHAR(3)       NOT NULL CONSTRAINT df_t_architecture_cur DEFAULT N'JPY',
    base_currency_code NCHAR(3)      NOT NULL CONSTRAINT df_t_architecture_basecur DEFAULT N'USD',
    layout_mode       NVARCHAR(20)   NOT NULL CONSTRAINT df_t_architecture_layout DEFAULT N'layered',
    canvas_width      INT            NOT NULL CONSTRAINT df_t_architecture_w DEFAULT 1600,
    canvas_height     INT            NOT NULL CONSTRAINT df_t_architecture_h DEFAULT 1000,
    monthly_total     DECIMAL(19,2)  NOT NULL CONSTRAINT df_t_architecture_total DEFAULT 0,
    base_monthly_total DECIMAL(19,2) NOT NULL CONSTRAINT df_t_architecture_basetotal DEFAULT 0,
    created_by        NVARCHAR(100)  NULL,
    created_at        DATETIME2(0)   NOT NULL CONSTRAINT df_t_architecture_created DEFAULT SYSDATETIME(),
    updated_at        DATETIME2(0)   NOT NULL CONSTRAINT df_t_architecture_updated DEFAULT SYSDATETIME(),
    CONSTRAINT fk_t_architecture_region FOREIGN KEY (region_id) REFERENCES dbo.m_region (region_id)
);
GO

/* ---------- t_architecture_node ---------- */
CREATE TABLE dbo.t_architecture_node
(
    node_id         INT            NOT NULL IDENTITY(1,1) CONSTRAINT pk_t_architecture_node PRIMARY KEY,
    architecture_id INT            NOT NULL,
    service_id      INT            NOT NULL,
    node_label      NVARCHAR(200)  NOT NULL,
    layer_no        INT            NOT NULL CONSTRAINT df_t_arch_node_layer DEFAULT 2,
    seq_no          INT            NOT NULL CONSTRAINT df_t_arch_node_seq DEFAULT 0,
    pos_x           INT            NOT NULL CONSTRAINT df_t_arch_node_x DEFAULT 0,
    pos_y           INT            NOT NULL CONSTRAINT df_t_arch_node_y DEFAULT 0,
    width           INT            NOT NULL CONSTRAINT df_t_arch_node_w DEFAULT 190,
    height          INT            NOT NULL CONSTRAINT df_t_arch_node_h DEFAULT 120,
    quantity        DECIMAL(18,4)  NOT NULL CONSTRAINT df_t_arch_node_qty DEFAULT 1,
    monthly_units   DECIMAL(18,4)  NOT NULL CONSTRAINT df_t_arch_node_units DEFAULT 1,
    unit_price      DECIMAL(28,12) NOT NULL CONSTRAINT df_t_arch_node_price DEFAULT 0,
    base_unit_price DECIMAL(28,12) NOT NULL CONSTRAINT df_t_arch_node_baseprice DEFAULT 0,
    unit_of_measure NVARCHAR(60)   NULL,
    sku_name        NVARCHAR(200)  NULL,
    monthly_cost    DECIMAL(19,2)  NOT NULL CONSTRAINT df_t_arch_node_cost DEFAULT 0,
    base_monthly_cost DECIMAL(19,2) NOT NULL CONSTRAINT df_t_arch_node_basecost DEFAULT 0,
    icon_id         INT            NULL,
    note            NVARCHAR(400)  NULL,
    CONSTRAINT fk_t_arch_node_arch FOREIGN KEY (architecture_id)
        REFERENCES dbo.t_architecture (architecture_id) ON DELETE CASCADE,
    CONSTRAINT fk_t_arch_node_service FOREIGN KEY (service_id)
        REFERENCES dbo.m_service (service_id)
);
GO
CREATE INDEX ix_t_arch_node_arch ON dbo.t_architecture_node (architecture_id, layer_no, seq_no);
GO

/* ---------- t_architecture_edge ---------- */
CREATE TABLE dbo.t_architecture_edge
(
    edge_id         INT           NOT NULL IDENTITY(1,1) CONSTRAINT pk_t_architecture_edge PRIMARY KEY,
    architecture_id INT           NOT NULL,
    from_node_id    INT           NOT NULL,
    to_node_id      INT           NOT NULL,
    edge_label      NVARCHAR(120) NULL,
    edge_style      NVARCHAR(20)  NOT NULL CONSTRAINT df_t_arch_edge_style DEFAULT N'solid',
    CONSTRAINT fk_t_arch_edge_arch FOREIGN KEY (architecture_id)
        REFERENCES dbo.t_architecture (architecture_id) ON DELETE CASCADE,
    CONSTRAINT ck_t_arch_edge_style CHECK (edge_style IN (N'solid', N'dashed')),
    CONSTRAINT ck_t_arch_edge_self CHECK (from_node_id <> to_node_id)
);
GO
CREATE INDEX ix_t_arch_edge_arch ON dbo.t_architecture_edge (architecture_id);
GO

/* ---------- t_architecture_export ---------- */
CREATE TABLE dbo.t_architecture_export
(
    export_id       INT           NOT NULL IDENTITY(1,1) CONSTRAINT pk_t_architecture_export PRIMARY KEY,
    architecture_id INT           NOT NULL,
    export_format   NVARCHAR(10)  NOT NULL,
    file_path       NVARCHAR(500) NOT NULL,
    file_size       BIGINT        NOT NULL CONSTRAINT df_t_arch_export_size DEFAULT 0,
    exported_at     DATETIME2(0)  NOT NULL CONSTRAINT df_t_arch_export_at DEFAULT SYSDATETIME(),
    CONSTRAINT fk_t_arch_export_arch FOREIGN KEY (architecture_id)
        REFERENCES dbo.t_architecture (architecture_id) ON DELETE CASCADE,
    CONSTRAINT ck_t_arch_export_format CHECK (export_format IN (N'PNG', N'SVG', N'EMF'))
);
GO

/* ---------- views ---------- */
CREATE VIEW dbo.v_service_catalog
AS
SELECT  s.service_id,
        s.service_code,
        s.service_name,
        s.display_name_ja,
        s.summary,
        s.description,
        s.doc_url,
        s.icon_key,
        s.icon_id,
        s.default_sku,
        s.default_unit,
        s.default_monthly_units,
        s.service_family,
        s.is_seed,
        s.is_active,
        s.updated_at,
        c.category_id,
        c.category_code,
        c.category_name,
        c.layer_no,
        c.display_order AS category_order
FROM dbo.m_service AS s
INNER JOIN dbo.m_service_category AS c ON c.category_id = s.category_id;
GO

CREATE VIEW dbo.v_architecture_summary
AS
SELECT  a.architecture_id,
        a.architecture_name,
        a.description,
        a.currency_code,
        a.base_currency_code,
        a.layout_mode,
        a.monthly_total,
        a.base_monthly_total,
        a.created_at,
        a.updated_at,
        r.arm_region_name,
        r.region_label,
        (SELECT COUNT(*) FROM dbo.t_architecture_node n WHERE n.architecture_id = a.architecture_id) AS node_count,
        (SELECT COUNT(*) FROM dbo.t_architecture_edge e WHERE e.architecture_id = a.architecture_id) AS edge_count,
        (SELECT COUNT(*) FROM dbo.t_architecture_export x WHERE x.architecture_id = a.architecture_id) AS export_count
FROM dbo.t_architecture AS a
LEFT JOIN dbo.m_region AS r ON r.region_id = a.region_id;
GO

/* ============================================================
   機能 (7) ネットワーク疎通コスト・経路確認シミュレーション
   ============================================================ */

/* ---------- Direct Connect ロケーション ---------- */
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

CREATE INDEX ix_t_network_scenario_updated ON dbo.t_network_scenario (updated_at DESC);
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

PRINT N'schema created';
GO
