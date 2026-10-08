/* ============================================================
   AwsConfigSimDb : 機能 (7) ネットワーク経路シミュレーションのマスター

   出典 (2026-10-08 時点で確認):
   - AWS Direct Connect ロケーション
     https://aws.amazon.com/jp/directconnect/locations/
   - AWS Direct Connect パートナー (容量記号 H/G/F の定義と日本のロケーション別対応表)
     https://aws.amazon.com/jp/directconnect/partners/
   - AWS Direct Connect 料金
     https://aws.amazon.com/directconnect/pricing/
   - AWS Client VPN (OpenVPN ベース・ポート 443/1194・デバイスポスチャ)
     https://docs.aws.amazon.com/vpn/latest/clientvpn-admin/what-is.html
     https://docs.aws.amazon.com/vpn/latest/clientvpn-user/client-vpn-user-what-is.html
   - AWS Site-to-Site VPN トンネル帯域
     https://docs.aws.amazon.com/vpn/latest/s2svpn/VPNTunnels.html
   - AWS Verified Access
     https://docs.aws.amazon.com/verified-access/latest/ug/what-is-verified-access.html
   - Amazon WorkSpaces クライアントのネットワーク要件 (RTT のしきい値)
     https://docs.aws.amazon.com/workspaces/latest/adminguide/workspaces-network-requirements.html
   - Amazon WorkSpaces iPad クライアント (PCoIP のみ・DCV 非対応)
     https://docs.aws.amazon.com/workspaces/latest/userguide/amazon-workspaces-ipad-client.html
   - AWS IoT Core デバイス通信プロトコル (ポートと ALPN と認証)
     https://docs.aws.amazon.com/iot/latest/developerguide/protocols.html
   - AWS IoT Core の VPC エンドポイント
     https://docs.aws.amazon.com/iot/latest/developerguide/IoTCore-VPC.html
   - AWS IoT Core for LoRaWAN のエンドポイント (対応リージョンと WSS/HTTPS)
     https://docs.aws.amazon.com/general/latest/gr/iot-lorawan.html

   遅延 (assumed_rtt_ms) と回線費用 (m_circuit_cost_assumption) は
   AWS が公開していないため想定値。画面でも「想定」と明示する。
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

/* ---------- m_dx_location ----------
   location_code は AWS Price List の SKU 接頭辞 (APN1-<code>-PortUsage:1G) に合わせる。
   これで料金をロケーション単位で実データから引ける。
*/
MERGE dbo.m_dx_location AS t
USING (VALUES
    (N'EqTY2', N'Equinix TY2, Tokyo',        N'Equinix TY2 (東京)',              N'東京',   N'ap-northeast-1', N'APN1-EqTY2', N'1G,10G,100G',  2.0, 10),
    (N'ATTC1', N'AT TOKYO CC1, Tokyo',       N'アット東京 CC1 中央データセンター', N'東京',   N'ap-northeast-1', N'APN1-ATTC1', N'1G,10G,100G',  2.0, 20),
    (N'NEIN2', N'NEC Inzai, Inzai',          N'NEC 印西 (千葉)',                 N'印西',   N'ap-northeast-1', N'APN1-NEIN2', N'1G,10G,100G',  3.0, 30),
    (N'EqOS1', N'Equinix OS1, Osaka',        N'Equinix OS1 (大阪)',              N'大阪',   N'ap-northeast-1', N'APN1-EqOS1', N'1G,10G,100G', 12.0, 40),
    (N'KDOS2', N'Telehouse Osaka 2, Osaka',  N'Telehouse Osaka 2 (大阪)',        N'大阪',   N'ap-northeast-1', N'APN1-KDOS2', N'1G,10G,100G', 12.0, 50)
) AS s (location_code, location_name, location_name_ja, city, region_code, price_sku_prefix, dedicated_speeds, assumed_rtt_ms, display_order)
ON t.location_code = s.location_code
WHEN MATCHED THEN UPDATE SET
    t.location_name = s.location_name, t.location_name_ja = s.location_name_ja, t.city = s.city,
    t.region_code = s.region_code, t.price_sku_prefix = s.price_sku_prefix,
    t.dedicated_speeds = s.dedicated_speeds, t.assumed_rtt_ms = s.assumed_rtt_ms,
    t.display_order = s.display_order, t.is_active = 1
WHEN NOT MATCHED THEN INSERT
    (location_code, location_name, location_name_ja, city, region_code, price_sku_prefix,
     dedicated_speeds, assumed_rtt_ms, display_order)
    VALUES (s.location_code, s.location_name, s.location_name_ja, s.city, s.region_code,
            s.price_sku_prefix, s.dedicated_speeds, s.assumed_rtt_ms, s.display_order);
