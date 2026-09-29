/* ============================================================
   AwsConfigSimDb : seed master data

   service_name には AWS Price List API の offerCode を入れる。
   オンライン更新はこの値でマスターと価格を突き合わせる。
   icon_key は公式アイコン (Arch_<名前>_64.svg) を正規化した値。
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

/* ---------- m_app_setting ---------- */
MERGE dbo.m_app_setting AS t
USING (VALUES
    (N'PriceListBaseUrl',    N'https://pricing.us-east-1.amazonaws.com', N'AWS Price List Bulk API のホスト'),
    (N'PriceListIndexPath',  N'/offers/v1.0/aws/index.json', N'サービス一覧(offerCode)の索引'),
    (N'IconPageUrl',         N'https://aws.amazon.com/architecture/icons/', N'公式アイコン配布ページ(ZIPのURLをここから探す)'),
    (N'IconZipUrlPattern',   N'architecture-icon-release/Icon-package', N'配布ページ内でZIPを見分ける手掛かり'),
    (N'DefaultCurrency',     N'USD',       N'既定の通貨コード(Price List API は USD 建てのみ)'),
    (N'BaseCurrency',        N'USD',       N'併記する基準通貨'),
    (N'JpyPerUsd',           N'',          N'円換算レート(利用者が任意で設定。空なら円は表示しない)'),
    (N'DefaultRegion',       N'ap-northeast-1', N'既定のリージョン'),
    (N'HoursPerMonth',       N'730',       N'月額換算に用いる時間数'),
    (N'MaxPriceRowsPerService', N'20000',  N'1サービスあたりに取り込む価格行の上限')
) AS s (setting_key, setting_value, remarks)
ON t.setting_key = s.setting_key
WHEN MATCHED THEN UPDATE SET t.setting_value = s.setting_value, t.remarks = s.remarks, t.updated_at = SYSDATETIME()
WHEN NOT MATCHED THEN INSERT (setting_key, setting_value, remarks) VALUES (s.setting_key, s.setting_value, s.remarks);
GO

/* ---------- m_service_category ----------
   layer_no が構成図の自動レイアウト段を決める。
*/
MERGE dbo.m_service_category AS t
USING (VALUES
    (N'edge',        N'エッジ / コンテンツ配信',   N'Networking-Content-Delivery', 0, 10),
    (N'network',     N'ネットワーク',              N'Networking-Content-Delivery', 1, 20),
    (N'compute',     N'コンピューティング',        N'Compute',                     2, 30),
    (N'container',   N'コンテナー',                N'Containers',                  2, 40),
    (N'web',         N'Web / アプリケーション',    N'Front-End-Web-Mobile',        2, 50),
    (N'database',    N'データベース',              N'Databases',                   3, 60),
    (N'storage',     N'ストレージ',                N'Storage',                     3, 70),
    (N'analytics',   N'分析 / データ基盤',         N'Analytics',                   3, 80),
    (N'integration', N'統合 / メッセージング',     N'Application-Integration',     4, 90),
    (N'ai',          N'AI / 機械学習',             N'Artificial-Intelligence',     4, 100),
    (N'iot',         N'IoT',                       N'Internet-of-Things',          4, 110),
    (N'identity',    N'ID / アクセス管理',         N'Security-Identity',           5, 120),
    (N'security',    N'セキュリティ',              N'Security-Identity',           5, 130),
    (N'management',  N'管理 / ガバナンス',         N'Management-Tools',            6, 140),
    (N'devops',      N'DevOps / 開発者ツール',     N'Developer-Tools',             6, 150),
    (N'hybrid',      N'ハイブリッド / 移行',       N'Migration-Modernization',     6, 160),
    (N'other',       N'その他 (自動取り込み)',     N'General-Icons',               2, 900)
) AS s (category_code, category_name, icon_folder, layer_no, display_order)
ON t.category_code = s.category_code
WHEN MATCHED THEN UPDATE SET t.category_name = s.category_name, t.icon_folder = s.icon_folder,
                             t.layer_no = s.layer_no, t.display_order = s.display_order, t.is_active = 1
WHEN NOT MATCHED THEN INSERT (category_code, category_name, icon_folder, layer_no, display_order)
                      VALUES (s.category_code, s.category_name, s.icon_folder, s.layer_no, s.display_order);
GO

/* ---------- m_region ----------
   'global' は CloudFront / Route 53 / IAM / WAF のように
   リージョンを持たないサービスの価格を入れる先。
*/
MERGE dbo.m_region AS t
USING (VALUES
    (N'ap-northeast-1', N'東京',                    N'Asia Pacific',   10),
    (N'ap-northeast-3', N'大阪',                    N'Asia Pacific',   20),
    (N'ap-northeast-2', N'ソウル',                  N'Asia Pacific',   30),
    (N'ap-southeast-1', N'シンガポール',            N'Asia Pacific',   40),
    (N'ap-southeast-2', N'シドニー',                N'Asia Pacific',   50),
    (N'us-east-1',      N'バージニア北部',          N'North America',  60),
    (N'us-west-2',      N'オレゴン',                N'North America',  70),
    (N'eu-west-1',      N'アイルランド',            N'Europe',         80),
    (N'eu-central-1',   N'フランクフルト',          N'Europe',         90),
    (N'global',         N'グローバル (地域非依存)', N'Global',        100)
) AS s (arm_region_name, region_label, geography, display_order)
ON t.arm_region_name = s.arm_region_name
WHEN MATCHED THEN UPDATE SET t.region_label = s.region_label, t.geography = s.geography,
                             t.display_order = s.display_order, t.is_active = 1
WHEN NOT MATCHED THEN INSERT (arm_region_name, region_label, geography, display_order)
                      VALUES (s.arm_region_name, s.region_label, s.geography, s.display_order);
GO

/* ---------- m_service ---------- */
IF OBJECT_ID(N'tempdb..#seed_service') IS NOT NULL DROP TABLE #seed_service;
CREATE TABLE #seed_service
(
    service_code    NVARCHAR(160) NOT NULL PRIMARY KEY,
    service_name    NVARCHAR(200) NOT NULL,
    display_name_ja NVARCHAR(200) NOT NULL,
    category_code   NVARCHAR(60)  NOT NULL,
    service_family  NVARCHAR(100) NULL,
    summary         NVARCHAR(400) NOT NULL,
    description     NVARCHAR(MAX) NOT NULL,
    doc_url         NVARCHAR(400) NOT NULL,
    icon_key        NVARCHAR(200) NOT NULL,
    default_sku     NVARCHAR(200) NULL,
    default_unit    NVARCHAR(60)  NULL,
    default_monthly_units DECIMAL(18,4) NOT NULL
);
GO

