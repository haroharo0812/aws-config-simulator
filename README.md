# AWS 構築構成シミュレーション システム

AWS のサービス一覧・利用料を確認し、選んだ構成から公式アイコン入りの構成図を
自動生成して保存する Windows デスクトップアプリケーションです。

- **UI**: C# / .NET 10 / Windows Forms
- **DB**: SQL Server 2022 Express（Windows 認証）
- **外部データ**: AWS Price List Bulk API、AWS アーキテクチャアイコン（いずれも認証不要の公開データ）

すべてローカル環境だけで動作確認できます。インターネット接続は機能 (3)(4) の
更新時にだけ使い、取得済みのデータはすべて SQL Server に保持するのでオフラインでも利用できます。

> 同じ作りの Azure 版・Google Cloud 版が `../azure-config-simulator` と
> `../gcp-config-simulator` にあります。データベースも実行ファイルも別々なので、
> 3 つを同時に入れて使い分けられます。

---

## 対象機能

| # | 機能 | 実装箇所 |
|---|------|----------|
| ① | サービス名・機能概要・利用料の一覧表示 | `MainForm` / `ServiceRepository.GetCatalog` |
| ② | 行のダブルクリックで詳細表示 | `ServiceDetailForm` |
| ③ | 最新の利用料への更新 | `AwsCatalogUpdater` / `AwsPriceListClient` |
| ④ | 最新の公式アイコンのダウンロード | `AwsIconPackageClient` / `AwsIconPackageInstaller` |
| ⑤ | 選択した構成から構成図を自動作成 | `DiagramBuilder` / `SvgDiagramWriter` / `DiagramForm` |
| ⑥ | 構成図の保存（DB / PNG / SVG / EMF） | `ArchitectureRepository` / `DiagramRenderer` |
| ⑦ | ネットワーク疎通コストと経路の確認 | `NetworkPathSimulator` / `NetworkRepository` / `NetworkSimulatorForm` |

---

## 必要なもの

| 項目 | 内容 |
|------|------|
| OS | Windows 10 / 11 |
| .NET SDK | .NET 10 以降 |
| SQL Server | SQL Server 2022 Express 以降（既定インスタンス名 `.\SQLEXPRESS`） |
| コマンド | `sqlcmd`（SQL Server Client SDK に同梱） |
| ネットワーク | 機能 (3)(4) を使う場合のみ。`pricing.us-east-1.amazonaws.com`・`aws.amazon.com`・`d1.awsstatic.com` への HTTPS |

---

## セットアップ

### 1. データベースを作る

```bash
pwsh -File db/deploy.ps1
```

`AwsConfigSimDb` を作成し、17 分類・10 リージョン・**75 サービス**（日本語の機能概要つき）を投入します。

> `01_schema.sql` はテーブルを作り直すため、2 回目以降の実行では確認を求めます。
> 取得済みの価格・アイコン・保存済み構成を残したままマスターだけ更新する場合は
> `pwsh -File db/deploy.ps1 -SeedOnly` を使ってください。

接続先を変える場合:

```bash
pwsh -File db/deploy.ps1 -Server "localhost\SQLEXPRESS02" -Database "AwsConfigSimDb"
```

`AwsConfigSimDb` には機能 ⑦ 用のマスターも入ります
（Direct Connect のロケーション 5 件・デリバリーパートナー 14 社・接続方式 18 種・
デバイス種別 13 種・可否 234 件）。

すでに古い版で作った DB がある場合は、`db/03_migration_emf.sql` 以降の移行スクリプトを
順に流してください。`05_migration_price_type.sql` と `06_migration_price_precision.sql` は
利用料の表示に直接効くので、流し忘れると一覧の利用料が空欄または 0 になります。
`07_migration_network.sql` は機能 ⑦ のテーブルを足すもので、流したあとに
`pwsh -File db/deploy.ps1 -SeedOnly` でマスターを投入してください。

### 2. ビルドする

```bash
dotnet build AwsConfigSim.slnx
```

### 3. 接続文字列を確認する

`src/AwsConfigSim.App/appsettings.json`（発行後は `publish/appsettings.json`）を見ます。

```json
{
  "ConnectionString": "Server=.\\SQLEXPRESS;Database=AwsConfigSimDb;Integrated Security=true;TrustServerCertificate=true;",
  "WorkRoot": "",
  "DefaultRegion": "ap-northeast-1",
  "DefaultCurrency": "USD"
}
```