GO

/* ---------- m_dx_partner ---------- */
MERGE dbo.m_dx_partner AS t
USING (VALUES
    (N'equinix',   N'Equinix, Inc.',                  N'Equinix (エクイニクス)',          N'データセンター事業者',
     N'世界最大級のコロケーション事業者。TY2 と OS1 が AWS のロケーションそのもので、同一建屋内のクロスコネクトで接続できる。Equinix Fabric を使うと自社ラックを置かずにソフトウェア定義の相互接続を張れる。',
     N'https://www.equinix.com/jp/partners/aws', 10),
    (N'colt',      N'Colt Technology Services',       N'Colt Technology Services',        N'通信事業者',
     N'欧州系の国際通信事業者。東京の Equinix TY2 とアット東京、大阪の Equinix OS1 の 3 か所でホスト型接続 (最大 10 Gbps) を提供する。国内外の拠点を 1 社でまとめたいときの選択肢。',
     N'https://www.colt.net/ja/', 20),
    (N'ntt-docomo-business', N'NTT DOCOMO BUSINESS',  N'NTT ドコモビジネス (旧 NTT Com)', N'通信事業者',
     N'国内最大手の法人向け通信事業者。東京 2 か所と大阪でホスト型接続 (最大 10 Gbps) に対応する。Arcstar Universal One との組み合わせで拠点網ごと設計できる。',
     N'https://www.ntt.com/', 30),
    (N'kddi',      N'KDDI Corporation',               N'KDDI',                            N'通信事業者',
     N'Equinix TY2 と Telehouse Osaka 2 でホスト型接続 (最大 10 Gbps)、Equinix OS1 では専用接続に対応する。Telehouse は KDDI グループのデータセンター。',
     N'https://www.kddi.com/business/', 40),
    (N'softbank',  N'SoftBank Corp.',                 N'ソフトバンク',                    N'通信事業者',
     N'東京 2 か所と大阪 (Equinix OS1) でホスト型接続 (最大 10 Gbps) に対応する。SmartVPN など自社の閉域網サービスと組み合わせやすい。',
     N'https://www.softbank.jp/biz/', 50),
    (N'iij',       N'Internet Initiative Japan Inc.', N'IIJ (インターネットイニシアティブ)', N'通信事業者',
     N'アット東京と Equinix OS1 でホスト型接続 (最大 10 Gbps) に対応する。IIJ プライベートバックボーンサービスと合わせて使うことが多い。',
     N'https://www.iij.ad.jp/biz/', 60),
    (N'megaport',  N'Megaport',                       N'Megaport',                        N'NaaS',
     N'ポータルから分単位で帯域を作れる NaaS 事業者。Equinix TY2 とアット東京では最大 25 Gbps、Equinix OS1 では最大 10 Gbps のホスト型接続に対応する。',
     N'https://www.megaport.com/ja/', 70),
    (N'arteria',   N'ARTERIA Networks Corporation',   N'アルテリア・ネットワークス',        N'通信事業者',
     N'東京 (Equinix TY2 / アット東京) と大阪 (Equinix OS1) で専用接続に対応する。',
     N'https://www.arteria-net.com/business/', 80),
    (N'bbix',      N'BBIX, Inc.',                     N'BBIX',                            N'IX 事業者',
     N'日本の 4 ロケーション (Equinix TY2 / OS1 / NEC 印西 / アット東京) すべてでホスト型接続 (最大 10 Gbps) に対応する。',
     N'https://www.bbix.net/', 90),
    (N'at-tokyo',  N'AT TOKYO Corporation',           N'アット東京',                      N'データセンター事業者',
     N'自社のアット東京中央データセンターで最大 25 Gbps のホスト型接続、Equinix OS1 で最大 10 Gbps に対応する。',
     N'https://www.attokyo.co.jp/', 100),
    (N'tokai',     N'TOKAI Communications',           N'TOKAI コミュニケーションズ',       N'通信事業者',
     N'日本の 5 ロケーションすべてに対応する数少ないパートナー。東京・大阪・印西のいずれからでも接続できる。',
     N'https://www.tokai-com.co.jp/', 110),
    (N'nri',       N'Nomura Research Institute',      N'野村総合研究所 (NRI)',             N'SIer',
     N'東京 2 か所と大阪でホスト型接続に対応する。容量は 50 Mbps〜500 Mbps。',
     N'https://www.nri.com/jp/', 120),
    (N'scsk',      N'SCSK Corporation',               N'SCSK',                            N'SIer',
     N'NEC 印西でホスト型接続 (最大 10 Gbps) に対応する。netXDC と合わせて使う構成。',
     N'https://www.scsk.jp/', 130),
    (N'ntt-east',  N'NTT EAST',                       N'NTT 東日本',                      N'通信事業者',
     N'Equinix TY2 で専用接続に対応する。',
     N'https://business.ntt-east.co.jp/', 140)
) AS s (partner_code, partner_name, partner_name_ja, partner_kind, summary, doc_url, display_order)
ON t.partner_code = s.partner_code
WHEN MATCHED THEN UPDATE SET
    t.partner_name = s.partner_name, t.partner_name_ja = s.partner_name_ja,
    t.partner_kind = s.partner_kind, t.summary = s.summary, t.doc_url = s.doc_url,
    t.display_order = s.display_order, t.is_active = 1