INSERT INTO #seed_service
(service_code, service_name, display_name_ja, category_code, service_family, summary, description, doc_url, icon_key, default_sku, default_unit, default_monthly_units)
VALUES
/* === layer 0 : エッジ / コンテンツ配信 === */
(N'cloudfront', N'AmazonCloudFront', N'Amazon CloudFront', N'edge', N'Networking-Content-Delivery',
 N'世界中のエッジロケーションからコンテンツを配信する CDN。',
 N'600 か所以上のエッジロケーションで静的・動的コンテンツをキャッシュし、利用者に最も近い拠点から配信する。TLS 終端、オリジンシールド、署名付き URL、Lambda@Edge と CloudFront Functions によるエッジ実行に対応する。AWS WAF と AWS Shield を組み合わせるとインターネット公開の最前段として機能する。転送量(GB)とリクエスト数で課金され、リージョンごとに単価が異なる。',
 N'https://docs.aws.amazon.com/ja_jp/AmazonCloudFront/latest/DeveloperGuide/', N'amazon-cloudfront', N'JP-DataTransfer-Out-Bytes', N'GB', 1000),
(N'route53', N'AmazonRoute53', N'Amazon Route 53', N'edge', N'Networking-Content-Delivery',
 N'権威 DNS とヘルスチェック、トラフィックルーティングを提供する DNS サービス。',
 N'パブリックホストゾーンとプライベートホストゾーンをホストする。加重・レイテンシー・位置情報・フェイルオーバー・多値回答の各ルーティングポリシーと、エンドポイントのヘルスチェックを備える。ドメイン登録も行える。ホストゾーン数とクエリ数で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/Route53/latest/DeveloperGuide/', N'amazon-route-53', N'DNS-Queries', N'Queries', 1000000),
(N'global-accelerator', N'AWSGlobalAccelerator', N'AWS Global Accelerator', N'edge', N'Networking-Content-Delivery',
 N'AWS のネットワークへ最短で引き込む固定 Anycast IP を提供する。',
 N'静的 Anycast IP アドレスを 2 つ払い出し、利用者のトラフィックを最寄りの AWS エッジから AWS バックボーンへ載せる。TCP/UDP をそのまま扱えるため、HTTP 以外のプロトコルにも使える。エンドポイントのヘルスチェックとリージョン間フェイルオーバーに対応する。アクセラレーター時間と転送量で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/global-accelerator/latest/dg/', N'aws-global-accelerator', NULL, N'Hrs', 730),

/* === layer 1 : ネットワーク === */
(N'vpc', N'AmazonVPC', N'Amazon VPC', N'network', N'Networking-Content-Delivery',
 N'AWS 内にプライベートな IP アドレス空間を構成する仮想ネットワーク。',
 N'サブネット分割、ルートテーブル、セキュリティグループ、ネットワーク ACL による通信制御を提供する。インターネットゲートウェイ、NAT ゲートウェイ、VPC エンドポイント(Gateway / Interface)、VPC ピアリングを組み合わせて経路を設計する。VPC 自体は無償で、NAT ゲートウェイの時間課金・データ処理、Interface エンドポイントの時間課金、VPN 接続などが費用となる。すべての構成の土台。',
 N'https://docs.aws.amazon.com/ja_jp/vpc/latest/userguide/', N'amazon-virtual-private-cloud', N'PublicIPv4:InUseAddress', N'Hrs', 730),
(N'elb', N'AWSELB', N'Elastic Load Balancing', N'network', N'Networking-Content-Delivery',
 N'ALB / NLB / GWLB の 3 種類を提供するマネージドロードバランサー。',
 N'Application Load Balancer は L7 でパスやホストによるルーティング、WAF 連携、Lambda ターゲットに対応する。Network Load Balancer は L4 で超低遅延・固定 IP を提供し、Gateway Load Balancer はサードパーティ製アプライアンスの挿入に使う。時間課金と LCU(処理量に応じた容量ユニット)の合算で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/elasticloadbalancing/latest/userguide/', N'elastic-load-balancing', N'APN1-LoadBalancerUsage', N'Hrs', 730),
(N'direct-connect', N'AWSDirectConnect', N'AWS Direct Connect', N'network', N'Networking-Content-Delivery',
 N'インターネットを経由せず専用線で AWS に接続する閉域接続サービス。',
 N'接続パートナーのロケーションで AWS のルーターと BGP ピアリングする。Private VIF で VPC へ、Public VIF で S3 などのパブリックサービスへ、Transit VIF で Transit Gateway へ到達する。50Mbps〜100Gbps の回線が選択でき、安定した帯域と低遅延が必要な構成で採用される。ポート時間とアウトバウンド転送量で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/directconnect/latest/UserGuide/', N'aws-direct-connect', NULL, N'hours', 730),
(N'transit-gateway', N'AmazonVPC', N'AWS Transit Gateway', N'network', N'Networking-Content-Delivery',
 N'多数の VPC とオンプレミスを 1 か所に集約するネットワークハブ。',
 N'VPC ピアリングの組み合わせ爆発を避け、ハブ&スポーク型で経路を集約する。ルートテーブルを分けることでセグメント間の通信を制御でき、リージョン間ピアリングにも対応する。アタッチメント時間とデータ処理量で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/vpc/latest/tgw/', N'aws-transit-gateway', N'TransitGateway-Hours', N'hour', 730),
(N'client-vpn', N'AmazonVPC', N'AWS Client VPN', N'network', N'Networking-Content-Delivery',
 N'リモート利用者が VPC へ接続するためのマネージド VPN。',
 N'OpenVPN ベースのクライアントから接続し、証明書または Active Directory / SAML で認証する。接続先のサブネットごとに認可ルールを設定でき、分割トンネルにも対応する。エンドポイント関連付け時間と接続時間で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/vpn/latest/clientvpn-admin/', N'aws-client-vpn', N'ClientVPN-EndpointHours', N'Hourly', 730),
(N'privatelink', N'AmazonVPC', N'AWS PrivateLink', N'network', N'Networking-Content-Delivery',
 N'VPC からサービスへインターネットを経由せず閉域で接続する。',
 N'Interface VPC エンドポイントを作り、AWS のサービスや他アカウントのサービスへプライベート IP で到達する。トラフィックが VPC の外へ出ないため、閉域要件のある構成で使われる。エンドポイントの時間課金とデータ処理量で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/vpc/latest/privatelink/', N'aws-privatelink', N'VpcEndpoint-Hours', N'Hrs', 730),
(N'network-firewall', N'AWSNetworkFirewall', N'AWS Network Firewall', N'network', N'Security-Identity',
 N'VPC 境界に置くマネージド型のステートフルファイアウォール。',
 N'Suricata 互換のルールで侵入防止(IPS)、ドメインフィルタリング、プロトコル検査を行う。ハブ&スポーク構成のインスペクション VPC に置いて全スポークの通信を検査する構成が一般的。エンドポイント時間とトラフィック処理量で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/network-firewall/latest/developerguide/', N'aws-network-firewall', NULL, N'Hourly', 730),

