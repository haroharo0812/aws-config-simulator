/* ============================================================
   AwsConfigSimDb : デバイス × 接続方式の可否と、回線費用の想定値

   support_level  0 = 不可 / 1 = 条件付き / 2 = 可

   まず「デバイス分類 × 接続方式」で既定を入れ、
   そのあと個別の組み合わせを上書きする。
   is_assumed = 1 の行は公開情報で裏が取れていない判断で、画面に「想定」と出る。
   ============================================================ */
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

USE [$(DbName)];
GO

SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

IF OBJECT_ID(N'tempdb..#support') IS NOT NULL DROP TABLE #support;
CREATE TABLE #support
(
    device_code    NVARCHAR(40)  NULL,     -- NULL なら分類に対する既定
    device_category NVARCHAR(40) NULL,
    method_code    NVARCHAR(40)  NOT NULL,
    support_level  TINYINT       NOT NULL,
    condition_note NVARCHAR(1000) NULL,
    source_url     NVARCHAR(400) NULL,
    is_assumed     BIT           NOT NULL
);
GO

/* ---------- 分類ごとの既定 ---------- */
INSERT INTO #support (device_category, method_code, support_level, condition_note, source_url, is_assumed) VALUES
/* 社内端末 */
(N'社内端末', N'dx-dedicated',    2, N'拠点 LAN から自社回線で DX ロケーションまで届くため、そのまま利用できる。', NULL, 0),
(N'社内端末', N'dx-hosted',       2, N'パートナーのホスト型接続を拠点まで引き込んで利用する。', NULL, 0),
(N'社内端末', N's2s-vpn',         2, N'拠点のルーターと AWS の間で IPsec を張る。Direct Connect のバックアップとしても使う。', NULL, 0),
(N'社内端末', N's2s-vpn-lbt',     2, N'Transit Gateway または Cloud WAN に接続する構成でのみ選べる。', N'https://docs.aws.amazon.com/vpn/latest/s2svpn/VPNTunnels.html', 0),
(N'社内端末', N's2s-vpn-over-dx', 2, N'Direct Connect のパブリック VIF 上に IPsec を重ねる。暗号化が要件のときに使う。', NULL, 0),
(N'社内端末', N'client-vpn',      1, N'社内網にいる端末には通常不要。社外へ持ち出したときの経路として併用する。', NULL, 1),
(N'社内端末', N'verified-access', 2, N'社内からでもブラウザーだけで業務アプリに到達できる。', NULL, 0),
(N'社内端末', N'internet-public', 2, N'プロキシや出口ファイアウォールの許可設定が必要。', NULL, 0),
(N'社内端末', N'cloudfront',      2, N'静的配信や API のアクセラレーションに使える。', NULL, 0),
(N'社内端末', N'workspaces-pcoip',2, N'RTT 100 ms 未満が推奨。375 ms を超えると接続が切断される。', N'https://docs.aws.amazon.com/workspaces/latest/adminguide/workspaces-network-requirements.html', 0),
(N'社内端末', N'workspaces-dcv',  2, N'RTT 250 ms 未満が推奨。Windows / macOS クライアントと Web アクセスが対応する。', N'https://docs.aws.amazon.com/workspaces/latest/adminguide/workspaces-network-requirements.html', 0),
(N'社内端末', N'iot-mqtt-tls',    1, N'業務 PC から IoT Core に直接つなぐ用途は限定的。検証やツールからの利用が中心。', NULL, 1),
(N'社内端末', N'iot-mqtt-alpn',   1, N'同上。出口で 8883 が閉じている場合の代替。', NULL, 1),
(N'社内端末', N'iot-mqtt-wss',    1, N'同上。ブラウザーベースの監視画面から使うことはある。', NULL, 1),
(N'社内端末', N'iot-https',       1, N'同上。送信だけの簡易連携に使う。', NULL, 1),
(N'社内端末', N'iot-privatelink', 2, N'Direct Connect や Site-to-Site VPN を通して閉域で IoT Core に届けられる。', N'https://docs.aws.amazon.com/iot/latest/developerguide/IoTCore-VPC.html', 0),
(N'社内端末', N'iot-lorawan',     0, N'LoRaWAN は無線センサー向けで、PC からは使わない。', NULL, 0),
(N'社内端末', N'iot-greengrass',  1, N'PC そのものではなく、現場のゲートウェイに載せる前提の仕組み。', NULL, 1),