> `Server=.\SQLEXPRESS` の `\` は JSON では `\\` と 2 個書きます。1 個だと
> JSON として壊れ、ビルドは通るのに起動時だけ失敗します。
> `DefaultCurrency` は選べる通貨（AWS では `USD` のみ）の中から指定してください。
> どちらもテストで検査しています。

### 4. 起動する

```bash
dotnet run --project src/AwsConfigSim.App
```

デスクトップにショートカットを作る場合:

```bash
pwsh -File build/create-shortcut.ps1
```

Release 構成で `publish/` に発行し、アイコンを生成して
`AWS 構築構成シミュレーター.lnk` をデスクトップに置きます。
発行済みのものを使い回すなら `-NoPublish`、消すなら `-Remove` を付けます。

### 5. 最新データを取り込む（初回のみ）

アプリを起動して次の順に実行します。

1. `[データ] > [最新の公式アイコンを取得]` — 約 13MB の ZIP を取得し、305 件のアイコンを取り込みます（10 秒前後）
2. `[データ] > [最新の AWS 利用料に更新]` — 選択中リージョンの価格を取り込みます（30〜140 秒）

どちらも進捗ダイアログが出て、途中で中止できます。

---

## 使い方

### ① サービス一覧

起動すると全サービスが分類順に並びます。上部で次を切り替えられます。

- **リージョン** — 代表価格を引くリージョン（既定は東京 `ap-northeast-1`）
- **通貨** — AWS の公開価格は USD 建てのみなので `USD` だけです
- **分類** — エッジ / ネットワーク / コンピューティング / …
- **検索** — サービス名・機能概要・分類の部分一致
- **価格ありのみ** — 価格が取り込めているサービスだけを残します

「代表 SKU」「利用料 (単価)」「単位」「月額概算」に出る値は、そのサービスの
`default_unit`（既定の課金単位）に一致するメーターから選んだ 1 件です。
Route 53 のようにリクエスト単価が 0.0000002 USD のサービスもあるため、
単価は小さいほど桁数を増やして表示します。

### ② サービス詳細

行をダブルクリックすると詳細画面が開きます。

- 機能概要・説明・公式ドキュメントへのリンク
- そのリージョンで取り込んだ価格の一覧（従量課金を上に、単価の安い順）
- 機能概要・説明・既定 SKU・既定の課金単位・既定使用量の編集と保存

編集した内容は `m_service` に保存され、機能 (3) を実行しても
日本語の機能概要は上書きされません。

### ③ 最新の AWS 利用料に更新

AWS Price List Bulk API から、選択中リージョンとグローバル課金分の価格を取り込みます。

- 認証は不要です
- サービス（offerCode）ごとに CSV を読み、1 行 1 メーターで取り込みます
- EC2 の東京リージョンだけで 280MB を超えるため、1 サービスあたりの取り込み行数に
  上限（既定 20,000 行、設定 `MaxPriceRowsPerService`）を設けています
- CloudFront・Route 53・Shield・Global Accelerator のように課金がリージョンに
  紐づかないサービスは、リージョン別ファイルがほぼ空です。これらは自動で
  サービス全体のファイルに切り替えて読みます（64MB を超えるものは読みません）
- 既存のサービスは価格だけを更新し、日本語の機能概要は残します

東京リージョンでは 75 サービス中 70 件に価格が付きます。残る 5 件は次の理由で
価格を持たず、一覧では利用料が空欄になります（不具合ではありません）。

| サービス | 理由 |
|----------|------|
| AWS Batch / AWS Elastic Beanstalk | それ自体は無償で、起動した EC2 / Fargate 側で課金される |
| AWS IAM / AWS IAM Identity Center | 無償。Price List に offerCode が存在しない |
| Amazon Textract | 東京リージョンでの提供がなく、価格ファイルに該当行がない |

### ④ 最新の公式アイコンを取得

AWS が公開しているアーキテクチャアイコンの ZIP を取得し、展開して DB に取り込みます。

配布 URL にはファイルの内容ハッシュが入っていて推測できないため、
配布ページ（`https://aws.amazon.com/architecture/icons/`）を読んで
`architecture-icon-release/Icon-package` を含む `.zip` のリンクを拾います。
この手掛かり文字列は設定 `IconZipUrlPattern` で変えられます。