/* === layer 2 : コンピューティング / コンテナー / Web === */
(N'ec2', N'AmazonEC2', N'Amazon EC2', N'compute', N'Compute',
 N'Linux / Windows の仮想サーバーを従量課金で利用する IaaS の中核。',
 N'汎用(M/T)・コンピューティング最適化(C)・メモリ最適化(R/X)・ストレージ最適化(I/D)・高速コンピューティング(P/G)など多数のファミリーがあり、vCPU とメモリの組み合わせで選択する。Auto Scaling グループによる自動増減、配置グループ、Elastic IP、EBS ボリュームを組み合わせて構成する。1 年/3 年の Savings Plans やリザーブドインスタンスによる割引、スポットインスタンスによる低価格利用に対応する。',
 N'https://docs.aws.amazon.com/ja_jp/AWSEC2/latest/UserGuide/', N'amazon-ec2', N't3.medium', N'Hrs', 730),
(N'ebs', N'AmazonEC2', N'Amazon EBS', N'storage', N'Storage',
 N'EC2 に接続するブロックストレージ。',
 N'gp3(汎用 SSD)、io2 Block Express(プロビジョンド IOPS)、st1/sc1(HDD)の各ボリュームタイプがある。gp3 は容量と IOPS・スループットを独立して指定できる。スナップショットは S3 に保存され、増分でコピーされる。EC2 と同じ offerCode(AmazonEC2)の中で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/ebs/latest/userguide/', N'amazon-elastic-block-store', N'EBS:VolumeUsage.gp3', N'GB-Mo', 500),
(N'lambda', N'AWSLambda', N'AWS Lambda', N'compute', N'Compute',
 N'イベント駆動でコードを実行するサーバーレスコンピューティング。',
 N'API Gateway、S3、DynamoDB Streams、EventBridge、SQS など多様なイベント源から起動する。メモリ(と比例する CPU)を指定し、実行時間の GB 秒とリクエスト数で課金される。月 100 万リクエスト・40 万 GB 秒の無償枠がある。プロビジョンドコンカレンシーでコールドスタートを避けられ、Lambda SnapStart は Java の起動を短縮する。',
 N'https://docs.aws.amazon.com/ja_jp/lambda/latest/dg/', N'aws-lambda', N'Lambda-GB-Second', N'Lambda-GB-Second', 100000),
(N'ecs', N'AmazonECS', N'Amazon ECS', N'container', N'Containers',
 N'AWS ネイティブのコンテナーオーケストレーション。',
 N'タスク定義でコンテナーを定義し、サービスとして常駐させるかタスクとして単発実行する。起動タイプは EC2(自前のインスタンス群)と Fargate(サーバーレス)から選ぶ。ALB との統合、サービス検出(Cloud Map)、Auto Scaling を備える。コントロールプレーンは無償で、EC2 起動タイプでは EC2 の料金、Fargate では vCPU 時間とメモリ GB 時間で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/AmazonECS/latest/developerguide/', N'amazon-elastic-container-service', N'Fargate-vCPU-Hours:perCPU', N'hours', 730),
(N'eks', N'AmazonEKS', N'Amazon EKS', N'container', N'Containers',
 N'マネージドな Kubernetes コントロールプレーン。',
 N'アップストリーム準拠の Kubernetes を提供し、コントロールプレーンはクラスターあたりの時間課金となる。データプレーンはマネージドノードグループ(EC2)、セルフマネージドノード、Fargate から選べる。IRSA(IAM Roles for Service Accounts)、VPC CNI、EKS アドオン、Karpenter によるノード自動調達を組み合わせて運用する。',
 N'https://docs.aws.amazon.com/ja_jp/eks/latest/userguide/', N'amazon-elastic-kubernetes-service', N'AmazonEKS-Hours:perCluster', N'Hours', 730),
(N'fargate', N'AmazonECS', N'AWS Fargate', N'container', N'Containers',
 N'サーバーを管理せずコンテナーを実行するサーバーレスコンピューティング。',
 N'ECS と EKS のデータプレーンとして動き、EC2 インスタンスの管理が不要になる。タスクごとに vCPU とメモリを指定し、起動から終了までの秒単位で課金される。パッチ適用やスケーリングの運用負荷を下げられる一方、単価は EC2 より高い。ECS と同じ offerCode の中で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/AmazonECS/latest/userguide/what-is-fargate.html', N'aws-fargate', N'Fargate-vCPU-Hours:perCPU', N'hours', 730),
(N'ecr', N'AmazonECR', N'Amazon ECR', N'container', N'Containers',
 N'コンテナーイメージを保管するプライベートレジストリ。',
 N'IAM でアクセス制御し、イメージの脆弱性スキャン(基本/拡張)、イメージの不変タグ、ライフサイクルポリシーによる自動削除に対応する。プルスルーキャッシュで公開レジストリのイメージをキャッシュできる。保管容量(GB/月)と、リージョン外へのデータ転送で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/AmazonECR/latest/userguide/', N'amazon-elastic-container-registry', NULL, N'GB-Mo', 50),
(N'app-runner', N'AWSAppRunner', N'AWS App Runner', N'web', N'Compute',
 N'コンテナーやソースコードから Web アプリを直接動かすマネージドサービス。',
 N'ソースリポジトリまたは ECR のイメージを指定するだけで、ビルド・デプロイ・ロードバランシング・TLS・自動スケールまで面倒を見る。VPC コネクタで VPC 内のリソースにも接続できる。アクティブなコンピューティング時間とプロビジョニング済みメモリで課金される。',
 N'https://docs.aws.amazon.com/ja_jp/apprunner/latest/dg/', N'aws-app-runner', NULL, N'vCPU-hour', 730),
(N'elastic-beanstalk', N'AWSElasticBeanstalk', N'AWS Elastic Beanstalk', N'web', N'Compute',
 N'アプリをアップロードするだけで実行環境一式を構築する PaaS。',
 N'Java・.NET・PHP・Node.js・Python・Ruby・Go・Docker に対応し、EC2・Auto Scaling・ELB・CloudWatch を自動で組み立てる。環境設定は後から変更でき、Blue/Green デプロイにも対応する。Beanstalk 自体は無償で、構成される EC2 などの料金がかかる。',
 N'https://docs.aws.amazon.com/ja_jp/elasticbeanstalk/latest/dg/', N'aws-elastic-beanstalk', NULL, N'Hrs', 730),
(N'batch', N'AWSBatch', N'AWS Batch', N'compute', N'Compute',
 N'バッチ処理のジョブキューと計算資源の調達を自動化する。',
 N'ジョブ定義・ジョブキュー・コンピューティング環境を定義すると、キューの滞留に応じて EC2 や Fargate を自動で増減する。スポットインスタンスを併用してコストを抑えられる。Batch 自体は無償で、使われた EC2 / Fargate の料金がかかる。',
 N'https://docs.aws.amazon.com/ja_jp/batch/latest/userguide/', N'aws-batch', NULL, N'Hrs', 730),