/* 社外端末 */
(N'社外端末', N'dx-dedicated',    0, N'Direct Connect は拠点と AWS をつなぐ仕組みで、社外の端末からは直接利用できない。社内網に入ってから経由する形になる。', NULL, 0),
(N'社外端末', N'dx-hosted',       0, N'同上。', NULL, 0),
(N'社外端末', N's2s-vpn',         0, N'拠点間を結ぶ VPN であり、個々の端末からは張れない。', NULL, 0),
(N'社外端末', N's2s-vpn-lbt',     0, N'同上。', NULL, 0),
(N'社外端末', N's2s-vpn-over-dx', 0, N'同上。', NULL, 0),
(N'社外端末', N'client-vpn',      2, N'AWS 提供のデスクトップクライアント (Windows / macOS / Linux) で接続できる。デバイスポスチャにも対応する。', N'https://docs.aws.amazon.com/vpn/latest/clientvpn-user/client-vpn-user-what-is.html', 0),
(N'社外端末', N'verified-access', 2, N'VPN クライアントを入れずにブラウザーだけで業務アプリに到達できる。', NULL, 0),
(N'社外端末', N'internet-public', 2, N'認証と WAF を前提に公開エンドポイントへ接続する。', NULL, 0),
(N'社外端末', N'cloudfront',      2, N'エッジで TLS を終端するため、遠い拠点ほど効果が出る。', NULL, 0),
(N'社外端末', N'workspaces-pcoip',2, N'RTT 100 ms 未満が推奨。375 ms を超えると切断される。', N'https://docs.aws.amazon.com/workspaces/latest/adminguide/workspaces-network-requirements.html', 0),
(N'社外端末', N'workspaces-dcv',  2, N'RTT 250 ms 未満が推奨。社外からの利用はこちらが有利。', N'https://docs.aws.amazon.com/workspaces/latest/adminguide/workspaces-network-requirements.html', 0),
(N'社外端末', N'iot-mqtt-tls',    1, N'業務ノート PC から IoT Core に直接つなぐ用途は限定的。', NULL, 1),
(N'社外端末', N'iot-mqtt-alpn',   1, N'同上。', NULL, 1),
(N'社外端末', N'iot-mqtt-wss',    1, N'同上。', NULL, 1),
(N'社外端末', N'iot-https',       1, N'同上。', NULL, 1),
(N'社外端末', N'iot-privatelink', 0, N'VPC エンドポイントは閉域からの到達が前提で、インターネット上の端末からは名前解決も到達もできない。', N'https://docs.aws.amazon.com/iot/latest/developerguide/IoTCore-VPC.html', 0),
(N'社外端末', N'iot-lorawan',     0, N'LoRaWAN は無線センサー向け。', NULL, 0),
(N'社外端末', N'iot-greengrass',  0, N'現場のゲートウェイに載せる仕組みで、持ち出し端末の接続方式ではない。', NULL, 0),

