# Squirrel Notifier

<img src="assets/squirrel-notifier.png" width="128" alt="Squirrel Notifier" />

[![CI](https://github.com/scottlz0310/squirrel-notifier/actions/workflows/ci.yml/badge.svg)](https://github.com/scottlz0310/squirrel-notifier/actions/workflows/ci.yml)
[![Release](https://github.com/scottlz0310/squirrel-notifier/actions/workflows/publish-release.yml/badge.svg)](https://github.com/scottlz0310/squirrel-notifier/actions/workflows/publish-release.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://opensource.org/licenses/MIT)
[![codecov](https://codecov.io/gh/scottlz0310/squirrel-notifier/branch/main/graph/badge.svg)](https://codecov.io/gh/scottlz0310/squirrel-notifier)

Squirrel Notifierは、mcp-gateway を経由して MCP resource update（レビュー更新イベントなど）を監視し、更新があった場合に通知を行う常駐型軽量アプリケーションです。最新版は[リリースページ](https://github.com/scottlz0310/squirrel-notifier/releases/latest)で公開しています。

## 機能

- mcp-gateway を経由したレビュー更新イベントの監視（resource-bridge-cliを使用）
- 更新時のトレイポップアップ通知
- レビューエージェントの起動（claude / codex / agy / copilot の[プリセット](docs/launcher-agent-presets.md)、または自由に編集したコマンド）と、[レビューの自動開始](docs/review-cycle-automation.md)
- PR の URL からのレビューの手動登録
- レートリミットの表示と、危険水域で新規起動を止める [Auto-Pause](docs/auto-pause.md)
- エージェントの実行状況を表示する[ライブログウィンドウ](docs/live-log-window.md)
- アプリの更新の確認（`.appinstaller` から導入した MSIX 版は、[アプリ内で適用](docs/msix.md#更新の適用)）
- ログファイルへの記録
- システムトレイ常駐

## 前提ツール

Squirrel Notifier の購読機能は、以下の外部ツールと連携して動作します。

### resource-bridge-cli

MCP リソースの購読・イベント受信を担う外部 CLI ツールです。Squirrel Notifier には同梱されていないため、**別途インストールが必要**です。

- **リポジトリ**: [scottlz0310/mcp-resource-subscriber](https://github.com/scottlz0310/mcp-resource-subscriber)
- **インストール**: `pnpm add --global resource-bridge-cli` で追加し、`resource-bridge-cli --version` を確認してください。必要な Node.js の版は、[npm のパッケージ](https://www.npmjs.com/package/resource-bridge-cli)の指定に従います。一部の機能には新しい版が必要です（例: [回復失敗時の通知](docs/launcher-agent-presets.md#回復失敗時の通知)）。CLI は MCP サーバーとして登録せず、Squirrel Notifier が子プロセスとして起動します。

インストール後、アプリの「Settings」→「Command Path」にコマンド名（PATH に通っていれば `resource-bridge-cli`）またはフルパスを設定してください。

旧名の `mcp-resource-subscriber` から移行する場合、保存済みの Command Path は自動では変わりません。新しいコマンド名かフルパスを設定してください。認証キャッシュは、旧名の保存先を引き続き使います。

### GitHub CLI（gh）

PR 状態の確認とマージ・クローズ済みレビューイベントの自動片付けに使います。アプリを起動するユーザーで `gh auth login` を済ませ、`gh` を PATH に配置してください。private repository は、そのユーザーが参照できるものだけ照会できます。
`gh` が使えない・認証や状態取得に失敗した場合はイベントを保持し、Recent activity に原因を記録します。巡回予算は初期5回・毎時25回補充を維持します。

### mcp-gateway

MCP リソースイベントを配信するゲートウェイサーバーです。squirrel-notifier と同じ [reviewers forest](https://github.com/scottlz0310) エコシステムを構成する別プロセスとして、別途起動が必要です。

- アプリの「Settings」→「Gateway URL」に、MCP のルートまで含めたエンドポイントを設定してください。既定値は Mcp-Docker の既定構成に合わせた `http://127.0.0.1:8080/mcp/thread-owl` です。HTTPS で公開している場合や、ホスト、ポート、ルートが違う場合は書き換えてください。「コンテナから自動設定」を使うと、名前に `mcp-gateway` を含むコンテナの公開ポート（`docker ps` で取得）から、この PC のループバックで届く接続先を選べます。ほかのアドレスだけに公開されている場合は対象外のため、HTTPS の接続先を入力してください。ルートは検出せず、入力欄に `/mcp/thread-owl` が初期表示されるため、別のルートを使う構成では実際のルートに書き換えてください
- 「Resource URIs」には監視対象のリソース URI を 1 行に 1 件設定してください（例: `queue://review/queue`）

## WinUI3版

### 必要環境

- Windows 11 24H2 (10.0.26100) 以降を推奨
- .NET SDK（版は [global.json](global.json) を参照）
- Visual Studio 2026 (WinUI3ワークロード含む)
- Windows App SDK（NuGet で復元します。版は [Directory.Packages.props](winui3/Directory.Packages.props) を参照）

### ビルド方法

#### Visual Studioから
1. `winui3/SquirrelNotifier.WinUI3.sln` をVisual Studioで開く
2. 構成を `Release` / `x64` に設定
3. ビルド → ソリューションのビルド (`Ctrl+Shift+B`)

#### コマンドラインから
```powershell
# .NET SDK（global.jsonに一致するバージョン）を使用
dotnet build winui3\SquirrelNotifier.WinUI3.sln -c Release -p:Platform=x64
```

### インストール（自動起動設定）

#### 配布物

リリースページ（例: https://github.com/scottlz0310/squirrel-notifier/releases/latest ）で、x64 向けの **MSI インストーラー**（`SquirrelNotifier-Setup-<version>-x64.msi`）を公開しています。ダブルクリックでインストールできます。

- 現在のユーザー向けに `%LocalAppData%\Programs\SquirrelNotifier` へインストールし、スタートメニューにショートカットを作成します。
- 新規インストール時に、ログオン時の自動起動タスクを登録します。環境によっては登録されない場合があります。その場合は、アプリの設定画面の「自動起動」で有効にします。

> **制限:** Windows の Smart App Control がオンのマシンでは、MSI 版も MSIX 版も起動が止められることがあります（[詳細](docs/msix.md#制限-smart-app-control)）。

#### MSIX 版

リリースには、署名した MSIX（`SquirrelNotifier-<version>-x64.msix`）と、導入と更新に使う `.appinstaller` も添付します。署名は自己署名のため、利用する各マシンで公開証明書の信頼登録が必要です。MSI 版とは併用できません。

管理者ではない PowerShell で次の 1 行を実行すると、信頼登録と導入を行います。管理者の確認は、証明書が未登録の場合だけ表示されます（`install.ps1` は v0.27.1 より後のリリースに添付します）。

```powershell
iex ([Text.Encoding]::UTF8.GetString((iwr -UseBasicParsing https://github.com/scottlz0310/squirrel-notifier/releases/latest/download/install.ps1).Content).TrimStart([char]0xFEFF))
```

内容を確認してから実行する方法と手動の手順は [MSIX パッケージ](docs/msix.md#導入)、MSI 版との間の乗り換えは[乗り換え](docs/msix.md#乗り換え)を参照してください。

#### アンインストール

MSI 版は、Windows の「設定 > アプリ > インストールされているアプリ」で Squirrel Notifier をアンインストールします。自動起動タスクも削除します。

MSIX 版は、管理者ではない PowerShell で次の 1 行を実行すると、アプリの削除と信頼登録の解除を行います。この PC のほかの利用者が MSIX 版を使っている場合は、信頼登録を残します（`uninstall.ps1` は v0.28.0 より後のリリースに添付します）。詳しくは [MSIX パッケージ](docs/msix.md#アンインストール)を参照してください。

```powershell
iex ([Text.Encoding]::UTF8.GetString((iwr -UseBasicParsing https://github.com/scottlz0310/squirrel-notifier/releases/latest/download/uninstall.ps1).Content).TrimStart([char]0xFEFF))
```

設定とログは `%LocalAppData%\SquirrelNotifier` にあり、どちらの版のアンインストールでも削除しません。不要な場合は手動で削除します。

#### 以前のセットアップ Zip を使っている場合

セットアップ Zip の配布は終了しました。MSI へ乗り換えるには、次の順で操作します。設定は引き継がれます。

1. アプリを終了します。
2. Zip を展開したフォルダで `uninstall.cmd -KeepSettings` を実行し、自動起動タスクを解除します。
3. `create-shortcuts.cmd` でショートカットを作った場合は、展開先を指す `Squirrel Notifier.lnk` を削除します。場所はスタートメニュー（`%AppData%\Microsoft\Windows\Start Menu\Programs` の直下）と、`-Desktop` を指定した場合のデスクトップです。
4. 展開したフォルダを削除して、MSI をインストールします。以降は、MSI が作るスタートメニューの「Squirrel Notifier」フォルダの項目から起動します。

### 手動起動

```powershell
# Release ビルドの実行ファイルを探す（出力先のフォルダ名は対象フレームワークで変わる）
$exe = Get-ChildItem winui3\SquirrelNotifier.WinUI3\bin\x64\Release -Recurse -Filter SquirrelNotifier.WinUI3.exe |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 1

# ビルド後の実行ファイルを起動
& $exe.FullName

# トレイに最小化して起動
& $exe.FullName --tray
```

または、Visual Studioから `F5` でデバッグ実行できます。

#### 通知方式

レビューイベントは、トレイアイコン付近のボタン付きポップアップで通知します。「PRを開く」「レビューする」「アプリを開く」をその場で実行でき、Windows App SDK の `AppNotificationManager` には依存しません。複数のイベントを受信した場合、ポップアップには最新のイベントを表示し、直近20件はメイン画面のイベント一覧から操作できます。

レートリミット解除や接続エラーなど、操作ボタンを必要としない通知はシステムトレイの標準通知として表示します。

### 設定

アプリケーションを起動後、「Settings」セクションから以下の設定が可能です。

購読:

- **Command Path**: resource-bridge-cli の絶対パス（またはPATH内のコマンド名）
- **Arguments**: 必要な固定引数（スペース区切り）
- **Gateway URL**: mcp-gateway の MCP エンドポイント URL。「コンテナから自動設定」と「ログイン」のボタンがあります
- **Resource URIs**: 監視対象の MCP リソース URI（1行に1件。例: `queue://review/queue`）。「URI を追加」は既知の候補から、「MCP から取得」は Gateway から取得した一覧から追加します
- **Timeout (ms)**: タイムアウトミリ秒（1〜300,000 ms）

レビューエージェント（詳細は[実行エージェントのプリセット](docs/launcher-agent-presets.md)）:

- **Reviewer Preset / Reviewed Preset**: 起動するエージェントのプリセット。選ぶとコマンドと引数が既定値で上書きされます
- **Reviewer Path / Args / Resume Args**、**Reviewed Path / Args / Resume Args**: 起動するコマンド、引数、resume 用の引数。自由に編集できます
- **Checkout Mappings**: reviewed 側の「レビューに対応」で使う checkout を `owner/repo=C:\src\repo` 形式で1行に1件指定
- **Launcher Timeout**: エージェントの実行時間の上限（ms）
- **前回セッションを引き継ぐ（resume）**: 保存済みのセッションを再開するか（既定は無効）
- **レビュー自動開始**: review event を受信した時点で reviewer 側エージェントを自動起動するか（既定は無効）
- **「レビューに対応」の表示**: Recent review events の行に reviewed 側の起動ボタンを出すか（既定は非表示）

ライブログ:

- **ライブログ自動クローズ**: 成功した実行のウィンドウを自動で閉じるか（既定は有効）
- **ライブログ最前面の初期状態**: 新しく開くライブログウィンドウのピン留めを初期状態で有効にするか（既定は無効）。各ウィンドウのピン留めボタンで個別に切り替えられます。
- ライブログの「起動設定」にモデル・effortと取得元を表示します。取得経路・適用範囲は [起動設定表示](docs/launch-settings-display.md) を参照してください。

アプリ:

- **自動起動**: ログオン時にトレイへ常駐するか。「自動起動の状態」に現在の状態を表示します。MSI 版では、状態に応じて「修復」で登録し直せます
- **reviewer 作業領域**: 「すべて削除」で、reviewer が PR ごとに作る clone と一時ファイルを削除します（実行中の PR は残します）

「レビュー自動開始」を有効にすると、`opened` / `synchronized` / `re-review-requested` のイベント受信時に「レビューする」を押したのと同じ経路でエージェントが起動します。無人で起動するため、[Auto-Pause](docs/auto-pause.md) が Paused のときは自動起動せず、理由をメイン画面の「Recent activity」に記録します（Auto-Pause の強行確認ダイアログは自動起動では表示しません）。自動起動を見送ったイベントはイベント一覧に残るため、「レビューする」から手動で起動できます。

サイクル全体の運用手順は [docs/review-cycle-automation.md](docs/review-cycle-automation.md) にまとめています。

別のレビューの実行中、起動処理中（Auto-Pause の強行確認ダイアログの表示中など）、または Auto-Pause が Paused のときに届いたイベントは保留し、実行が終わった時点、起動処理がレビューを起動せずに終わった時点、または Auto-Pause の解除を確認した時点で、受信順に 1 件ずつ自動起動を再評価します。同じ PR のイベントは 1 件にまとめ、新しいほうの reason で起動します。再評価でも自動起動の設定・Auto-Pause・PR の状態（マージ・クローズ済みなら起動しない）を確認し、イベント一覧から削除されたイベントは起動しません。保留と再評価の結果は「Recent activity」に記録し、保留したことはトレイ通知にも「レビューを保留中（理由）」として表示します。前の実行のライブログウィンドウが開いている間に起動したレビューは、そのウィンドウが閉じた後にウィンドウを表示します。保留はアプリの再起動で失われますが、イベントは一覧に残るため手動で起動できます。

Auto-Pause の解除は fresh なレートリミット snapshot でしか確認できないため、保留中はレートリミットのリセット時刻を過ぎた時点で再評価し、そこで解除を確認できない場合は 15 分ごとに再評価します。レートリミット欄の「更新」やレビューの終了で解除を確認できた場合は、その時点で再評価します。待機中の実装側エージェントへ保留を伝える経路は持たないため、待機が `--timeout-ms` に達した場合は「Recent activity」で理由を確認してください。

自動起動の前には、PR の required checks が確定するまで（暫定の処置です）最長 12 分待ちます。GitHub CLI（`gh`）で 30 秒ごとに確認し、確定・失敗・上限のいずれかで起動します。`gh` が使えない場合は待たずに起動します。手動の「レビューする」は待ちません。詳細は [docs/review-cycle-automation.md](docs/review-cycle-automation.md#ci-の確定待ち暫定) を参照してください。

「レビューに対応」は既定で非表示です。レビュー指摘への対応は、その PR を実装した CLI エージェントが同じセッションで引き受けるほうが、設計意図や棄却案をコンテキストに残したまま対応でき、リポジトリとスレッドの再調査も要らないためです（実装側は PR 作成・更新後にレビュー完了を待機します）。このボタンは reviewed 側をコールドスタートするので、その CLI を使えない場面の退避手段と位置づけています。設定で表示に切り替えると従来どおり起動・コマンドコピーができ、切り替えは再起動なしで反映されます。reviewed launcher スロットの設定欄は表示状態に関わらず常に編集できます。

launcher の作業ディレクトリはロールごとに固定されます。「レビューする」（reviewer）は `%LocalAppData%\SquirrelNotifier\launcher-workspace\reviewer` から起動し、対象 checkout を直接操作しません。「レビューに対応」（reviewed）は Checkout Mappings に登録した Git checkout から起動します。mapping が未設定、存在しない、Git checkout ではない、または Windows／Program Files／アプリのインストール先を指す場合は、プロセスを起動せずエラーにします。タスクスケジューラーやアプリの起動元ディレクトリには依存しません。

起動時の実効作業ディレクトリ、解決済み実行ファイル、実行形式、終了コードは `winui3.log` に記録されます。非ゼロ終了時は stderr の先頭3行（最大500文字）も、ANSI 制御文字の除去と既知の機密値マスキング後に記録されます。

コマンドは PATH / PATHEXT で解決されるため、npm / pnpm 経由でインストールされた `.cmd` シム（例: `codex.cmd`）もコマンド名だけで指定できます。`.cmd` / `.bat` は `cmd.exe` 経由で安全にラップして起動します（詳細は [docs/launcher-agent-presets.md](docs/launcher-agent-presets.md) の「コマンド解決と Windows shim の起動規約」参照）。

設定は `%LocalAppData%\SquirrelNotifier\settings.json` に保存されます。
なお、認証トークンなどの機密情報は設定ファイルには保存せず、環境変数 `MCP_PROBE_AUTH_TOKEN` から子プロセスへ渡されます。

### 初回認証（mcp-gateway ログイン）

mcp-gateway が認証を要求する構成では、初回起動時に一度だけ device flow ログインが必要です。ログインが未実施のままだと、通知の購読やレビュー登録が認証エラー（HTTP 401 / `AUTH_LOGIN_REQUIRED` 等）で失敗します。

認証処理そのものは resource-bridge-cli が担当し、取得したトークンは `%LOCALAPPDATA%\mcp-resource-subscriber\tokens.db` にキャッシュされます。Squirrel Notifier はこの CLI を安全に起動する導線・状態表示・ブラウザ導線・認証後の再購読のみを担い、トークンの取得・保存・更新は行いません。

#### アプリ内から認証する（推奨）

1. 「Settings」→「Gateway URL」に mcp-gateway のエンドポイントを設定します。
2. Gateway URL 欄の右の「ログイン」ボタン、または認証エラー時に表示される「mcp-gateway にログイン」ボタンを押します。
3. 既定ブラウザで承認ページが開きます。ダイアログに表示される**認証コード**を入力して承認してください。
   - ブラウザが自動で開けなかった場合でも、ダイアログの**承認 URL** と**認証コード**をコピーして手動で承認できます。
4. 承認が完了するとキャッシュにトークンが保存され、購読が停止中／エラーだった場合は自動で再購読を開始します。

ログインの進行状況（進行中・成功・失敗・キャンセル・タイムアウト）はダイアログで区別して表示されます。アクセストークン等の機密情報は設定・ログ・プロセス引数に出力されません。

#### CLI から認証する

アプリを使わず、ターミナルから直接ログインすることもできます。

```powershell
resource-bridge-cli --login --url <Gateway URL>
```

表示された `verification-uri`（または `verification-uri-complete`）をブラウザで開き、`user-code` で承認します。

#### トークンの優先順位

環境変数 `MCP_PROBE_AUTH_TOKEN`（または `--auth-token`）を明示指定した場合は、`--login` のキャッシュより**常に優先**されます。明示トークンが無効なために認証エラーになる場合は、再ログインでは解消しないため、環境変数側の値を確認してください。

#### gateway 再構築後などの再ログイン

mcp-gateway の再構築や DCR ストアのリセット後は、キャッシュ済みのクライアント登録が無効になることがあります。その場合はキャッシュを削除してから再ログインしてください。

```powershell
resource-bridge-cli --logout --url <Gateway URL>
resource-bridge-cli --login  --url <Gateway URL>
```

#### 認証後の再購読

アプリ内ログインで成功した場合、購読が停止中／エラーであれば自動で再購読します。CLI でログインした場合や購読を手動で止めていた場合は、メイン画面下部の「購読を開始」で購読を開始してください。

## 開発

### 開発環境のセットアップ

初回のみ、開発環境をセットアップしてください:

```powershell
# Lefthook GitフックとNuGetパッケージをセットアップ
.\scripts\setup-dev.ps1
```

このスクリプトは以下を実行します:
- Lefthook Gitフックの設定（コミット時・プッシュ時のチェック）
- NuGetパッケージの復元

事前に PowerShell 7（`pwsh`）と [Lefthook](https://github.com/evilmartians/lefthook)（例: `winget install evilmartians.lefthook`）をインストールしてください。Lefthook がない場合、スクリプトは停止します。

### Lefthook Gitフック

Lefthook により、以下のチェックが自動実行されます（詳細は [フックの説明](scripts/hooks/README.md) と [lefthook.yml](lefthook.yml)）:

**コミット時**:
- ステージしたファイルの検査（秘密鍵、コンフリクトマーカー、改行コード、ファイルサイズなど）
- コードフォーマットチェック（dotnet format）
- ビルドチェック（警告をエラー扱い）
- code-behind（`*.xaml.cs`）の行数チェック

**プッシュ時**:
- ユニットテスト実行
- コードカバレッジチェック（80%必須）

フックを一時的にスキップする場合:
```powershell
git commit --no-verify
git push --no-verify
```

### テストの実行

```powershell
dotnet test winui3/SquirrelNotifier.WinUI3.sln
```

### Windows 統合 E2E

Windows 配布物、外部 CLI、gateway、認証、通知、WinUI を跨ぐ統合 E2E は、
GitHub-hosted runner の headless E2E（[設計](docs/windows-integration-e2e.md)、
[実行方法](tests/e2e/README.md)）で検証します。実デスクトップの確認は、リリース前に
AI エージェントが[ランブック](tests/e2e/agent-runbooks/README.md)に沿って行い、
リリース準備 PR で結果を検証します。

配布物を除く headless E2E は、次のコマンドで実行します。実際のエージェント CLI、GitHub、
gateway、認証、WinUI は使用しません。

    pwsh -File .\tests\e2e\scripts\Invoke-E2E.ps1 -Phase Headless -ExcludeScenario distribution-install

配布物 E2E は、次のコマンドで実行します。

    pwsh -File .\tests\e2e\scripts\Invoke-E2E.ps1 -Phase Headless -Scenario distribution-install

> **注意:** 配布物 E2E は、**実行した PC にアプリを導入して起動し、削除します**。MSI の導入・
> 更新・削除と、使い捨ての証明書で署名した MSIX の導入・起動・削除を確認します。管理者権限が
> 必要で、タイムスタンプの取得に外部サーバーへ接続します。既存のインストール、アプリのデータ、
> 実行中のプロセスがある環境では失敗します。`-Scenario` も `-ExcludeScenario` も指定しないと、
> 配布物 E2E を含む全 scenario を実行します。条件の詳細は
> [E2E の説明](tests/e2e/README.md) を参照してください。

### コード品質

プロジェクトには厳格な品質基準が設定されています:

#### 静的解析
- **StyleCop.Analyzers**: コードスタイルのチェック
- **Roslynator.Analyzers**: コード品質の分析
- **Microsoft.CodeAnalysis.NetAnalyzers**: .NET公式アナライザー
- **SecurityCodeScan**: セキュリティ脆弱性のスキャン
- **CodeQL**: GitHubセキュリティスキャン
- **TreatWarningsAsErrors**: すべての警告をエラーとして扱う

#### コードカバレッジ
- **目標カバレッジ**: 80%（行、分岐、メソッド）
- **Codecov統合**: PRごとにカバレッジレポート生成
- **自動生成コードを除外**: `*.g.cs`, `*.xaml.cs`

#### コードフォーマット
- **.editorconfig**: C#コーディング規約を強制
- **dotnet format**: CI時に自動フォーマットチェック

```powershell
# コードフォーマットの実行
dotnet format winui3/SquirrelNotifier.WinUI3.sln
```

## CI/CD

GitHub Actionsを使用した自動ビルド・テスト・リリースを実装しています:

- **CI**（[ci.yml](.github/workflows/ci.yml)）: `main` / `develop` への push と PR、手動実行
  - ビルド（Release構成、警告をエラー扱い。SecurityCodeScan などのアナライザーを含む）
  - MSIX の生成と、MSI の MajorUpgrade の検証
  - ユニットテスト（80%カバレッジ必須）と Codecov への送信
  - headless E2E と配布物 E2E
  - Lint（dotnet format、code-behind の行数チェック）
- **CodeQL**（[codeql.yml](.github/workflows/codeql.yml)）: `main` / `develop` への push と PR、週次、手動実行。C#（実ビルド）とワークフローの定義を解析する。CodeQL の既定セットアップは使わない
- **その他の検査**: PowerShell スクリプトのテスト、CHANGELOG の検査、ランブック結果の検査（いずれも [workflows](.github/workflows) で定義）
- **Release**: release-automate で準備 PR を作成し、マージ後の公開承認を経て x64 のタグ・draft・成果物検証・公開を実行（[運用手順](docs/release-automation.md)）
- **Renovate**: 依存関係の自動更新（[renovate.json](renovate.json) と共有プリセットに従う）

## ライセンス

MIT License