(N'lightsail', N'AmazonLightsail', N'Amazon Lightsail', N'compute', N'Compute',
 N'月額固定で使える、構成を単純化した仮想サーバー。',
 N'CPU・メモリ・ストレージ・転送量をひとまとめにした月額固定のプランで提供される。WordPress などのアプリ入りイメージから起動でき、ロードバランサーやマネージドデータベースも同じ料金体系で使える。小規模用途や検証環境に向く。',
 N'https://docs.aws.amazon.com/ja_jp/lightsail/latest/userguide/', N'amazon-lightsail', NULL, N'Hrs', 730),
(N'workspaces', N'AmazonWorkSpaces', N'Amazon WorkSpaces', N'compute', N'End-User-Computing',
 N'Windows / Linux のデスクトップをクラウドから配信する DaaS。',
 N'ユーザーごとに専用のデスクトップを払い出し、ブラウザーや専用クライアントから接続する。Active Directory と連携し、既定のバンドル(CPU/メモリ/ストレージの組み合わせ)から選ぶ。月額課金と時間課金を選択でき、利用時間が短い場合は時間課金が有利になる。',
 N'https://docs.aws.amazon.com/ja_jp/workspaces/latest/adminguide/', N'amazon-workspaces-family', NULL, N'Month', 10),

/* === layer 3 : データベース / ストレージ / 分析 === */
(N's3', N'AmazonS3', N'Amazon S3', N'storage', N'Storage',
 N'容量無制限のオブジェクトストレージ。',
 N'Standard・Intelligent-Tiering・Standard-IA・One Zone-IA・Glacier Instant/Flexible/Deep Archive のストレージクラスがあり、ライフサイクルルールで自動的に移行できる。バージョニング、オブジェクトロック、レプリケーション、静的ウェブサイトホスティング、S3 Select に対応する。保管容量、リクエスト数、データ転送で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/AmazonS3/latest/userguide/', N'amazon-simple-storage-service', N'APN1-TimedStorage-ByteHrs', N'GB-Mo', 1000),
(N'efs', N'AmazonEFS', N'Amazon EFS', N'storage', N'Storage',
 N'複数の EC2 から同時にマウントできる NFS 共有ファイルストレージ。',
 N'NFSv4.1 に対応し、容量を事前に確保せず使った分だけ課金される。Standard と One Zone、さらに標準アクセスと低頻度アクセス(IA)のクラスがあり、ライフサイクル管理で自動移行できる。Elastic / Provisioned / Bursting のスループットモードを選べる。',
 N'https://docs.aws.amazon.com/ja_jp/efs/latest/ug/', N'amazon-efs', N'APN1-TimedStorage-ByteHrs', N'GB-Mo', 500),
(N'fsx', N'AmazonFSx', N'Amazon FSx', N'storage', N'Storage',
 N'Windows / Lustre / NetApp ONTAP / OpenZFS のマネージドファイルシステム。',
 N'FSx for Windows File Server は SMB と Active Directory 連携を、FSx for Lustre は HPC 向けの高スループットを、FSx for NetApp ONTAP はスナップショットや重複排除を含む ONTAP 機能を提供する。用途に応じて選ぶ。容量とスループット容量で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/fsx/', N'amazon-fsx', NULL, N'GB-Mo', 1000),
(N'backup', N'AWSBackup', N'AWS Backup', N'storage', N'Storage',
 N'EBS・RDS・EFS・DynamoDB などを一元的に保護するバックアップ。',
 N'バックアップ計画(頻度・保持期間・コピー先)をポリシーとして定義し、タグで対象を選ぶ。リージョン間・アカウント間コピー、Backup Vault Lock による改ざん防止に対応する。バックアップ保管容量と復元量で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/aws-backup/latest/devguide/', N'aws-backup', NULL, N'GB', 500),
(N'storage-gateway', N'AWSStorageGateway', N'AWS Storage Gateway', N'storage', N'Storage',
 N'オンプレミスから AWS のストレージへ橋渡しするハイブリッドゲートウェイ。',
 N'File Gateway(SMB/NFS を S3 へ)、Volume Gateway(iSCSI を EBS スナップショットへ)、Tape Gateway(仮想テープを Glacier へ)の 3 形態がある。既存のバックアップ資産を活かしたままクラウドへ退避する用途に使われる。',
 N'https://docs.aws.amazon.com/ja_jp/storagegateway/latest/userguide/', N'aws-storage-gateway', NULL, N'GB-Mo', 500),
(N'rds', N'AmazonRDS', N'Amazon RDS', N'database', N'Databases',
 N'MySQL / PostgreSQL / MariaDB / Oracle / SQL Server のマネージドデータベース。',
 N'パッチ適用・バックアップ・障害検知とフェイルオーバーを AWS が受け持つ。マルチ AZ 配置で自動フェイルオーバー、リードレプリカで読み取りを分散する。自動バックアップと Point-in-Time リカバリ、Performance Insights による性能分析に対応する。インスタンス時間とストレージ、I/O で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/AmazonRDS/latest/UserGuide/', N'amazon-rds', N'db.t3.medium', N'Hrs', 730),
(N'aurora', N'AmazonRDS', N'Amazon Aurora', N'database', N'Databases',
 N'MySQL / PostgreSQL 互換で、ストレージを分離した高性能データベース。',
 N'6 か所に複製される専用ストレージ層により、可用性と耐久性を高めている。最大 15 台のリードレプリカ、1 秒未満のレプリカラグ、バックトラック(MySQL 互換)に対応する。Aurora Serverless v2 は負荷に応じて ACU 単位で自動的に容量を増減する。RDS と同じ offerCode の中で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/AmazonRDS/latest/AuroraUserGuide/', N'amazon-aurora', NULL, N'ACU-Hr', 730),
(N'dynamodb', N'AmazonDynamoDB', N'Amazon DynamoDB', N'database', N'Databases',
 N'1 桁ミリ秒の応答を返すフルマネージドな NoSQL データベース。',
 N'パーティションキーとソートキーで設計し、グローバルセカンダリインデックスで検索軸を足す。オンデマンドキャパシティとプロビジョンドキャパシティを選べ、Auto Scaling にも対応する。DynamoDB Streams による変更ログ、グローバルテーブルによるマルチリージョン複製、TTL による自動削除、DAX によるキャッシュを備える。',
 N'https://docs.aws.amazon.com/ja_jp/amazondynamodb/latest/developerguide/', N'amazon-dynamodb', N'APN1-ReadRequestUnits', N'ReadRequestUnits', 1000000),
(N'elasticache', N'AmazonElastiCache', N'Amazon ElastiCache', N'database', N'Databases',
 N'Redis / Valkey / Memcached のマネージドインメモリキャッシュ。',
 N'データベースの負荷軽減、セッション管理、リーダーボード、レート制限などに使われる。Redis 互換ではレプリケーション、自動フェイルオーバー、クラスターモードによるシャーディング、スナップショットに対応する。Serverless では容量管理なしで使える。ノード時間で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/AmazonElastiCache/latest/red-ug/', N'amazon-elasticache', N'cache.r6g.large', N'Hrs', 730),