/* タブレット */
(N'タブレット', N'dx-dedicated',    0, N'社外のインターネット回線から使う前提のため、Direct Connect は経路に入らない。', NULL, 0),
(N'タブレット', N'dx-hosted',       0, N'同上。', NULL, 0),
(N'タブレット', N's2s-vpn',         0, N'拠点間 VPN のため端末からは張れない。', NULL, 0),
(N'タブレット', N's2s-vpn-lbt',     0, N'同上。', NULL, 0),
(N'タブレット', N's2s-vpn-over-dx', 0, N'同上。', NULL, 0),
(N'タブレット', N'client-vpn',      1, N'AWS 提供クライアントは Windows / macOS / Linux 専用。モバイル OS では App Store / Google Play の OpenVPN 互換クライアントに構成ファイルを配布する。デバイスポスチャを有効にしたエンドポイントは AWS 提供クライアント 6.2.0 以降が必須のため接続できない。', N'https://docs.aws.amazon.com/vpn/latest/clientvpn-user/client-vpn-user-what-is.html', 0),
(N'タブレット', N'verified-access', 2, N'クライアントの配布が不要でブラウザーだけで到達できるため、タブレットからの業務利用に最も向く。', N'https://docs.aws.amazon.com/verified-access/latest/ug/what-is-verified-access.html', 0),
(N'タブレット', N'internet-public', 2, N'モバイルアプリやブラウザーから公開エンドポイントへ接続する。', NULL, 0),
(N'タブレット', N'cloudfront',      2, N'モバイル回線では TLS の往復が効くため、エッジ終端の効果が大きい。', NULL, 0),
(N'タブレット', N'workspaces-pcoip',2, N'iPad / Android の公式クライアントは PCoIP に対応する。RTT 100 ms 未満が推奨で、375 ms を超えると切断される。', N'https://docs.aws.amazon.com/workspaces/latest/userguide/amazon-workspaces-ipad-client.html', 0),
(N'タブレット', N'workspaces-dcv',  0, N'iPad / Android のネイティブクライアントは DCV に対応していない。DCV の WorkSpaces を使う場合はブラウザー (Web アクセス) に切り替える。', N'https://docs.aws.amazon.com/workspaces/latest/userguide/amazon-workspaces-ipad-client.html', 0),
(N'タブレット', N'iot-mqtt-tls',    0, N'タブレットを IoT デバイスとして登録する構成は想定しない。', NULL, 1),
(N'タブレット', N'iot-mqtt-alpn',   0, N'同上。', NULL, 1),
(N'タブレット', N'iot-mqtt-wss',    1, N'ブラウザーから IoT Core の WebSocket に Cognito 認証でつなぐ監視画面は作れる。', N'https://docs.aws.amazon.com/iot/latest/developerguide/protocols.html', 0),
(N'タブレット', N'iot-https',       1, N'アプリから HTTPS で値を送るだけなら可能。', NULL, 1),
(N'タブレット', N'iot-privatelink', 0, N'閉域からの到達が前提のため、社外のタブレットからは利用できない。', NULL, 0),
(N'タブレット', N'iot-lorawan',     0, N'LoRaWAN は無線センサー向け。', NULL, 0),
(N'タブレット', N'iot-greengrass',  0, N'現場ゲートウェイ向けの仕組み。', NULL, 0),

/* IoT */
(N'IoT', N'dx-dedicated',    1, N'機器が社内網にいる場合、ゲートウェイや VPC エンドポイントを経由して Direct Connect に載せられる。機器が直接ポートを持つわけではない。', NULL, 0),
(N'IoT', N'dx-hosted',       1, N'同上。', NULL, 0),
(N'IoT', N's2s-vpn',         1, N'拠点ルーター経由で VPC に届ける構成なら利用できる。', NULL, 0),
(N'IoT', N's2s-vpn-lbt',     1, N'同上。大量のデータを常時送る場合に検討する。', NULL, 0),
(N'IoT', N's2s-vpn-over-dx', 1, N'同上。', NULL, 0),
(N'IoT', N'client-vpn',      0, N'利用者がログインして使うリモートアクセス VPN のため、無人の機器には向かない。', NULL, 0),
(N'IoT', N'verified-access', 0, N'ブラウザーでの業務アプリ利用を前提とした仕組みで、機器の通信には使わない。', NULL, 0),
(N'IoT', N'internet-public', 2, N'インターネット経由で IoT Core のパブリックエンドポイントへ接続する。', NULL, 0),
(N'IoT', N'cloudfront',      0, N'配信向けのサービスで、機器からの送信経路にはならない。', NULL, 0),
(N'IoT', N'workspaces-pcoip',0, N'仮想デスクトップは機器の通信方式ではない。', NULL, 0),
(N'IoT', N'workspaces-dcv',  0, N'同上。', NULL, 0),
(N'IoT', N'iot-mqtt-tls',    2, N'X.509 クライアント証明書で相互認証する標準的な接続方式。Publish と Subscribe の両方ができる。', N'https://docs.aws.amazon.com/iot/latest/developerguide/protocols.html', 0),
(N'IoT', N'iot-mqtt-alpn',   2, N'出口で 8883 が閉じている場合に 443 番で MQTT を通す。クライアントが ALPN に対応している必要がある。', N'https://docs.aws.amazon.com/iot/latest/developerguide/protocols.html', 0),
(N'IoT', N'iot-mqtt-wss',    2, N'SigV4 で認証する。証明書を配れない機器や、プロキシ配下から接続する場合に使う。', N'https://docs.aws.amazon.com/iot/latest/developerguide/protocols.html', 0),
(N'IoT', N'iot-https',       2, N'送信だけで済む機器向け。Subscribe と切断検知はできない。', N'https://docs.aws.amazon.com/iot/latest/developerguide/protocols.html', 0),
(N'IoT', N'iot-privatelink', 1, N'機器が閉域 (社内網) にいる場合のみ。プライベートホストゾーンの用意が要る。', N'https://docs.aws.amazon.com/iot/latest/developerguide/IoTCore-VPC.html', 0),
(N'IoT', N'iot-lorawan',     1, N'LoRaWAN 対応のセンサーとゲートウェイが必要。', N'https://docs.aws.amazon.com/general/latest/gr/iot-lorawan.html', 0),
(N'IoT', N'iot-greengrass',  2, N'現場のゲートウェイで集約・前処理してから送る。回線断にも耐えられる。', NULL, 0);
GO