WHEN NOT MATCHED THEN INSERT
    (partner_code, partner_name, partner_name_ja, partner_kind, summary, doc_url, display_order)
    VALUES (s.partner_code, s.partner_name, s.partner_name_ja, s.partner_kind, s.summary, s.doc_url, s.display_order);
GO

/* ---------- m_dx_partner_location ----------
   AWS 公式パートナー表 (アジアパシフィック 東京/大阪) の記号をそのまま写した。
     ''  = 専用接続のみ / H = 〜500 Mbps / G = 〜10 Gbps / F = 〜25 Gbps
*/
IF OBJECT_ID(N'tempdb..#seed_dxpl') IS NOT NULL DROP TABLE #seed_dxpl;
CREATE TABLE #seed_dxpl
(
    partner_code  NVARCHAR(40) NOT NULL,
    location_code NVARCHAR(20) NOT NULL,
    symbol        NVARCHAR(2)  NOT NULL
);
GO

INSERT INTO #seed_dxpl (partner_code, location_code, symbol) VALUES
    (N'equinix',  N'EqTY2', N'F'), (N'equinix',  N'EqOS1', N'F'),
    (N'colt',     N'EqTY2', N'G'), (N'colt',     N'EqOS1', N'G'), (N'colt',     N'ATTC1', N'G'),
    (N'ntt-docomo-business', N'EqTY2', N'G'), (N'ntt-docomo-business', N'EqOS1', N'G'),
    (N'ntt-docomo-business', N'ATTC1', N'G'),
    (N'kddi',     N'EqTY2', N'G'), (N'kddi',     N'EqOS1', N''),  (N'kddi',     N'KDOS2', N'G'),
    (N'softbank', N'EqTY2', N'G'), (N'softbank', N'EqOS1', N'G'), (N'softbank', N'ATTC1', N'G'),
    (N'iij',      N'EqOS1', N'G'), (N'iij',      N'ATTC1', N'G'),
    (N'megaport', N'EqTY2', N'F'), (N'megaport', N'EqOS1', N'G'), (N'megaport', N'ATTC1', N'F'),
    (N'arteria',  N'EqTY2', N''),  (N'arteria',  N'EqOS1', N''),  (N'arteria',  N'ATTC1', N''),
    (N'bbix',     N'EqTY2', N'G'), (N'bbix',     N'EqOS1', N'G'), (N'bbix',     N'NEIN2', N'G'),
    (N'bbix',     N'ATTC1', N'G'),
    (N'at-tokyo', N'EqOS1', N'G'), (N'at-tokyo', N'ATTC1', N'F'),
    (N'tokai',    N'EqTY2', N'G'), (N'tokai',    N'EqOS1', N'G'), (N'tokai',    N'KDOS2', N'G'),
    (N'tokai',    N'NEIN2', N''),  (N'tokai',    N'ATTC1', N'G'),
    (N'nri',      N'EqTY2', N'H'), (N'nri',      N'EqOS1', N'H'), (N'nri',      N'ATTC1', N'H'),
    (N'scsk',     N'NEIN2', N'G'),
    (N'ntt-east', N'EqTY2', N'');
GO

MERGE dbo.m_dx_partner_location AS t
USING (
    SELECT p.dx_partner_id,
           l.dx_location_id,
           CAST(1 AS BIT) AS supports_dedicated,
           s.symbol,
           CASE s.symbol WHEN N'H' THEN 500 WHEN N'G' THEN 10000 WHEN N'F' THEN 25000 ELSE 0 END AS hosted_max_mbps,
           CASE s.symbol
                WHEN N'H' THEN N'ホスト型接続 50 Mbps〜500 Mbps に対応'
                WHEN N'G' THEN N'ホスト型接続 50 Mbps〜10 Gbps に対応'
                WHEN N'F' THEN N'ホスト型接続 50 Mbps〜25 Gbps に対応'
                ELSE N'専用接続のみ (ホスト型接続の提供なし)'
           END AS remarks
    FROM #seed_dxpl AS s
    INNER JOIN dbo.m_dx_partner  AS p ON p.partner_code  = s.partner_code
    INNER JOIN dbo.m_dx_location AS l ON l.location_code = s.location_code
) AS src
ON t.dx_partner_id = src.dx_partner_id AND t.dx_location_id = src.dx_location_id
WHEN MATCHED THEN UPDATE SET
    t.supports_dedicated = src.supports_dedicated, t.capacity_symbol = src.symbol,
    t.hosted_max_mbps = src.hosted_max_mbps, t.remarks = src.remarks