(N'documentdb', N'AmazonDocDB', N'Amazon DocumentDB', N'database', N'Databases',
 N'MongoDB 互換のマネージドドキュメントデータベース。',
 N'ストレージとコンピューティングを分離した構成で、最大 15 台のリードレプリカを持てる。既存の MongoDB ドライバーとツールがそのまま使える。インスタンス時間、ストレージ、I/O、バックアップで課金される。',
 N'https://docs.aws.amazon.com/ja_jp/documentdb/latest/developerguide/', N'amazon-documentdb', NULL, N'Hrs', 730),
(N'memorydb', N'AmazonMemoryDB', N'Amazon MemoryDB', N'database', N'Databases',
 N'Redis 互換で、耐久性を備えたインメモリデータベース。',
 N'ElastiCache と異なり、マルチ AZ のトランザクションログにより書き込みの耐久性を確保するため、キャッシュではなくプライマリデータベースとして使える。マイクロ秒の読み取り、1 桁ミリ秒の書き込みを提供する。',
 N'https://docs.aws.amazon.com/ja_jp/memorydb/latest/devguide/', N'amazon-memorydb', NULL, N'Hrs', 730),
(N'redshift', N'AmazonRedshift', N'Amazon Redshift', N'analytics', N'Analytics',
 N'ペタバイト級に対応する列指向のデータウェアハウス。',
 N'RA3 ノードではコンピューティングとマネージドストレージが分離され、Redshift Spectrum で S3 上のデータを直接クエリできる。Serverless では RPU 単位で自動的に容量を増減する。同時実行スケーリング、マテリアライズドビュー、データ共有に対応する。',
 N'https://docs.aws.amazon.com/ja_jp/redshift/latest/mgmt/', N'amazon-redshift', NULL, N'Hrs', 730),
(N'athena', N'AmazonAthena', N'Amazon Athena', N'analytics', N'Analytics',
 N'S3 上のデータを標準 SQL で直接分析するサーバーレスクエリサービス。',
 N'Presto / Trino ベースで、事前のロードやサーバー構築が不要。Glue データカタログをスキーマとして使う。Parquet や ORC の列指向形式とパーティション分割によりスキャン量を減らせる。スキャンしたデータ量(TB)で課金されるため、形式と分割の設計がそのまま費用に効く。',
 N'https://docs.aws.amazon.com/ja_jp/athena/latest/ug/', N'amazon-athena', N'DataScannedInTB', N'Terabytes', 10),
(N'glue', N'AWSGlue', N'AWS Glue', N'analytics', N'Analytics',
 N'サーバーレスの ETL とデータカタログ。',
 N'クローラーがデータ源のスキーマを推定してデータカタログに登録し、Spark または Python シェルのジョブで変換する。Glue Studio で視覚的にジョブを組める。DPU(データ処理ユニット)時間で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/glue/latest/dg/', N'aws-glue', NULL, N'DPU-Hour', 100),
(N'emr', N'ElasticMapReduce', N'Amazon EMR', N'analytics', N'Analytics',
 N'Spark / Hadoop / Hive などをマネージドで実行するクラスター。',
 N'OSS のビッグデータフレームワークをそのまま使える。EC2・EKS・Serverless の各実行形態があり、スポットインスタンスの併用でコストを抑えられる。EMR のサーチャージに加え、基盤となる EC2 の料金がかかる。',
 N'https://docs.aws.amazon.com/ja_jp/emr/latest/ManagementGuide/', N'amazon-emr', NULL, N'Hrs', 730),
(N'kinesis', N'AmazonKinesis', N'Amazon Kinesis Data Streams', N'analytics', N'Analytics',
 N'大量のストリーミングデータをリアルタイムに取り込む。',
 N'シャード単位で並列処理し、取り込んだデータを既定 24 時間(最大 365 日)保持する。複数のコンシューマーが同じストリームを独立して読める。オンデマンドとプロビジョンドの容量モードがある。Firehose を使うと S3 や Redshift へ簡単に配信できる。',
 N'https://docs.aws.amazon.com/ja_jp/streams/latest/dev/', N'amazon-kinesis', NULL, N'ShardHour', 730),
(N'msk', N'AmazonMSK', N'Amazon MSK', N'analytics', N'Analytics',
 N'Apache Kafka をマネージドで運用するサービス。',
 N'既存の Kafka クライアントとツールをそのまま使える。ブローカーのプロビジョニング、パッチ適用、監視を AWS が受け持つ。Serverless ではクラスター容量の管理が不要になる。ブローカー時間とストレージで課金される。',
 N'https://docs.aws.amazon.com/ja_jp/msk/latest/developerguide/', N'amazon-managed-streaming-for-apache-kafka', NULL, N'hours', 730),
(N'opensearch', N'AmazonES', N'Amazon OpenSearch Service', N'analytics', N'Analytics',
 N'全文検索とログ分析のためのマネージド検索エンジン。',
 N'OpenSearch / Elasticsearch 互換で、OpenSearch Dashboards による可視化を含む。UltraWarm と Cold Storage で古いログを安価に保持できる。Serverless ではコレクション単位で容量を自動調整する。インスタンス時間とストレージで課金される。',
 N'https://docs.aws.amazon.com/ja_jp/opensearch-service/latest/developerguide/', N'amazon-opensearch-service', N'r6g.large.search', N'Hrs', 730),
(N'quicksight', N'AmazonQuickSight', N'Amazon QuickSight', N'analytics', N'Analytics',
 N'サーバーレスの BI ダッシュボードサービス。',
 N'SPICE と呼ぶインメモリエンジンに取り込んで高速に集計する。作成者と閲覧者で異なるライセンス体系を持ち、閲覧者はセッション課金も選べる。Amazon Q による自然言語での質問にも対応する。',
 N'https://docs.aws.amazon.com/ja_jp/quicksight/latest/user/', N'amazon-quicksight', NULL, N'User', 10),

/* === layer 4 : 統合 / AI / IoT === */
(N'api-gateway', N'AmazonApiGateway', N'Amazon API Gateway', N'integration', N'Networking-Content-Delivery',
 N'API の公開・認証・スロットリングを担う API ゲートウェイ。',
 N'REST API、HTTP API、WebSocket API の 3 種類がある。HTTP API は REST API より安価で低遅延、REST API は使用量プランや API キー、リクエスト検証など機能が豊富。Lambda オーソライザーや Cognito との統合、VPC リンクによるプライベート統合に対応する。リクエスト数で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/apigateway/latest/developerguide/', N'amazon-api-gateway', N'ApiGatewayRequest', N'Requests', 1000000),
(N'sqs', N'AWSQueueService', N'Amazon SQS', N'integration', N'Application-Integration',
 N'システム間を疎結合にするマネージドメッセージキュー。',
 N'標準キュー(高スループット・順序保証なし)と FIFO キュー(順序保証・重複排除)がある。可視性タイムアウト、デッドレターキュー、長いポーリングを備える。Lambda のイベント源としても使われる。リクエスト数で課金され、月 100 万リクエストの無償枠がある。',
 N'https://docs.aws.amazon.com/ja_jp/AWSSimpleQueueService/latest/SQSDeveloperGuide/', N'amazon-simple-queue-service', N'APN1-Requests-Tier1', N'Requests', 1000000),