/* ---------- 個別の上書き ---------- */
INSERT INTO #support (device_code, method_code, support_level, condition_note, source_url, is_assumed) VALUES
(N'ipad-byod', N'client-vpn', 0,
 N'BYOD 端末には証明書や構成ファイルを配って回収する統制が効かないため、Client VPN は実質選べない。ブラウザーだけで完結する Verified Access か WorkSpaces を使う。', NULL, 1),
(N'ipad-byod', N'workspaces-pcoip', 2,
 N'端末側にデータを残さないため BYOD に向く。公式 iPad クライアント (iPadOS 8.0〜17.0) は PCoIP に対応する。RTT 100 ms 未満が推奨で 375 ms 超で切断。', N'https://docs.aws.amazon.com/workspaces/latest/userguide/amazon-workspaces-ipad-client.html', 0),
(N'ipad-corp', N'client-vpn', 1,
 N'MDM で OpenVPN 互換クライアントと構成プロファイルを配布すれば接続できる。ただしデバイスポスチャ (CrowdStrike / Jamf / JumpCloud) は AWS 提供クライアント 6.2.0 以降が前提のため、ポスチャを有効にしたエンドポイントには接続できない。', N'https://docs.aws.amazon.com/vpn/latest/clientvpn-user/client-vpn-user-what-is.html', 0),
(N'factory-ot', N'iot-mqtt-tls', 1,
 N'出口のファイアウォールで 8883 番が開いている場合のみ。閉じている場合は 443 番 + ALPN を使う。', N'https://docs.aws.amazon.com/iot/latest/developerguide/protocols.html', 0),
(N'factory-ot', N'iot-mqtt-alpn', 2,
 N'443 番しか開いていない OT 網からでも MQTT を通せる。工場からの接続で最も使いやすい。', N'https://docs.aws.amazon.com/iot/latest/developerguide/protocols.html', 0),
(N'iot-lora', N'iot-lorawan', 2,
 N'LoRaWAN センサーの本来の接続方式。ゲートウェイが LNS (WSS) と CUPS (HTTPS) で AWS につながる。東京リージョンに対応。', N'https://docs.aws.amazon.com/general/latest/gr/iot-lorawan.html', 0),
(N'iot-lora', N'iot-mqtt-tls', 0,
 N'LoRaWAN センサーは IP を持たないため、MQTT で直接 IoT Core につなぐことはできない。', NULL, 0),
(N'iot-lora', N'iot-mqtt-alpn', 0, N'同上。', NULL, 0),
(N'iot-lora', N'iot-mqtt-wss', 0, N'同上。', NULL, 0),
(N'iot-lora', N'iot-https', 0, N'同上。', NULL, 0),
(N'iot-lora', N'internet-public', 1,
 N'センサー自身ではなく、LoRaWAN ゲートウェイがインターネットに出る。', NULL, 0),
(N'iot-lte', N'iot-lorawan', 0,
 N'LTE-M / NB-IoT のセンサーは LoRaWAN ネットワークサーバーの対象外。', NULL, 0),