WHEN NOT MATCHED THEN INSERT
    (dx_partner_id, dx_location_id, supports_dedicated, capacity_symbol, hosted_max_mbps, remarks)
    VALUES (src.dx_partner_id, src.dx_location_id, src.supports_dedicated, src.symbol,
            src.hosted_max_mbps, src.remarks);
GO

DROP TABLE #seed_dxpl;
GO

/* ---------- m_connection_method ---------- */
MERGE dbo.m_connection_method AS t
USING (VALUES
    (N'dx-dedicated', N'Direct Connect dedicated connection', N'Direct Connect 専用接続', N'専用線',
     N'自社専用の物理イーサネットポートで AWS と接続する。1 ポートで 50 本のプライベート/パブリック VIF と 4 本のトランジット VIF を使える。LAG で束ねて帯域を増やせる。',
     N'802.1Q VLAN / BGP (物理ポート)', N'なし (MACsec を別途有効化可能)', N'BGP (MD5 認証)',
     1000, 100000, 2.0, 1, 1,
     N'https://aws.amazon.com/jp/directconnect/',
     N'ポート速度は 1 Gbps / 10 Gbps / 100 Gbps。インターネットを経由しないため帯域と遅延が安定する。暗号化が必要なら MACsec か Direct Connect 上の Site-to-Site VPN を併用する。', 10),

    (N'dx-hosted', N'Direct Connect hosted connection', N'Direct Connect ホスト型接続', N'専用線',
     N'デリバリーパートナーが自社と AWS の間の回線上に切り出して提供する接続。50 Mbps から 25 Gbps まで細かく選べる。',
     N'802.1Q VLAN / BGP (パートナー経由)', N'なし (VPN を重ねることは可能)', N'BGP (MD5 認証)',
     50, 25000, 4.0, 1, 1,
     N'https://aws.amazon.com/jp/directconnect/partners/',
     N'1 接続につき VIF は 1 本 (プライベート / トランジット / パブリックのいずれか)。複数 VIF が必要なら接続を複数取るか専用接続にする。提供できる上限速度はパートナーとロケーションの組み合わせで決まる。', 20),

    (N's2s-vpn', N'Site-to-Site VPN', N'Site-to-Site VPN (標準)', N'VPN',
     N'インターネット経由で拠点と VPC を IPsec で結ぶ。1 接続あたり 2 本のトンネルが張られ、片方が落ちても通信が続く。',
     N'IPsec / IKEv2 (UDP 500, UDP 4500)', N'IPsec (AES-GCM など)', N'事前共有キー または 証明書',
     0, 1250, 12.0, 0, 0,
     N'https://docs.aws.amazon.com/vpn/latest/s2svpn/VPNTunnels.html',
     N'標準のトンネル帯域は 1 トンネルあたり最大 1.25 Gbps。インターネット回線を使うため遅延と品質は回線に左右される。', 30),

    (N's2s-vpn-lbt', N'Site-to-Site VPN (Large Bandwidth Tunnel)', N'Site-to-Site VPN (大容量トンネル)', N'VPN',
     N'1 トンネルあたり最大 5 Gbps の大容量トンネル。Transit Gateway または Cloud WAN に接続する VPN でのみ使える。',
     N'IPsec / IKEv2 (UDP 500, UDP 4500)', N'IPsec (AES-GCM など)', N'事前共有キー または 証明書',
     0, 5000, 12.0, 0, 0,
     N'https://docs.aws.amazon.com/vpn/latest/s2svpn/VPNTunnels.html',
     N'Virtual Private Gateway への接続では使えない。2 本のトンネルは同じ帯域設定にそろえる必要があり、Accelerated VPN とは併用できない。固定 IP のカスタマーゲートウェイが前提。5 Gbps を超える場合は複数接続の ECMP で束ねる。', 40),

    (N's2s-vpn-over-dx', N'Site-to-Site VPN over Direct Connect', N'Direct Connect 上の Site-to-Site VPN', N'専用線',
     N'Direct Connect のパブリック VIF の上に IPsec VPN を張る。専用線の安定性と IPsec の暗号化を両立する。',
     N'IPsec / IKEv2 (Direct Connect 上)', N'IPsec (AES-GCM など)', N'事前共有キー または 証明書',
     0, 1250, 6.0, 1, 1,
     N'https://docs.aws.amazon.com/whitepapers/latest/aws-vpc-connectivity-options/aws-direct-connect-vpn.html',
     N'Direct Connect のポート料金と VPN の接続時間料金が両方かかる。暗号化が要件で MACsec が使えない場合の定番構成。', 50),

    (N'client-vpn', N'AWS Client VPN', N'AWS Client VPN', N'VPN',
     N'利用者の端末から VPC と社内網へつなぐマネージドのリモートアクセス VPN。OpenVPN ベース。',
     N'OpenVPN / TLS (TCP・UDP の 443 または 1194)', N'TLS', N'Active Directory / フェデレーション / 証明書',
     0, 0, 20.0, 0, 0,
     N'https://docs.aws.amazon.com/vpn/latest/clientvpn-admin/what-is.html',
     N'AWS 提供のデスクトップクライアントは Windows / macOS / Linux のみ。それ以外の OS は OpenVPN 互換クライアントで接続する。デバイスポスチャ (CrowdStrike / Jamf / JumpCloud) を有効にしたエンドポイントは AWS 提供クライアント 6.2.0 以降が必須なので、モバイル OS からは接続できない。課金はエンドポイントの関連付け時間と接続時間の 2 本立て。', 60),

    (N'verified-access', N'AWS Verified Access', N'AWS Verified Access', N'ゼロトラスト',
     N'VPN を使わずに、リクエストごとに利用者と端末の状態を評価してアプリケーションへの到達可否を決める。',
     N'HTTPS (TCP 443) / ブラウザー', N'TLS', N'IAM Identity Center / OIDC / デバイス信頼プロバイダー',
     0, 0, 10.0, 0, 0,
     N'https://docs.aws.amazon.com/verified-access/latest/ug/what-is-verified-access.html',
     N'クライアントソフトの配布が要らないため、BYOD やタブレットからの業務アプリ利用に向く。課金はアプリケーション単位の時間課金と処理データ量。', 70),

    (N'internet-public', N'Internet to public endpoint', N'インターネット (パブリックエンドポイント)', N'インターネット',
     N'インターネット経由で AWS のパブリックエンドポイント (API Gateway / ALB / S3 など) に TLS で接続する。',
     N'HTTPS (TCP 443)', N'TLS', N'IAM / Cognito / アプリケーション独自',
     0, 0, 25.0, 0, 0,
     N'https://docs.aws.amazon.com/whitepapers/latest/aws-vpc-connectivity-options/network-to-amazon-vpc-connectivity-options.html',
     N'追加の接続費用はかからず、AWS からの下り通信料だけがかかる。経路はインターネット任せなので遅延は保証されない。', 80),

    (N'cloudfront', N'Amazon CloudFront', N'CloudFront 経由', N'インターネット',
     N'エッジロケーションで受けてから AWS 内部のバックボーンでオリジンへ運ぶ。最初の TCP/TLS 確立が近くで終わるため体感が速くなる。',
     N'HTTPS (TCP 443) / HTTP/2・HTTP/3', N'TLS', N'署名付き URL / Cognito / WAF',
     0, 0, 12.0, 0, 0,
     N'https://aws.amazon.com/jp/cloudfront/',
     N'日本国内のエッジから配信される。静的配信だけでなく API のアクセラレーションにも使える。', 90),

    (N'workspaces-pcoip', N'Amazon WorkSpaces (PCoIP)', N'WorkSpaces 仮想デスクトップ (PCoIP)', N'仮想デスクトップ',
     N'クラウド上の Windows / Linux デスクトップに画面転送で接続する。端末側にはデータを置かない。',
     N'TCP/UDP 4172 (画面転送) + TCP/UDP 443 (登録・認証)', N'TLS / PCoIP', N'ディレクトリ認証 + 多要素認証',
     1, 0, 0.0, 0, 0,
     N'https://docs.aws.amazon.com/workspaces/latest/adminguide/workspaces-network-requirements.html',
     N'RTT は 100 ms 未満が推奨。100〜200 ms は利用できるが影響あり、200〜375 ms は品質が低下し、375 ms を超えると接続が切断される。帯域は 480p 動画を見る利用者 1 人あたり 1 Mbps 以上を見込む。VPC 内の VPN 経由では接続できず、パブリック IP へのインターネット到達が必要。', 100),

    (N'workspaces-dcv', N'Amazon WorkSpaces (DCV)', N'WorkSpaces 仮想デスクトップ (DCV)', N'仮想デスクトップ',
     N'PCoIP の後継プロトコル。UDP (QUIC) を優先して使い、通らない場合は TCP に落ちる。',
     N'TCP/UDP 4195 (画面転送) + TCP/UDP 443', N'TLS / QUIC', N'ディレクトリ認証 + 多要素認証',
     1, 0, 0.0, 0, 0,
     N'https://docs.aws.amazon.com/workspaces/latest/adminguide/workspaces-network-requirements.html',
     N'RTT は 250 ms 未満が推奨で、250〜400 ms は品質が低下する。Web カメラを使う場合は上り 1.7 Mbps 以上。iPad / Android のネイティブクライアントは DCV に対応していない。', 110),

    (N'iot-mqtt-tls', N'IoT Core MQTT over TLS (8883)', N'IoT Core MQTT over TLS (8883)', N'IoT',
     N'IoT デバイスの標準的な接続方法。X.509 クライアント証明書で相互認証し、Publish と Subscribe の両方ができる。',
     N'MQTT over TLS (TCP 8883)', N'TLS 1.2 / 1.3', N'X.509 クライアント証明書',
     0, 0, 0.0, 0, 0,
     N'https://docs.aws.amazon.com/iot/latest/developerguide/protocols.html',
     N'接続の維持時間は理想条件で 1〜2 週間 (保証はされない)。メッセージは最大 128 KB で、課金は 5 KB 単位。', 120),

    (N'iot-mqtt-alpn', N'IoT Core MQTT over TLS (443 / ALPN)', N'IoT Core MQTT over TLS (443・ALPN)', N'IoT',
     N'8883 番ポートが閉じている網でも MQTT を通すための方法。443 番で接続し、ALPN で MQTT だと伝える。',
     N'MQTT over TLS (TCP 443, ALPN x-amzn-mqtt-ca)', N'TLS 1.2 / 1.3', N'X.509 クライアント証明書',
     0, 0, 0.0, 0, 0,
     N'https://docs.aws.amazon.com/iot/latest/developerguide/protocols.html',
     N'クライアントが ALPN TLS 拡張に対応している必要がある。工場やオフィスの出口ファイアウォールで 443 しか開いていない場合の定番。ALPN x-amzn-mqtt-ca を使う 443 番ではカスタム認証は使えない。', 130),

    (N'iot-mqtt-wss', N'IoT Core MQTT over WebSocket (443)', N'IoT Core MQTT over WebSocket (443)', N'IoT',
     N'WebSocket の上で MQTT を話す。ブラウザーやプロキシ環境のアプリから使いやすい。',
     N'MQTT over WSS (TCP 443)', N'TLS 1.2 / 1.3', N'Signature Version 4 (Cognito など) / カスタム認証',
     0, 0, 0.0, 0, 0,
     N'https://docs.aws.amazon.com/iot/latest/developerguide/protocols.html',
     N'SigV4 で認証した場合の接続の維持時間は最長 24 時間。証明書を配れない端末やブラウザーからの接続に向く。', 140),

    (N'iot-https', N'IoT Core HTTPS publish (8443 / 443)', N'IoT Core HTTPS (送信のみ)', N'IoT',
     N'HTTPS で Publish だけを行う。Subscribe はできず、オフライン中のメッセージも受け取れない。',
     N'HTTPS (TCP 8443, または TCP 443 で ALPN x-amzn-http-ca)', N'TLS 1.2 / 1.3', N'X.509 証明書 / SigV4 / カスタム認証',
     0, 0, 0.0, 0, 0,
     N'https://docs.aws.amazon.com/iot/latest/developerguide/protocols.html',
     N'MQTT に比べてプロトコルの上乗せが大きく消費電力も増える。接続の維持や切断検知、クライアント ID の概念が無い。たまに値を送るだけの機器向け。', 150),

    (N'iot-privatelink', N'IoT Core via VPC endpoint (PrivateLink)', N'IoT Core を VPC エンドポイント経由で利用', N'IoT',
     N'IoT Core のデータプレーンを VPC のインターフェイスエンドポイントで受ける。Direct Connect や Site-to-Site VPN を通して閉域で届けられる。',
     N'MQTT over TLS (TCP 8883) / HTTPS — VPC エンドポイント経由', N'TLS 1.2 / 1.3', N'X.509 クライアント証明書',
     0, 0, 3.0, 0, 1,
     N'https://docs.aws.amazon.com/iot/latest/developerguide/IoTCore-VPC.html',
     N'プライベート DNS が自動で有効にならないため、Route 53 のプライベートホストゾーンに別名レコードを自分で作る。MQTT のキープアライブは 230 秒に丸められ、1 エンドポイントあたりの同時接続は 10 万台まで。超える場合はエンドポイントを増やして重み付けレコードで振り分ける。', 160),

    (N'iot-lorawan', N'AWS IoT Core for LoRaWAN', N'IoT Core for LoRaWAN', N'IoT',
     N'LoRaWAN ゲートウェイを AWS 管理の LoRaWAN ネットワークサーバーにつなぎ、省電力の無線センサーを収容する。',
     N'ゲートウェイ: LNS は WSS、CUPS は HTTPS / デバイス: LoRaWAN 無線', N'LoRaWAN セッション鍵 + TLS', N'ゲートウェイ証明書 + DevEUI/AppKey',
     0, 0, 0.0, 0, 0,
     N'https://docs.aws.amazon.com/general/latest/gr/iot-lorawan.html',
     N'東京リージョン (ap-northeast-1) に対応している。ゲートウェイはインターネット接続が必要。なお AWS IoT Core for Amazon Sidewalk は us-east-1 でしか使えないため、日本国内の構成では選べない。', 170),

    (N'iot-greengrass', N'AWS IoT Greengrass', N'IoT Greengrass でローカル集約', N'IoT',
     N'現場に置いたゲートウェイでデータを集約・前処理してから AWS へ送る。回線が切れている間はローカルで動き続ける。',
     N'デバイス↔GW: ローカル MQTT / GW↔AWS: MQTT over TLS (TCP 8883)', N'TLS 1.2 / 1.3', N'X.509 クライアント証明書',
     0, 0, 0.0, 0, 0,
     N'https://docs.aws.amazon.com/greengrass/v2/developerguide/',
     N'上り帯域が細い現場や、通信が途切れる現場で効く。クラウドへ送るメッセージ数を減らせるので IoT Core の費用も下がる。', 180)
) AS s (method_code, method_name, method_name_ja, category, summary, transport, encryption, authentication,
        min_mbps, max_mbps, assumed_rtt_ms, needs_dx_location, is_private_path, doc_url, remarks, display_order)