(N'sns', N'AmazonSNS', N'Amazon SNS', N'integration', N'Application-Integration',
 N'Pub/Sub 型の通知配信サービス。',
 N'トピックに発行したメッセージを、SQS・Lambda・HTTP エンドポイント・メール・SMS・モバイルプッシュへ同時に配信する。FIFO トピック、メッセージフィルタリング、配信再試行ポリシーに対応する。発行数と配信数で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/sns/latest/dg/', N'amazon-simple-notification-service', N'APN1-Requests-Tier1', N'Requests', 1000000),
(N'eventbridge', N'AWSEvents', N'Amazon EventBridge', N'integration', N'Application-Integration',
 N'AWS・SaaS・自社アプリのイベントをルールで振り分けるイベントバス。',
 N'イベントパターンで一致したイベントをターゲット(Lambda・Step Functions・SQS など)へ送る。スケジュール実行(cron)、SaaS パートナーイベント、スキーマレジストリ、Pipes によるポイント間連携に対応する。カスタムイベントの発行数で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/eventbridge/latest/userguide/', N'amazon-eventbridge', NULL, N'64K-Chunks', 1000000),
(N'step-functions', N'AmazonStates', N'AWS Step Functions', N'integration', N'Application-Integration',
 N'複数のサービスをつなぐワークフローを状態遷移として定義する。',
 N'ASL(Amazon States Language)で状態機械を記述し、待機・分岐・並列・再試行・エラー処理を宣言的に組める。Standard ワークフローは長時間の処理と厳密な 1 回実行、Express ワークフローは高頻度・短時間の処理に向く。状態遷移数で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/step-functions/latest/dg/', N'aws-step-functions', NULL, N'StateTransitions', 100000),
(N'mq', N'AmazonMQ', N'Amazon MQ', N'integration', N'Application-Integration',
 N'ActiveMQ / RabbitMQ をマネージドで運用するメッセージブローカー。',
 N'JMS・AMQP・MQTT・STOMP などの標準プロトコルに対応するため、既存のメッセージング資産を書き換えずに移行できる。シングルインスタンスとアクティブ/スタンバイ構成を選べる。ブローカー時間とストレージで課金される。',
 N'https://docs.aws.amazon.com/ja_jp/amazon-mq/latest/developer-guide/', N'amazon-mq', NULL, N'Hrs', 730),
(N'appsync', N'AWSAppSync', N'AWS AppSync', N'integration', N'Application-Integration',
 N'GraphQL API をマネージドで提供する。',
 N'DynamoDB・Lambda・OpenSearch・HTTP をデータソースにできる。サブスクリプションによるリアルタイム更新と、オフライン時の同期に対応する。クエリ・ミューテーションの処理数とリアルタイム更新で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/appsync/latest/devguide/', N'aws-appsync', NULL, N'Requests', 1000000),
(N'sagemaker', N'AmazonSageMaker', N'Amazon SageMaker', N'ai', N'Artificial-Intelligence',
 N'機械学習モデルの構築・学習・デプロイを行う統合環境。',
 N'Studio によるノートブック開発、学習ジョブの分散実行、ハイパーパラメーター調整、モデルレジストリ、リアルタイム/サーバーレス/非同期の推論エンドポイントを提供する。Pipelines による MLOps、Clarify による偏りの検査、Model Monitor による推論の監視を備える。インスタンス時間で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/sagemaker/latest/dg/', N'amazon-sagemaker-ai', NULL, N'Hrs', 200),
(N'bedrock', N'AmazonBedrock', N'Amazon Bedrock', N'ai', N'Artificial-Intelligence',
 N'各社の基盤モデルを API で利用する生成 AI サービス。',
 N'Anthropic Claude、Amazon Nova、Meta Llama、Mistral などの基盤モデルを単一 API で呼び出せる。ナレッジベースによる RAG、エージェント、ガードレール、モデル評価、ファインチューニングに対応する。オンデマンドは入力/出力トークン単位、プロビジョンドスループットはモデルユニット時間で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/bedrock/latest/userguide/', N'amazon-bedrock', NULL, N'1K tokens', 10000),
(N'comprehend', N'comprehend', N'Amazon Comprehend', N'ai', N'Artificial-Intelligence',
 N'文章からエンティティ・感情・キーフレーズを抽出する自然言語処理。',
 N'言語判定、エンティティ抽出、キーフレーズ抽出、感情分析、構文解析、トピックモデリング、PII の検出に対応する。カスタム分類器やカスタムエンティティの学習もできる。処理した文字数(ユニット)で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/comprehend/latest/dg/', N'amazon-comprehend', NULL, N'Unit', 100000),
(N'rekognition', N'AmazonRekognition', N'Amazon Rekognition', N'ai', N'Artificial-Intelligence',
 N'画像と動画から物体・顔・テキストを検出する画像解析。',
 N'ラベル検出、顔の検出と比較、有名人認識、不適切コンテンツの検出、テキスト抽出、動画のセグメント検出に対応する。カスタムラベルで独自の物体も学習できる。処理した画像枚数・動画分数で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/rekognition/latest/dg/', N'amazon-rekognition', NULL, N'Images Processed', 100000),
(N'textract', N'AmazonTextract', N'Amazon Textract', N'ai', N'Artificial-Intelligence',
 N'帳票や文書から文字・表・フォームを構造化して取り出す。',
 N'単純な OCR にとどまらず、表の行と列、フォームのキーと値の対応を保ったまま抽出する。請求書・領収書・身分証明書に特化した API も持つ。処理したページ数で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/textract/latest/dg/', N'amazon-textract', NULL, N'Pages', 10000),
(N'iot-core', N'AWSIoT', N'AWS IoT Core', N'iot', N'Internet-of-Things',
 N'デバイスとクラウドを MQTT でつなぐ IoT ゲートウェイ。',
 N'デバイス証明書による相互 TLS 認証、デバイスシャドウによる状態同期、ルールエンジンによる他サービスへの転送、ジョブによる一括操作に対応する。接続時間、メッセージ数、ルール実行数で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/iot/latest/developerguide/', N'aws-iot-core', NULL, N'Messages', 1000000),
(N'iot-greengrass', N'AWSGreengrass', N'AWS IoT Greengrass', N'iot', N'Internet-of-Things',
 N'エッジ側でデータ処理と機械学習推論を行うためのランタイム。',
 N'クラウドと切り離された状態でも Lambda 関数やコンテナーを実行し、接続が戻った時点で同期する。コンポーネントとしてソフトウェアを配布・更新できる。デバイス数で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/greengrass/v2/developerguide/', N'aws-iot-greengrass', NULL, N'Devices', 100),