ZIP のうち `Architecture-Service-Icons*/Arch_<分類>/64/*.svg` だけを取り込みます
（64px の SVG がサービスアイコン本体。他のサイズや分類アイコン、リソースアイコンは除外）。
ファイル名から作った照合キーで `m_service.icon_key` と突き合わせ、自動で割り当てます。

### ⑤ 構成図の自動作成

一覧で行のチェックを入れ、`[この構成で構成図を作成]` を押します。

- 分類ごとの **段**（`layer_no`）にサービスを並べます
- 上の段から下の段へ接続線を引きます
- ID・セキュリティ / 運用管理のサービスは右側の「横断的サービス」枠にまとめます
- 各ノードに代表 SKU・既定使用量・月額概算を表示します

構成図画面では次ができます。

- ノードの数量（台数）を変えて月額概算を再計算
- 配置方式の切り替え（段組み / 格子）
- 構成名を付けて保存

### ⑥ 構成図の保存

- **データベース** — 構成名・リージョン・通貨・ノード・接続線・月額をまとめて保存し、
  `[構成] > [保存済みの構成を開く]` から読み戻せます
- **PNG** — 2 倍解像度のビットマップ
- **SVG** — 公式アイコンの SVG をそのまま埋め込んだベクター画像
- **EMF** — Word / Excel / PowerPoint に貼るための拡張メタファイル

#### Word / Excel の資料に貼る

構成図画面の `[クリップボードにコピー]` は、拡張メタファイル（`CF_ENHMETAFILE`）と
ビットマップ（`CF_DIB`）の両方をクリップボードに載せます。
Word・Excel・PowerPoint は拡張メタファイルを優先して受け取るため、
貼り付けた後に拡大しても文字や線がぼけません。

ファイルで渡す場合は `[名前を付けて保存]` で `.emf` を選びます。
Word の `[挿入] > [画像] > [このデバイス]` からそのまま挿入できます。

### ⑦ ネットワーク疎通コストと経路の確認

`[ネットワーク] > [(7) 疎通コストと経路の確認]`、またはツールバーの `[(7) ネットワーク経路]` で開きます。

接続元・接続方式・Direct Connect のロケーションとパートナーを選ぶと、次の 3 つが出ます。

| タブ | 内容 |
|------|------|
| 判定 | 到達できるか / 条件付きか / 到達できないか。理由と公式ドキュメントへのリンク付き |
| 経路 | 端末 → アクセス回線 → パートナー網 → DX ロケーション → AWS の区間ごとの遅延・帯域・暗号化 |
| 費用 | AWS 側と回線事業者側に分けた月額の内訳。AWS 側は SKU 名と単価まで出ます |

#### ① Direct Connect の接続経路（Equinix / Colt など）

日本の 5 ロケーションと 14 社のデリバリーパートナーを登録してあります。
AWS 公式のパートナー表の容量記号（`H` = 〜500 Mbps / `G` = 〜10 Gbps / `F` = 〜25 Gbps）を
そのまま持っているので、たとえば次の判定ができます。

| 組み合わせ | 判定 |
|------------|------|
| Equinix × Equinix TY2 × ホスト型 25 Gbps | 可（記号 F） |
| Colt × アット東京 CC1 × ホスト型 10 Gbps | 可（記号 G） |
| Colt × アット東京 CC1 × ホスト型 25 Gbps | **不可**（上限 10 Gbps を超える） |
| Colt × Telehouse Osaka 2 | **不可**（このロケーションに対応していない） |
| アルテリア × ホスト型 | **不可**（専用接続のみの対応） |

| ロケーション | 対応パートナー（抜粋） |
|--------------|------------------------|
| Equinix TY2（東京） | Equinix / Colt / NTT ドコモビジネス / KDDI / ソフトバンク / Megaport / BBIX / アルテリア / NTT 東日本 / TOKAI / NRI |
| アット東京 CC1（東京） | アット東京 / Colt / NTT ドコモビジネス / ソフトバンク / IIJ / Megaport / BBIX / アルテリア / TOKAI / NRI |
| NEC 印西（千葉） | NEC / SCSK / BBIX / TOKAI |
| Equinix OS1（大阪） | Equinix / Colt / NTT ドコモビジネス / KDDI / ソフトバンク / IIJ / Megaport / BBIX / アット東京 / TOKAI / NRI |
| Telehouse Osaka 2（大阪） | KDDI / TOKAI |

#### ② 疎通コストと経路の確認

AWS 側の費用は **Price List から取り込んだ実データ** を SKU 名で引きます。