ON t.method_code = s.method_code
WHEN MATCHED THEN UPDATE SET
    t.method_name = s.method_name, t.method_name_ja = s.method_name_ja, t.category = s.category,
    t.summary = s.summary, t.transport = s.transport, t.encryption = s.encryption,
    t.authentication = s.authentication, t.min_mbps = s.min_mbps, t.max_mbps = s.max_mbps,
    t.assumed_rtt_ms = s.assumed_rtt_ms, t.needs_dx_location = s.needs_dx_location,
    t.is_private_path = s.is_private_path, t.doc_url = s.doc_url, t.remarks = s.remarks,
    t.display_order = s.display_order, t.is_active = 1
WHEN NOT MATCHED THEN INSERT
    (method_code, method_name, method_name_ja, category, summary, transport, encryption, authentication,
     min_mbps, max_mbps, assumed_rtt_ms, needs_dx_location, is_private_path, doc_url, remarks, display_order)
    VALUES (s.method_code, s.method_name, s.method_name_ja, s.category, s.summary, s.transport,
            s.encryption, s.authentication, s.min_mbps, s.max_mbps, s.assumed_rtt_ms,
            s.needs_dx_location, s.is_private_path, s.doc_url, s.remarks, s.display_order);
GO

/* ---------- m_device_profile ----------
   回線速度と遅延は代表的な水準の想定値。実測値ではない。
*/
MERGE dbo.m_device_profile AS t
USING (VALUES
    (N'hq-pc',        N'本社 PC (社内 LAN)',             N'社内端末',  N'社内 LAN → 構内配線 → DX ロケーション', 1000, 1000,  3.0, 1,
     N'本社のフロア LAN につながった業務 PC。DX ロケーションまで自社回線で届く。',
     NULL, 10),
    (N'branch-pc',    N'支社 PC (拠点 LAN)',             N'社内端末',  N'拠点 LAN → 広域イーサネット → DX ロケーション', 100, 100, 10.0, 1,
     N'広域イーサネットで本社または DX ロケーションに集約される支社の PC。',
     NULL, 20),
    (N'factory-ot',   N'工場の制御系端末 (OT 網)',        N'社内端末',  N'OT 網 → 情報系 DMZ → DX ロケーション', 100, 100, 12.0, 1,
     N'生産設備と同じネットワークにある端末。出口のファイアウォールが厳しく、開いているポートが限られることが多い。',
     N'出口で 443 番しか開いていない場合は、IoT Core への接続に ALPN (x-amzn-mqtt-ca) を使う必要がある。', 30),
    (N'home-pc',      N'在宅勤務 PC (社給ノート)',        N'社外端末',  N'家庭用 FTTH (IPv6 IPoE)',          300,  200, 18.0, 0,
     N'自宅の光回線から接続する社給ノート PC。資産管理と MDM の対象。',
     NULL, 40),
    (N'mobile-pc',    N'モバイル PC (社給・5G/LTE)',      N'社外端末',  N'キャリア 5G / LTE',                100,   30, 35.0, 0,
     N'テザリングや内蔵 SIM で接続する社給ノート PC。',
     NULL, 50),
    (N'ipad-corp',    N'iPad (社給・MDM 管理)',           N'タブレット', N'社外 Wi-Fi / 5G / LTE',            150,   40, 28.0, 0,
     N'現場や外出先で使う社給の iPad。MDM で構成プロファイルと証明書を配布できる。',
     N'iPadOS には AWS 提供の Client VPN デスクトップクライアントが無い。App Store の OpenVPN 互換クライアントに構成ファイルを配る形になる。WorkSpaces の iPad 公式クライアントは PCoIP 専用で DCV には対応していない。', 60),
    (N'ipad-byod',    N'iPad (BYOD・個人所有)',           N'タブレット', N'家庭用 Wi-Fi / 5G / LTE',          150,   40, 30.0, 0,
     N'個人所有の iPad から業務システムを見る想定。端末に証明書やデータを残さない作りが前提。',
     N'証明書の配布と回収ができないため、クライアント証明書を前提にする接続方式は実質選べない。ブラウザーだけで完結する方式が適する。', 70),
    (N'android-tab',  N'Android タブレット (社給)',       N'タブレット', N'社外 Wi-Fi / 5G / LTE',            150,   40, 28.0, 0,
     N'現場作業や点検で使う Android タブレット。',
     N'WorkSpaces の Android クライアントも PCoIP 向けで、DCV には対応していない。', 80),
    (N'smartphone',   N'スマートフォン (社給)',           N'タブレット', N'キャリア 5G / LTE',                100,   30, 32.0, 0,
     N'承認や照会をスマートフォンから行う想定。',
     NULL, 90),
    (N'iot-wifi',     N'IoT センサー (構内 Wi-Fi)',       N'IoT',       N'構内 Wi-Fi → 拠点 LAN',             20,    10, 20.0, 1,
     N'拠点の Wi-Fi に載せる温湿度計や電力計など。',
     NULL, 100),
    (N'iot-lte',      N'IoT センサー (LTE-M / NB-IoT)',   N'IoT',       N'LPWA セルラー (LTE-M / NB-IoT)',   0.3,  0.1, 200.0, 0,
     N'電源とネットワークが無い場所に置く SIM 内蔵のセンサー。',
     N'上り帯域が極端に細いため、1 回の送信量を小さくする設計が前提になる。遅延も大きい。', 110),
    (N'iot-lora',     N'IoT センサー (LoRaWAN)',          N'IoT',       N'LoRaWAN → ゲートウェイ → インターネット', 0.05, 0.05, 1000.0, 0,
     N'電池で数年動かす省電力センサー。LoRaWAN ゲートウェイで集約する。',
     N'データレートが数十 kbps 以下で送信間隔にも制約があるため、常時監視ではなく定期計測に向く。', 120),
    (N'iot-gateway',  N'IoT ゲートウェイ (Greengrass)',   N'IoT',       N'拠点 LAN / FTTH',                  100,  100, 15.0, 1,
     N'現場の機器を束ねて AWS へ中継するゲートウェイ。ローカルで前処理もする。',
     NULL, 130)
) AS s (device_code, device_name_ja, category, access_name, downlink_mbps, uplink_mbps,
        assumed_rtt_ms, is_corporate_net, summary, remarks, display_order)
ON t.device_code = s.device_code
WHEN MATCHED THEN UPDATE SET
    t.device_name_ja = s.device_name_ja, t.category = s.category, t.access_name = s.access_name,
    t.downlink_mbps = s.downlink_mbps, t.uplink_mbps = s.uplink_mbps, t.assumed_rtt_ms = s.assumed_rtt_ms,
    t.is_corporate_net = s.is_corporate_net, t.summary = s.summary, t.remarks = s.remarks,
    t.display_order = s.display_order, t.is_active = 1
WHEN NOT MATCHED THEN INSERT
    (device_code, device_name_ja, category, access_name, downlink_mbps, uplink_mbps,
     assumed_rtt_ms, is_corporate_net, summary, remarks, display_order)
    VALUES (s.device_code, s.device_name_ja, s.category, s.access_name, s.downlink_mbps, s.uplink_mbps,
            s.assumed_rtt_ms, s.is_corporate_net, s.summary, s.remarks, s.display_order);
GO

PRINT N'network masters (locations / partners / methods / devices) seeded';
GO