/* === layer 5 : ID / セキュリティ === */
(N'iam', N'AWSIdentityAccessManagement', N'AWS IAM', N'identity', N'Security-Identity',
 N'AWS リソースへのアクセス権限を管理する認証・認可の基盤。',
 N'ユーザー・グループ・ロール・ポリシーで権限を定義する。EC2 や Lambda にはインスタンスプロファイルや実行ロールを与え、アクセスキーを埋め込まずに済ませる。権限境界、サービスコントロールポリシー(SCP)、IAM Access Analyzer による過剰権限の検出を組み合わせて統制する。IAM 自体は無償のため、料金表には金額が載らない。',
 N'https://docs.aws.amazon.com/ja_jp/IAM/latest/UserGuide/', N'aws-identity-and-access-management', NULL, N'Month', 1),
(N'iam-identity-center', N'AWSIAMIdentityCenter', N'AWS IAM Identity Center', N'identity', N'Security-Identity',
 N'複数アカウントへのシングルサインオンと権限割り当てを一元化する。',
 N'外部 IdP(Entra ID・Okta など)や内蔵ディレクトリと連携し、許可セットを使って AWS アカウントへの権限を割り当てる。SAML 対応のアプリケーションへの SSO にも使える。無償で利用できる。',
 N'https://docs.aws.amazon.com/ja_jp/singlesignon/latest/userguide/', N'aws-iam-identity-center', NULL, N'Month', 1),
(N'cognito', N'AmazonCognito', N'Amazon Cognito', N'identity', N'Security-Identity',
 N'アプリの利用者向けにサインアップ・サインインを提供する CIAM。',
 N'ユーザープールで利用者を管理し、ID プールで一時的な AWS 認証情報を払い出す。ソーシャル ID(Google・Apple など)や SAML/OIDC の外部 IdP と連携でき、多要素認証やパスワードポリシーを設定できる。月間アクティブユーザー(MAU)で課金され、無償枠がある。',
 N'https://docs.aws.amazon.com/ja_jp/cognito/latest/developerguide/', N'amazon-cognito', NULL, N'CognitoUserPoolsMAU', 10000),
(N'directory-service', N'AWSDirectoryService', N'AWS Directory Service', N'identity', N'Security-Identity',
 N'マネージドな Microsoft Active Directory を提供する。',
 N'実際の Active Directory ドメインコントローラーを AWS が運用する。ドメイン参加、グループポリシー、LDAP、Kerberos に対応し、オンプレミスの AD と信頼関係を結べる。RDS for SQL Server や WorkSpaces、FSx for Windows の認証基盤として使われる。ディレクトリ時間で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/directoryservice/latest/admin-guide/', N'aws-directory-service', NULL, N'Hrs', 730),
(N'kms', N'awskms', N'AWS KMS', N'security', N'Security-Identity',
 N'暗号鍵を作成・管理し、各サービスの暗号化に使わせる鍵管理サービス。',
 N'AWS マネージドキーとカスタマーマネージドキー(CMK)があり、キーポリシーで利用者を制御する。自動ローテーション、CloudTrail による利用記録、外部キーストア(XKS)や CloudHSM との連携に対応する。S3・EBS・RDS など主要サービスの保管時暗号化の土台となる。鍵の月額と API 呼び出し数で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/kms/latest/developerguide/', N'aws-key-management-service', N'KMS-Requests', N'Requests', 100000),
(N'secrets-manager', N'AWSSecretsManager', N'AWS Secrets Manager', N'security', N'Security-Identity',
 N'接続文字列や API キーを保管し、自動ローテーションする。',
 N'RDS や Redshift の認証情報は Lambda による自動ローテーションに対応する。IAM とリソースポリシーでアクセスを制御し、KMS で暗号化される。アプリは SDK から都度取得するため、設定ファイルに秘密を書かずに済む。シークレット数と API 呼び出し数で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/secretsmanager/latest/userguide/', N'aws-secrets-manager', NULL, N'Secrets', 10),
(N'waf', N'awswaf', N'AWS WAF', N'security', N'Security-Identity',
 N'Web アプリケーションへの攻撃を遮断する Web アプリケーションファイアウォール。',
 N'CloudFront・ALB・API Gateway・AppSync に適用する。AWS マネージドルールグループ(SQL インジェクション、XSS、既知の不正入力など)と独自ルールを組み合わせ、レート制限や Bot Control、アカウント乗っ取り防止も設定できる。Web ACL 数、ルール数、リクエスト数で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/waf/latest/developerguide/', N'aws-waf', N'APN1-WebACLV2', N'Month', 1),
(N'shield', N'AWSShield', N'AWS Shield', N'security', N'Security-Identity',
 N'DDoS 攻撃からアプリケーションを保護する。',
 N'Shield Standard は追加費用なしで L3/L4 の一般的な攻撃を緩和する。Shield Advanced は L7 を含む高度な緩和、DDoS 対応チーム(SRT)への連絡、攻撃時のコスト保護を提供する。Advanced は月額固定とデータ転送で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/waf/latest/developerguide/shield-chapter.html', N'aws-shield', NULL, N'GB', 1000),
(N'guardduty', N'AmazonGuardDuty', N'Amazon GuardDuty', N'security', N'Security-Identity',
 N'ログを機械学習で分析し脅威を検知するマネージド脅威検出。',
 N'CloudTrail・VPC フローログ・DNS ログ・S3 データイベント・EKS 監査ログ・ランタイム監視を解析し、不審な挙動を検出する。エージェントの導入やログの有効化を個別に行う必要がない。解析したログ量で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/guardduty/latest/ug/', N'amazon-guardduty', NULL, N'GB', 100),
(N'certificate-manager', N'AWSCertificateManager', N'AWS Certificate Manager', N'security', N'Security-Identity',
 N'TLS 証明書の発行・更新を自動化する。',
 N'パブリック証明書は無償で発行され、自動更新される。CloudFront・ALB・API Gateway に直接適用できる。プライベート CA(AWS Private CA)を使うと社内向けの証明書も発行できる。パブリック証明書は無償、プライベート CA は月額で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/acm/latest/userguide/', N'aws-certificate-manager', NULL, N'CertificateAuthorities', 1),

/* === layer 6 : 管理 / ガバナンス / DevOps === */
(N'cloudwatch', N'AmazonCloudWatch', N'Amazon CloudWatch', N'management', N'Management-Tools',
 N'メトリクス・ログ・アラームを統合する AWS の監視基盤。',
 N'標準メトリクスは追加費用なしで収集され、カスタムメトリクス、CloudWatch Logs、Logs Insights によるクエリ、アラーム、ダッシュボード、Synthetics による外形監視、Container Insights / Lambda Insights を提供する。ログの取り込み量と保存量、カスタムメトリクス数、アラーム数で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/AmazonCloudWatch/latest/monitoring/', N'amazon-cloudwatch', N'APN1-DataProcessing-Bytes', N'GB', 100),