| 方式 | 使う SKU |
|------|----------|
| 専用接続 | `APN1-<ロケーション>-PortUsage:{1G\|10G\|100G}` + `APN1-<ロケーション>-DataXfer-Out` |
| ホスト型接続 | `APN1-<ロケーション>-HCPortUsage:{50M〜10G}` + 同上 |
| Site-to-Site VPN | `APN1-VPN-Usage-Hours:ipsec.1` + `APN1-DataTransfer-Out-Bytes` |
| Client VPN | `APN1-ClientVPN-EndpointHours` + `APN1-ClientVPN-ConnectionHours` + `APN1-PublicIPv4:InUseAddress` |
| CloudFront | `JP-DataTransfer-Out-Bytes` + `JP-Requests-HTTPS-Proxy` |
| IoT Core | `APN1-Messages` + `APN1-ConnectionMinutes`（LoRaWAN は `APN1-LoRaWAN-Messages`） |
| VPC エンドポイント | `APN1-VpcEndpoint-Hours` + `APN1-VpcEndpoint-Bytes` |

回線事業者の費用（DX ロケーションまでのアクセス回線、パートナーの接続サービス料、
ラック代、モバイル回線など）は各社とも個別見積で公開定価がないため、**想定値** を持っています。
Verified Access も Price List API に offerCode が無いため、公開ページの単価を使った想定値です。
想定値の行には「想定値」列に ● が付き、根拠が画面下部に出ます。

経路の往復遅延も、AWS が公開していないため距離からの想定値です。

#### ③ 社外のタブレット（iPad など）からの利用

社外のインターネット回線から使う端末として、iPad（社給・BYOD）・Android タブレット・
スマートフォン・在宅 PC・モバイル PC を登録してあります。
公開情報で確認できた制約をそのまま判定に入れています。

| 接続方式 | iPad からの可否 | 根拠 |
|----------|-----------------|------|
| AWS Verified Access | **可** | VPN クライアントが不要でブラウザーだけで到達できる |
| WorkSpaces（PCoIP） | **可** | 公式 iPad クライアントは PCoIP 対応（iPadOS 8.0〜17.0） |
| WorkSpaces（DCV） | **不可** | iPad / Android のネイティブクライアントは DCV に非対応。Web アクセスに切り替える |
| AWS Client VPN | **条件付き** | AWS 提供クライアントは Windows / macOS / Linux 専用。モバイルは OpenVPN 互換クライアントが要る。**デバイスポスチャを有効にしたエンドポイントには接続できない**（AWS 提供クライアント 6.2.0 以降が必須のため） |
| AWS Client VPN（BYOD iPad） | **不可** | 証明書や構成ファイルを配って回収する統制が効かないため |
| Direct Connect | **不可** | 拠点と AWS をつなぐ仕組みで、社外の端末からは直接のれない |

速度と遅延の判定には AWS が明記しているしきい値を使っています。

- **PCoIP**: 100 ms 未満が推奨 / 100〜200 ms は影響あり / 200〜375 ms は品質低下 / **375 ms 超で切断**
- **DCV**: 250 ms 未満が推奨 / 250〜400 ms は品質低下
- 帯域: 480p 動画を見る利用者 1 人あたり 1 Mbps 以上。DCV で Web カメラを使うなら上り 1.7 Mbps 以上
- WorkSpaces は **VPC 内への VPN 経由では接続できず**、パブリック IP へのインターネット到達が必要

#### ④ IoT デバイスの接続方式

AWS IoT Core がデバイスエンドポイントで受け付ける方式を、ポートと認証方式まで登録してあります。

| 方式 | ポート | 認証 | Publish / Subscribe |
|------|--------|------|---------------------|
| MQTT over TLS | TCP 8883 | X.509 クライアント証明書 | 両方 |
| MQTT over TLS（ALPN） | TCP 443（`x-amzn-mqtt-ca`） | X.509 クライアント証明書 | 両方 |
| MQTT over WebSocket | TCP 443 | SigV4 / カスタム認証 | 両方 |
| HTTPS | TCP 8443、または TCP 443（`x-amzn-http-ca`） | X.509 / SigV4 / カスタム認証 | **送信のみ** |
| VPC エンドポイント経由 | TCP 8883 / 443 | X.509 クライアント証明書 | 両方（閉域） |
| IoT Core for LoRaWAN | ゲートウェイが LNS: WSS / CUPS: HTTPS | ゲートウェイ証明書 + DevEUI/AppKey | — |
| IoT Greengrass | ローカル MQTT → TCP 8883 | X.509 クライアント証明書 | 両方 |