(N'iot-lte', N'iot-https', 1,
 N'上り帯域が細いため、HTTPS のヘッダー分の上乗せが相対的に大きい。MQTT のほうが向く。', N'https://docs.aws.amazon.com/iot/latest/developerguide/protocols.html', 0),
(N'iot-lte', N'iot-privatelink', 0,
 N'キャリア網から直接 VPC エンドポイントには到達できない。閉域 SIM とキャリアの閉域接続サービスを別途用意する場合のみ検討する。', NULL, 1),
(N'iot-wifi', N'iot-lorawan', 0, N'Wi-Fi センサーは LoRaWAN の対象外。', NULL, 0),
(N'iot-gateway', N'iot-greengrass', 2,
 N'Greengrass を載せる前提のゲートウェイ。配下の機器をローカル MQTT で束ねる。', NULL, 0),
(N'iot-gateway', N'iot-privatelink', 2,
 N'ゲートウェイが社内網にいるため、Direct Connect や Site-to-Site VPN 経由で閉域のまま IoT Core に届けられる。', N'https://docs.aws.amazon.com/iot/latest/developerguide/IoTCore-VPC.html', 0),
(N'iot-gateway', N'dx-dedicated', 2,
 N'ゲートウェイは拠点 LAN にいるため、そのまま Direct Connect に載せられる。', NULL, 0),
(N'iot-gateway', N'dx-hosted', 2, N'同上。', NULL, 0),
(N'hq-pc', N'client-vpn', 1,
 N'社内にいる間は不要。持ち出したときの経路として用意しておく。', NULL, 1),
(N'home-pc', N'workspaces-dcv', 2,
 N'在宅からの利用は DCV のほうが RTT の許容が広い (250 ms 未満推奨)。', N'https://docs.aws.amazon.com/workspaces/latest/adminguide/workspaces-network-requirements.html', 0);
GO

/* ---------- 反映 ---------- */
MERGE dbo.m_device_method_support AS t
USING (
    /* 個別指定を優先し、無ければ分類の既定を使う */
    SELECT d.device_id,
           m.method_id,
           COALESCE(ov.support_level, df.support_level) AS support_level,
           COALESCE(ov.condition_note, df.condition_note) AS condition_note,
           COALESCE(ov.source_url, df.source_url) AS source_url,
           COALESCE(ov.is_assumed, df.is_assumed, 0) AS is_assumed
    FROM dbo.m_device_profile AS d
    CROSS JOIN dbo.m_connection_method AS m
    LEFT JOIN #support AS df ON df.device_category = d.category AND df.method_code = m.method_code
    LEFT JOIN #support AS ov ON ov.device_code = d.device_code AND ov.method_code = m.method_code
    WHERE COALESCE(ov.support_level, df.support_level) IS NOT NULL
) AS src
ON t.device_id = src.device_id AND t.method_id = src.method_id
WHEN MATCHED THEN UPDATE SET
    t.support_level = src.support_level, t.condition_note = src.condition_note,
    t.source_url = src.source_url, t.is_assumed = src.is_assumed
WHEN NOT MATCHED THEN INSERT (device_id, method_id, support_level, condition_note, source_url, is_assumed)
    VALUES (src.device_id, src.method_id, src.support_level, src.condition_note, src.source_url, src.is_assumed);
GO

DROP TABLE #support;
GO