(N'cloudtrail', N'AWSCloudTrail', N'AWS CloudTrail', N'management', N'Management-Tools',
 N'AWS API の呼び出しを記録する監査証跡。',
 N'誰が・いつ・どのリソースに・何をしたかを記録する。管理イベントは 1 つ目の証跡が無償で、データイベント(S3 オブジェクト操作や Lambda 実行)は有償。CloudTrail Lake でイベントを長期保管し SQL で分析できる。証跡は S3 に保存し、CloudWatch Logs へ転送して検知に使う。',
 N'https://docs.aws.amazon.com/ja_jp/awscloudtrail/latest/userguide/', N'aws-cloudtrail', N'PaidEventsRecorded', N'Events', 1000000),
(N'config', N'AWSConfig', N'AWS Config', N'management', N'Management-Tools',
 N'リソース構成の変更を記録し、ルールへの準拠を評価する。',
 N'構成項目(Configuration Item)として変更履歴を残し、Config ルールで「暗号化されていない EBS がないか」といった準拠状況を継続的に評価する。適合パックで基準をまとめて適用し、修復アクションで自動是正もできる。記録した構成項目数とルール評価数で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/config/latest/developerguide/', N'aws-config', NULL, N'ConfigurationItemRecorded', 10000),
(N'systems-manager', N'AWSSystemsManager', N'AWS Systems Manager', N'management', N'Management-Tools',
 N'サーバーの運用操作をまとめて行う運用管理サービス。',
 N'Session Manager による踏み台不要のシェル接続、Patch Manager による一括パッチ適用、Run Command、Parameter Store による設定値の集中管理、インベントリ収集を提供する。多くの機能は無償で、Advanced パラメーターや一部機能が有償となる。',
 N'https://docs.aws.amazon.com/ja_jp/systems-manager/latest/userguide/', N'aws-systems-manager', NULL, N'Hours', 730),
(N'codebuild', N'CodeBuild', N'AWS CodeBuild', N'devops', N'Developer-Tools',
 N'ソースをビルドしてテストするマネージドビルドサービス。',
 N'buildspec.yml でビルド手順を定義し、必要なときだけビルド環境が起動する。Docker イメージのビルド、キャッシュ、VPC 内のリソースへの接続に対応する。ビルドに使ったコンピューティング時間(分)で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/codebuild/latest/userguide/', N'aws-codebuild', NULL, N'minutes', 1000),
(N'codepipeline', N'AWSCodePipeline', N'AWS CodePipeline', N'devops', N'Developer-Tools',
 N'ソース取得からデプロイまでを自動化する CI/CD パイプライン。',
 N'ステージとアクションを定義し、CodeBuild・CodeDeploy・CloudFormation・Lambda などをつなぐ。手動承認ステージを挟める。アクティブなパイプライン数で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/codepipeline/latest/userguide/', N'aws-codepipeline', NULL, N'pipelines', 1),
(N'cloudformation', N'AWSCloudFormation', N'AWS CloudFormation', N'devops', N'Management-Tools',
 N'インフラをテンプレートとして記述し、スタックとして管理する IaC。',
 N'YAML / JSON のテンプレートからリソースを一括作成・更新・削除する。変更セットで適用前に差分を確認でき、ドリフト検出で手動変更を検知する。StackSets で複数アカウント・複数リージョンへ展開できる。AWS リソースの操作は無償で、サードパーティ拡張のハンドラー操作が有償となる。',
 N'https://docs.aws.amazon.com/ja_jp/AWSCloudFormation/latest/UserGuide/', N'aws-cloudformation', NULL, N'Operations', 1000),
(N'dms', N'AWSDatabaseMigrationSvc', N'AWS DMS', N'hybrid', N'Databases',
 N'データベースを最小限の停止時間で AWS へ移行する。',
 N'Oracle・SQL Server・MySQL・PostgreSQL などの間で、全ロードと継続的な変更データ取り込み(CDC)を行う。Schema Conversion Tool と組み合わせると異種エンジン間の移行もできる。レプリケーションインスタンスの時間とストレージで課金される。',
 N'https://docs.aws.amazon.com/ja_jp/dms/latest/userguide/', N'aws-database-migration-service', NULL, N'Hrs', 730),
(N'outposts', N'AWSOutposts', N'AWS Outposts', N'hybrid', N'Compute',
 N'AWS のインフラをオンプレミスのデータセンターに設置する。',
 N'AWS が設計したラックまたはサーバーを自社の設備に置き、EC2・EBS・S3・RDS・EKS などを同じ API で使う。低遅延やデータ所在地の要件がある構成で採用される。3 年契約の前払い/月額で課金される。',
 N'https://docs.aws.amazon.com/ja_jp/outposts/latest/userguide/', N'aws-outposts-family', NULL, N'Hrs', 730),
(N'data-transfer', N'AWSDataTransfer', N'AWS データ転送', N'network', N'Networking-Content-Delivery',
 N'リージョン外・インターネットへのデータ転送にかかる費用。',
 N'インターネットへのアウトバウンド転送、リージョン間転送、アベイラビリティーゾーン間転送が課金対象となる。インバウンドは原則無償。CloudFront 経由の配信やエンドポイントの活用で費用を抑えられる。構成の規模が大きくなるほど無視できない割合を占めるため、独立した項目として見積もる。',
 N'https://aws.amazon.com/jp/ec2/pricing/on-demand/', N'amazon-virtual-private-cloud', NULL, N'GB', 1000);
GO

/* upsert into m_service (seed rows keep their curated Japanese text) */
MERGE dbo.m_service AS t
USING (
    SELECT s.*, c.category_id
    FROM #seed_service AS s
    INNER JOIN dbo.m_service_category AS c ON c.category_code = s.category_code
) AS src
ON t.service_code = src.service_code
WHEN MATCHED THEN UPDATE SET
    t.service_name    = src.service_name,
    t.display_name_ja = src.display_name_ja,
    t.category_id     = src.category_id,
    t.service_family  = src.service_family,
    t.summary         = src.summary,
    t.description     = src.description,
    t.doc_url         = src.doc_url,
    t.icon_key        = src.icon_key,
    t.default_sku     = src.default_sku,
    t.default_unit    = src.default_unit,
    t.default_monthly_units = src.default_monthly_units,
    t.is_seed         = 1,
    t.is_active       = 1,
    t.updated_at      = SYSDATETIME()
WHEN NOT MATCHED THEN INSERT
    (service_code, service_name, display_name_ja, category_id, service_family, summary, description,
     doc_url, icon_key, default_sku, default_unit, default_monthly_units, is_seed, is_active)
    VALUES
    (src.service_code, src.service_name, src.display_name_ja, src.category_id, src.service_family,
     src.summary, src.description, src.doc_url, src.icon_key, src.default_sku, src.default_unit,
     src.default_monthly_units, 1, 1);
GO

DROP TABLE #seed_service;
GO

DECLARE @cnt INT = (SELECT COUNT(*) FROM dbo.m_service);
PRINT N'seed completed : m_service = ' + CAST(@cnt AS NVARCHAR(10));
GO