判定に入れている制約（いずれも公式ドキュメントに記載があるもの）:

- メッセージは **最大 128 KB**。課金は **5 KB 単位** なので、12 KB のメッセージは 3 件分として数えます
- VPC エンドポイント経由では **MQTT のキープアライブが 230 秒に丸められ**、
  **1 エンドポイントあたり同時接続 10 万台** まで。プライベート DNS が自動で有効にならないため
  Route 53 のプライベートホストゾーンに別名レコードが要ります
- **AWS IoT Core for LoRaWAN は東京リージョンに対応**。一方
  **AWS IoT Core for Amazon Sidewalk は us-east-1 のみ** なので国内構成では選べません
- LoRaWAN センサーは IP を持たないため、MQTT で IoT Core に直接つなぐ構成は不可と判定します
- 台数 × 送信頻度 × メッセージサイズから必要な上り帯域を出し、
  デバイスの想定上り帯域を超えていれば警告します

#### 保存と書き出し

- `[このシナリオを保存]` で条件・経路・判定・費用を DB に保存し、`[保存済みシナリオ]` から読み戻せます
- `[CSV に書き出す]` で条件・経路・判定・費用を 1 本の CSV にまとめます（Excel 用に BOM 付き）

---

## 動作確認

### 単体テスト・結合テスト（212 件）

```bash
dotnet test tests/AwsConfigSim.Tests
```

| 範囲 | 件数の目安 | 内容 |
|------|-----------|------|
| リポジトリ | 40 | 一覧の絞り込み・代表価格の選び方・構成の保存と読み戻し |
| AWS API | 34 | CSV の読み出し・ページング・アイコン名の解析・価格ファイルの選択 |
| 構成図 | 30 | 配置・接続・費用計算・格子配置 |
| 描画 | 25 | SVG 生成・ID 衝突の回避・文字の折り返し |
| 基準通貨 | 18 | 表示通貨と基準通貨の併記 |
| ネットワーク (7) | 51 | 経路の組み立て・到達性の判定・パートナーの容量・RTT のしきい値・費用の算出 |
| 設定ファイル | 4 | `appsettings.json` の妥当性 |

SQL Server に接続できない環境では、DB を使うテストは理由を示して失敗します
（`ACS_TEST_SERVER` でサーバー名を変えられます）。
テスト用 DB は `AwsConfigSimDb_Test` を作って使い、終了時に削除します。

### 通し検証（Core の機能 ③④⑤⑥ を実際に実行）

```bash
dotnet run --project tools/AwsConfigSim.Verify -- <出力フォルダー> [icons] [prices] [app] [network]
```

引数を省略するとすべて実行します。実際に AWS へ接続してアイコンと価格を取得し、
構成図を作って PNG / SVG / EMF に書き出すところまで確認します。

### 画面確認（スクリーンショットの取得）

```bash
dotnet run --project tools/AwsConfigSim.UiSmoke -- build/screenshots
```

各画面を実際に表示して操作し、`build/screenshots/` に PNG を残します。
機能 (3)(4) は進捗ダイアログごと実行し、「完了する」「中断できる」「失敗を伝える」
「実行中に画面が固まらない」ことを測ります。

---

## プロジェクト構成

```
aws-config-simulator/
├── AwsConfigSim.slnx
├── db/
│   ├── 01_schema.sql                    テーブル・ビュー・索引
│   ├── 02_seed.sql                      分類・リージョン・75 サービス
│   ├── 03_migration_emf.sql             書き出し形式に EMF を追加
│   ├── 04_migration_base_currency.sql   基準通貨の併記
│   ├── 02b_seed_network.sql             DX ロケーション・パートナー・接続方式・デバイス
│   ├── 02c_seed_network_support.sql     デバイス × 接続方式の可否、回線費用の想定値
│   ├── 05_migration_price_type.sql      price_type を OnDemand に
│   ├── 06_migration_price_precision.sql 単価の桁を 28,12 に
│   ├── 07_migration_network.sql         機能 (7) のテーブル
│   └── deploy.ps1
├── src/
│   ├── AwsConfigSim.Core/
│   │   ├── AwsApi/      Price List API・アイコン ZIP の取得と取り込み
│   │   ├── Data/        リポジトリ
│   │   ├── Diagram/     構成図の組み立て
│   │   ├── Network/     経路の組み立て・到達性の判定・費用の算出
│   │   ├── Models/      モデル
│   │   └── Rendering/   SVG / PNG / EMF の生成
│   └── AwsConfigSim.App/
│       ├── Forms/       画面
│       └── appsettings.json
├── tests/AwsConfigSim.Tests/
├── tools/
│   ├── AwsConfigSim.Verify/    通し検証
│   └── AwsConfigSim.UiSmoke/   画面確認
├── build/
│   ├── make-icon.ps1           アプリのアイコン生成
│   ├── create-shortcut.ps1     発行とショートカット作成
│   └── screenshots/            画面確認の出力
└── docs/設計書.md
```