/* ---------- m_circuit_cost_assumption ----------
   AWS の価格 API には載らない「自社から DX ロケーションまでの回線」の費用。
   各社とも個別見積なので公開定価は無い。ここに入れているのは
   概算の当たりを付けるための想定値で、実際の見積とは異なる。
*/
MERGE dbo.m_circuit_cost_assumption AS t
USING (VALUES
    (N'dx-access-tokyo',   N'DX ロケーションまでのアクセス回線 (東京都内)',        100,   120000,  200000, N'東京都内の自社拠点から DX ロケーションまでの広域イーサネット。帯域別の一般的な水準からの想定値。'),
    (N'dx-access-tokyo',   N'DX ロケーションまでのアクセス回線 (東京都内)',       1000,   280000,  300000, N'同上。'),
    (N'dx-access-tokyo',   N'DX ロケーションまでのアクセス回線 (東京都内)',      10000,   900000,  600000, N'同上。'),
    (N'dx-access-regional',N'DX ロケーションまでのアクセス回線 (地方拠点)',        100,   200000,  250000, N'地方拠点から東京の DX ロケーションまで。距離に応じて上がるため幅が大きい。'),
    (N'dx-access-regional',N'DX ロケーションまでのアクセス回線 (地方拠点)',       1000,   450000,  350000, N'同上。'),
    (N'partner-hosted',    N'パートナーのホスト型接続サービス料',                   50,    30000,   50000, N'デリバリーパートナーが請求する接続サービス料。AWS のポート料金とは別。'),
    (N'partner-hosted',    N'パートナーのホスト型接続サービス料',                  100,    45000,   50000, N'同上。'),
    (N'partner-hosted',    N'パートナーのホスト型接続サービス料',                  500,    90000,   50000, N'同上。'),
    (N'partner-hosted',    N'パートナーのホスト型接続サービス料',                 1000,   150000,   80000, N'同上。'),
    (N'partner-hosted',    N'パートナーのホスト型接続サービス料',                10000,   600000,  150000, N'同上。'),
    (N'colocation-rack',   N'DX ロケーションのラック利用料 (専用接続時)',            0,   150000,  200000, N'自社ルーターを DX ロケーションに置く場合のラックとクロスコネクトの費用。'),
    (N'internet-ftth',     N'拠点のインターネット回線 (ビジネス FTTH)',           1000,    40000,   30000, N'VPN や公開エンドポイント利用時の拠点回線。'),
    (N'internet-office',   N'拠点のインターネット回線 (帯域確保型)',              100,   150000,  100000, N'品質を確保したいときの専用型インターネット接続。'),
    (N'mobile-line',       N'モバイル回線 (1 回線あたり)',                          0,     4000,       0, N'タブレットやモバイル PC の通信費。1 回線あたりの月額。'),
    (N'lpwa-line',         N'LPWA 回線 (LTE-M / NB-IoT・1 回線あたり)',             0,      200,       0, N'IoT 向けの小容量 SIM。1 回線あたりの月額。'),
    (N'lorawan-gateway',   N'LoRaWAN ゲートウェイ (1 台あたり)',                    0,     3000,   80000, N'屋外設置型ゲートウェイの保守とバックホール回線。初期費は機器代。')
) AS s (assumption_code, item_name, bandwidth_mbps, monthly_jpy, initial_jpy, basis)
ON t.assumption_code = s.assumption_code AND t.bandwidth_mbps = s.bandwidth_mbps
WHEN MATCHED THEN UPDATE SET
    t.item_name = s.item_name, t.monthly_jpy = s.monthly_jpy,
    t.initial_jpy = s.initial_jpy, t.basis = s.basis
WHEN NOT MATCHED THEN INSERT (assumption_code, item_name, bandwidth_mbps, monthly_jpy, initial_jpy, basis)
    VALUES (s.assumption_code, s.item_name, s.bandwidth_mbps, s.monthly_jpy, s.initial_jpy, s.basis);
GO

DECLARE @loc INT = (SELECT COUNT(*) FROM dbo.m_dx_location);
DECLARE @par INT = (SELECT COUNT(*) FROM dbo.m_dx_partner);
DECLARE @pl  INT = (SELECT COUNT(*) FROM dbo.m_dx_partner_location);
DECLARE @met INT = (SELECT COUNT(*) FROM dbo.m_connection_method);
DECLARE @dev INT = (SELECT COUNT(*) FROM dbo.m_device_profile);
DECLARE @sup INT = (SELECT COUNT(*) FROM dbo.m_device_method_support);
PRINT N'network seed completed : location=' + CAST(@loc AS NVARCHAR(10))
    + N' partner=' + CAST(@par AS NVARCHAR(10))
    + N' partner_location=' + CAST(@pl AS NVARCHAR(10))
    + N' method=' + CAST(@met AS NVARCHAR(10))
    + N' device=' + CAST(@dev AS NVARCHAR(10))
    + N' support=' + CAST(@sup AS NVARCHAR(10));
GO