---

## 利用料の扱いについて

一覧と構成図に表示される金額は、**AWS Price List Bulk API が返す公開単価をもとにした概算**です。

```
月額概算 = 代表メーターの単価 × m_service.default_monthly_units × ノードの数量
```

`default_monthly_units` はサービスごとの既定使用量です（例: 時間課金なら 730 時間、
ストレージなら 1,000GB）。詳細画面から変更できます。

次のものは含みません。

- リザーブドインスタンス・Savings Plans・Spot の割引
- 無料利用枠、ボリュームディスカウント、段階課金の 2 段目以降
- リージョン間・インターネットへのデータ転送（`AWS データ転送` を明示的に選んだ場合を除く）
- 課金単位が複数あるサービスの 2 つ目以降のメーター
  （例: RDS はインスタンス時間のみで、ストレージと I/O は含みません）
- Enterprise Discount Program などの個別契約による割引

見積もりの根拠として使う場合は、[AWS Pricing Calculator](https://calculator.aws/)
で再計算してください。

### 代表メーターの選び方

1 つのサービスに数千のメーターがあるため、次の順で 1 件を選びます。

1. `m_service.default_unit` と課金単位が一致するもの
2. 選択中リージョンのもの（グローバル課金より優先）
3. `m_service.default_sku` に一致するもの（末尾一致も可）
4. 単価が 0 より大きいもの
5. その中で最も安いもの

`default_sku` は 27 サービスに実データで確かめた値を入れてあります
（例: EC2 は `t3.medium`、RDS は `db.t3.medium`、S3 は `APN1-TimedStorage-ByteHrs`）。
`APN1-` が付くものは東京リージョン固有の値なので、別のリージョンでは 1・2・4・5 の
条件だけで選ばれます。

---

## 出典

| データ | URL |
|--------|-----|
| AWS Price List Bulk API | <https://docs.aws.amazon.com/awsaccountbilling/latest/aboutv2/price-changes.html> |
| AWS アーキテクチャアイコン | <https://aws.amazon.com/architecture/icons/> |
| AWS Direct Connect ロケーション | <https://aws.amazon.com/jp/directconnect/locations/> |
| AWS Direct Connect パートナー | <https://aws.amazon.com/jp/directconnect/partners/> |
| AWS Direct Connect 料金 | <https://aws.amazon.com/directconnect/pricing/> |
| AWS Client VPN | <https://docs.aws.amazon.com/vpn/latest/clientvpn-admin/what-is.html> |
| AWS Site-to-Site VPN トンネル | <https://docs.aws.amazon.com/vpn/latest/s2svpn/VPNTunnels.html> |
| AWS Verified Access | <https://docs.aws.amazon.com/verified-access/latest/ug/what-is-verified-access.html> |
| WorkSpaces クライアントのネットワーク要件 | <https://docs.aws.amazon.com/workspaces/latest/adminguide/workspaces-network-requirements.html> |
| WorkSpaces iPad クライアント | <https://docs.aws.amazon.com/workspaces/latest/userguide/amazon-workspaces-ipad-client.html> |
| AWS IoT Core デバイス通信プロトコル | <https://docs.aws.amazon.com/iot/latest/developerguide/protocols.html> |
| AWS IoT Core の VPC エンドポイント | <https://docs.aws.amazon.com/iot/latest/developerguide/IoTCore-VPC.html> |
| AWS IoT Core for LoRaWAN のエンドポイント | <https://docs.aws.amazon.com/general/latest/gr/iot-lorawan.html> |

公式アイコンは AWS の利用条件に従ってアーキテクチャ図の中でのみ使用しています。
アプリ自身のアイコンには使わず、`build/make-icon.ps1` で描いた図柄を使っています。
