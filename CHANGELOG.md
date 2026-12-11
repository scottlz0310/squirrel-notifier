# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

> リパーパス（旧 WSL-kernel-watcher）前の v3.1.0 以前の履歴は [`docs/CHANGELOG-archive.md`](docs/CHANGELOG-archive.md) を参照してください。

## [Unreleased]

### Added

- 更新や削除でアプリが終了しない事象（#621）の証跡を残すようにした。UI のメッセージループを抜けたことをログに記録し、終了の要求から 5 秒たってもプロセスが残っている場合は、`logs/dumps` にダンプを保存する（最大 2 件。認証情報を含みうるため、共有しないこと）。
- `scripts/Watch-ExitHang.ps1` を追加した。この記録を持たない版（0.30.1 まで）の更新でも、終了しないプロセスのダンプを外から取得できる。

### Fixed

- 更新や削除で、後始末が完了してもアプリが終了せず、約 30 秒後に応答停止として強制終了されるのを修正した。終了の通知の監視をトレイアイコンより先に解除していたため、破棄の途中で届いた閉じる要求でメインウィンドウが閉じ、メッセージループを抜けなくなっていた（#621）。

## [0.30.1] - 2026-12-11

機能の追加や変更はありません。同梱するライブラリ（CommunityToolkit.WinUI.Controls.Sizers、ModelContextProtocol.Core）とビルドの道具を更新し、配布テストの不具合を直しています。

### Fixed

- `tests/e2e/scripts/Invoke-DistributionE2E.ps1` で MSIX 検証対象（`Msix` / `All`）のときに `dotnet restore` へ `/p:IncludeWindowsSdkBuildTools=false` を渡さないように修正した。`Microsoft.Windows.SDK.BuildTools` のバージョン更新時に NuGet キャッシュに新版が復元されず `Build-MsixPackage.ps1` が `makeappx.exe` を見つけられずに `msix-e2e` が失敗する問題を解消した。

## [0.30.0] - 2026-12-02

アプリ内の更新に、更新が終わったことの通知と、待っている理由や段階の表示を加えました。
これらは、この版から次の版へ更新するときから表示されます。終了の各段階の診断ログを加え、ログの行が失われる不具合も修正しています。

### Added

- アプリの終了の各段階を、`winui3.log` に「終了処理:」として記録する。終了の要求から 5 秒経っても終了していない場合は、5 秒ごと（最大 6 回）に、最後の段階、残っているウィンドウ、スレッド数を記録する。MSIX の削除で、通知を受けた後に終了せず、約 30 秒後に強制終了された事象の、止まった位置を調べるため（[#621](https://github.com/scottlz0310/squirrel-notifier/issues/621)）。
- アプリ内の更新で再起動した新版が、「バージョン X から Y に更新しました。」とトレイから通知する。終了している間は何も表示できないため、再起動した後に、更新が終わったことを知らせる。更新の適用でない起動と、版が変わっていない起動（更新が適用されていない）では通知しない。引数を渡すのは更新を適用する旧版なので、通知が出るのは、この機能を含む版から次の版へ更新したときからで、この機能を含む最初の版への更新では出ない（[#623](https://github.com/scottlz0310/squirrel-notifier/issues/623)）。

### Changed

- アプリ内の更新を適用している間の、ウィンドウの見出しとトレイのツールチップの表示を、「更新をダウンロード中」と「更新を登録中」の 2 段階にした。Windows からの最初の進捗の通知を受けた時点で、後者に進む。進捗率は、ダウンロードの間は届かず、途中で止まって見えるため表示しない。受けた通知の値は `winui3.log` に記録する（[#623](https://github.com/scottlz0310/squirrel-notifier/issues/623)）。
- 更新の適用を待っているときのダイアログに、待つ理由を書く。実行中のレビューを待つ場合と、アプリの起動から 65 秒がたつのを待つ場合を区別し、65 秒の待機には残り時間（あと約 N 秒）を示す。これまでは、実行中のレビューの終了だけを待つと書いていた（[#623](https://github.com/scottlz0310/squirrel-notifier/issues/623)）。
- `uninstall.ps1` を保存して実行する手順を、`docs/msix.md` とリリースノートに加えた。ダウンロードしたスクリプトは署名がなく、`.\uninstall.ps1` のように直接実行すると、実行ポリシーで拒否されることがある。`-ExecutionPolicy Bypass -File` か、ファイルのプロパティの「許可する」（`Unblock-File`）で実行する。取得に失敗したときに、以前の同名のファイルを実行しないよう、専用の一時フォルダー（`%TEMP%\squirrel-notifier-scripts`）の下に、実行ごとの新しいフォルダーを作って保存し、取得、確認、実行、後片付けの手順に分けた。後片付けは、その回のフォルダーだけを削除し、途中で止めた回の残りは、1 日以上たってから、次の取得が削除する。有効な実行ポリシーの値と、設定元（グループポリシーか）ごとの対処を表にし、どちらの方法も使えない場合は、手動の手順を案内する。導入の手順にも、同じ変更を加えた（[#622](https://github.com/scottlz0310/squirrel-notifier/issues/622)）。

### Fixed

- `winui3.log` への記録を、続けて呼んでも行が失われないようにした。待たずに連続して記録すると、追記が重なって共有違反になり、その行が失われていた（8 並行で 2,000 行を記録して、1,017 行だけが残った）。終了の各段階や、更新の進捗の記録が、欠けるおそれがあった（[#623](https://github.com/scottlz0310/squirrel-notifier/issues/623)）。

## [0.29.0] - 2026-12-01

MSIX 版を 1 行で削除できる uninstall.ps1 を追加しました。起動中のアプリを更新・削除すると終了せずに残る不具合も修正しています。
この修正は、この版からの次の更新で反映されます。

### Added

- MSIX 版のアプリの削除と署名証明書の信頼登録の解除を、PowerShell の 1 行で行える `uninstall.ps1` をリリースに添付する。解除するのは拇印が一致する公開証明書だけで、解除の処理だけを管理者権限で行う。この PC のほかの利用者に MSIX 版が残る場合は、信頼登録を残す。設定とログは残る（[#608](https://github.com/scottlz0310/squirrel-notifier/issues/608)）。

### Changed

- CodeQL の解析を CI から専用のワークフロー（`codeql.yml`）に分けた。C# は実ビルドのまま E2E のプロジェクトも解析し、ワークフローの定義の解析と週次の定期実行を追加した。権限の指定がなかった 3 つのワークフローは、読み取りだけにした。
- CI の配布物の E2E を短くした。更新の回帰検証に使う MSI は圧縮せず、MSIX の検証は `msix-e2e` の job に分けて並列に実行する。公開前の必須チェックに `msix-e2e` を加えた（[#612](https://github.com/scottlz0310/squirrel-notifier/issues/612)）。

### Fixed

- 起動中のアプリを MSIX 版の更新やアンインストールが終了させる場合に、アプリがトレイに隠れたまま残り、約 30 秒後に応答停止（`MoAppHang`）として強制終了されていた不具合を修正した。Windows から終了の通知を受けると、アプリは終了する。閉じる操作でトレイに隠れる動作は変わらない。更新は更新前の版が終了するため、この修正を含む版からの次の更新で反映される（[#607](https://github.com/scottlz0310/squirrel-notifier/issues/607)）。
- レビューの公開状態と statusline のサマリのテストが、ファイルの読み取りと置き換えの競合でまれに失敗する不具合を修正した。製品の動作は変わらない。
- 実デスクトップ E2E ランブックで、ボタンが表示範囲の外になって操作に失敗することがある不具合を修正した。UIA のツールに最大化を追加し、操作の前にテスト用ウィンドウを最大化する。製品の動作は変わらない（[#606](https://github.com/scottlz0310/squirrel-notifier/issues/606)）。
- レビュー起動の完了を受け取った直後に次を起動すると、前の実行が残っている扱いで「A review action is already running.」と拒否されることがある不具合を修正した。実行中の状態を戻してから、完了を通知する（[#617](https://github.com/scottlz0310/squirrel-notifier/issues/617)）。
- `install.ps1` の管理者の確認を取り消した場合に、実行し直す案内が表示されず、Windows のエラーだけで終了する不具合を修正した。案内と、取り消しの理由または昇格した処理の終了コードを表示する（[#610](https://github.com/scottlz0310/squirrel-notifier/issues/610)）。

## [0.28.0] - 2026-12-01

MSIX 版を PowerShell の 1 行で導入できるようにし、Gateway URL の既定値と Auto-Pause の案内の不具合を直す版です。保存済みの設定は変わらないため、Gateway に接続できない場合は、設定画面の Gateway URL にルート（`/mcp/thread-owl`）まで含まれているか確認してください。導入済みの MSIX 版は、これまでどおりアプリ内で更新します。

### Added

- MSIX 版を、PowerShell の 1 行で導入できる `install.ps1` をリリースに添付する。署名の公開証明書の拇印を確かめ、未登録の場合だけ管理者権限で信頼登録して、元の利用者として導入する。MSI 版がある場合は何も変更せずに中止し、導入済みの場合は信頼登録だけを行う（[#601](https://github.com/scottlz0310/squirrel-notifier/issues/601)）。

### Changed

- Auto-Pause の解除条件の文言を、判定と同じ閾値の定義から組み立てるようにした。表示する内容は変わらない（[#588](https://github.com/scottlz0310/squirrel-notifier/issues/588)）。

### Fixed

- リリースページの前提条件とエラー表示の設定項目名を、画面の「Command Path」にそろえた。リリースページから、手で更新が必要な .NET、`resource-bridge-cli`、Node.js の版の記載を外した（[#593](https://github.com/scottlz0310/squirrel-notifier/issues/593)）。
- Gateway URL の既定値に MCP のルートが無く、設定を変えないと接続できなかった不具合を修正した。既定値を `http://127.0.0.1:8080/mcp/thread-owl` にし、入力欄の例と「コンテナから自動設定」のホスト名もそろえた（自動設定はこの PC のループバックで届く接続先だけを候補にし、IPv6 だけで届くポートは `[::1]` にする。ほかのアドレスだけに公開されたポートは、HTTPS の接続先の手入力を案内する）。保存済みの設定は変わらない（[#589](https://github.com/scottlz0310/squirrel-notifier/issues/589)）。
- Auto-Pause の対象外を知らせる文言が、copilot をレートリミットを取得できないエージェントと案内していた不具合を修正した。対象外になる条件と、現在のプリセットのコマンド名を表示する（[#592](https://github.com/scottlz0310/squirrel-notifier/issues/592)）。
- README の古い記述と誤りを直した。機能と設定項目の一覧を現在の画面に合わせ、Gateway URL の例をルートを含む形にし、配布物を除く E2E のコマンドが配布物 E2E まで実行しないようにした。版やビルド出力先の直書きは、定義元の参照に置き換えた。
- headless E2E が、実行する PC の Codex 設定の影響で失敗する不具合を修正した。runner が `CODEX_HOME` を専用の空のディレクトリへ差し替える（[#591](https://github.com/scottlz0310/squirrel-notifier/issues/591)）。
- 配布物の E2E が、公開状態（`review-status.json`）の置き換えと読み取りの競合でまれに失敗する不具合を修正した。共有違反の場合は期限まで読み直す（[#585](https://github.com/scottlz0310/squirrel-notifier/issues/585)）。
- 実デスクトップ E2E ランブックを実行するための git の作業ツリーが、リポジトリの隣に残る不具合を修正した。別の作業ツリーは専用のスクリプトで一時フォルダに作成・削除し、ほかの場所の作業ツリーではランブックを開始できないようにした（[#587](https://github.com/scottlz0310/squirrel-notifier/issues/587)）。
- reviewer の実行中に再レビューが届いた場合のテストが、通知の順序の競合でまれに失敗する不具合を修正した。製品の動作は変わらない。
- headless E2E の `review-event-flow` が、長い `RUNNER_TEMP` では原因の分からない件数不足で失敗する不具合を修正した。作業ディレクトリが Windows の上限を超える場合は、短くする文字数を示して失敗する（[#595](https://github.com/scottlz0310/squirrel-notifier/issues/595)）。
- `SQUIRREL_REVIEW_SCRATCH_DIR` を持つ環境（アプリが起動した reviewer の中など）でテストを実行すると、1 件が失敗する不具合を修正した。製品の動作は変わらない。
- 開発用フックとリリース手順の文書の、古い記述と誤りを直した。release-automate の版と SHA の直書きは、workflow の指定の参照に置き換えた。

## [0.27.1] - 2026-11-29

MSIX 版のアプリ内の更新まわりと、レビューの二重起動の不具合を直す版です。v0.27.0 からの更新は更新前の版が行うため、適用中の表示は次の更新から出ます。今回の更新では、新しい版を取得している間、ウィンドウが応答しないことがあります。

### Added

- MSIX パッケージ版で更新を適用している間、開始をトレイ通知で知らせ、適用中であることをウィンドウの見出しとトレイアイコンの説明に表示するようにした（[#569](https://github.com/scottlz0310/squirrel-notifier/issues/569)）。

### Fixed

- 更新の適用で新しい版を取得している間、ウィンドウが操作に応答しなくなる不具合を修正した。適用を始めた後に「適用を取りやめる」を選んだ場合は、取りやめられないことを知らせる（[#569](https://github.com/scottlz0310/squirrel-notifier/issues/569)）。
- 更新の適用に失敗した場合の通知に、同じエラー文が繰り返し表示されることがあった不具合を修正した（[#569](https://github.com/scottlz0310/squirrel-notifier/issues/569)）。
- 更新の適用を始める時点で PR の状態確認などの処理中だったレビューイベントが、再起動後に引き継がれなかった不具合を修正した（[#569](https://github.com/scottlz0310/squirrel-notifier/issues/569)）。
- 更新の適用に失敗した後で引き継ぎファイルを削除できなかった場合に、次の起動で同じレビューイベントを再び処理し得る不具合を修正した（[#569](https://github.com/scottlz0310/squirrel-notifier/issues/569)）。
- PR の状態の確認を待つ間に同じ PR のレビューを起動すると、そのイベントが保留に戻り、後でもう一度自動起動し得る不具合を修正した（[#569](https://github.com/scottlz0310/squirrel-notifier/issues/569)）。

## [0.27.0] - 2026-11-29

### Added

- MSIX パッケージを生成する `scripts/Build-MsixPackage.ps1` とマニフェストを追加した。`%LocalAppData%\SquirrelNotifier` は仮想化から除外し、公開契約のファイルをパッケージ外から読めるようにする（[#569](https://github.com/scottlz0310/squirrel-notifier/issues/569)）。
- リリースに、署名した MSIX、`.appinstaller`、署名の公開証明書を添付するようにした。公開証明書を信頼登録したマシンでは、固定 URL の `.appinstaller` から導入して、アプリ内で更新できる。MSI の配布は続ける。署名の鍵がリポジトリの公開証明書と一致しない場合は、公開を中止する（[#569](https://github.com/scottlz0310/squirrel-notifier/issues/569)）。
- MSI 版と MSIX 版の間の乗り換え手順と、Smart App Control がオンのマシンでは起動が止められることがある制限を、README と `docs/msix.md` に追加した（[#569](https://github.com/scottlz0310/squirrel-notifier/issues/569)）。
- MSIX パッケージ版の自動起動を、スタートアップタスクで切り替えられるようにした。有効にすると、ログオン時にトレイへ常駐する（[#569](https://github.com/scottlz0310/squirrel-notifier/issues/569)）。
- `.appinstaller` から導入した MSIX パッケージ版で、更新をアプリ内で適用して再起動できるようにした。実行中のレビューがある場合は終了を待ち、保留中のレビューは再起動後に引き継ぐ（[#569](https://github.com/scottlz0310/squirrel-notifier/issues/569)）。
- 常駐中も 6 時間ごとに更新を確認し、新しい版をトレイ通知で知らせるようにした。通知を選ぶとウィンドウを開いて更新のダイアログを表示する。同じ版はアプリを再起動するまで再び通知せず、適用は利用者が選んだ場合だけ行う（MSI 版も対象。[#569](https://github.com/scottlz0310/squirrel-notifier/issues/569)）。
- 現在の版を、ウィンドウの見出しの横と、更新のダイアログに表示するようにした。
- 新しい版がある間は、トレイアイコンに印を付け、ツールチップとメニュー項目に版を表示するようにした。適用して再起動するか、その版をスキップすると消える。

### Changed

- 実行ウィンドウの agy の tool 進捗で、成功した tool の完了行を、10 秒以上かかった場合だけ表示するようにした。開始行と、終了コードが 0 以外の完了行は従来どおり表示する。reviewer の出力記録は変わらない（[#536](https://github.com/scottlz0310/squirrel-notifier/issues/536)）。
- 設定画面の「タスク状態」を「自動起動の状態」に改め、状態の表示を「登録済み」「未登録」から「有効」「無効」にした。
- トレイメニューの「アプリの更新を確認」は、結果のダイアログを見られるようにウィンドウを開いてから確認するようにした（[#569](https://github.com/scottlz0310/squirrel-notifier/issues/569)）。
- MSI 版と MSIX 版を併用できないようにした。MSIX 版がインストールされていると MSI の新規インストールは中止し、MSI 版がインストールされた環境で MSIX 版を起動すると、案内を表示して何も開始せずに終了する。導入済みの MSI 版の更新と削除はできる。MSIX 版の表示名は、MSI 版と見分けられるように `Squirrel Notifier (MSIX)` にした（[#569](https://github.com/scottlz0310/squirrel-notifier/issues/569)）。
- `scripts/create-cert.ps1` を、MSIX の署名の準備に作り直した。件名がマニフェストの Publisher と一致する 3 年のコード署名証明書を作り、秘密鍵は GitHub の Environment の secret にだけ登録して、公開証明書を書き出す。MSI 向けのテスト用 CA と PFX の生成はなくなった（[#569](https://github.com/scottlz0310/squirrel-notifier/issues/569)）。

### Removed

- セットアップ ZIP（`SquirrelNotifier-Setup-<version>-x64.zip`）の配布と、同梱していた `install` / `uninstall` / `create-shortcuts` のスクリプトを廃止した。配布は MSI と MSIX の 2 方式にする。ZIP で導入した環境は、アプリを終了して展開フォルダの `uninstall.cmd -KeepSettings` を実行し、フォルダを削除してから MSI をインストールする。`create-shortcuts.cmd` で作ったショートカットは手動で削除する（設定は引き継がれる。[#569](https://github.com/scottlz0310/squirrel-notifier/issues/569)）。

### Fixed

- agy の tool が失敗した場合（`ERROR` 状態）に、実行ウィンドウへ何も表示されなかったため、`[tool] <名前> 失敗` の行を表示するようにした（[#536](https://github.com/scottlz0310/squirrel-notifier/issues/536)）。
- 起動時の更新確認が画面の読み込みより先に終わると、更新の通知を表示できなかったため、読み込みの完了後に確認するようにした（[#569](https://github.com/scottlz0310/squirrel-notifier/issues/569)）。

## [0.26.1] - 2026-11-28

### Fixed

- エージェント本体が終了した後も子孫プロセスが標準出力・標準エラーを保持し続けると、レビュー実行が終了せず、手動中断か無応答の時間切れ（失敗の記録と自動再開）になる不具合を修正した。本体の終了後は出力を最大 5 秒だけ読み切り、閉じなければ読み取りを打ち切って終了コードで結果を判定する。打ち切ったことは実行ウィンドウ・`winui3.log`・reviewer の出力記録に残す（[#566](https://github.com/scottlz0310/squirrel-notifier/issues/566)）。

## [0.26.0] - 2026-11-24

### Changed

- Codex CLI `0.171.0+` の外部ステータスライン（実験機能・stdio MCP provider）対応に伴い、`docs/statusline-integration.md`・`docs/launcher-agent-presets.md` およびコードコメントの前提を同期し、レートリミット監視は引き続き `codex app-server` 直読みを正本とする設計根拠を明記した（#559）。
- ターゲットフレームワークおよび .NET SDK を .NET 11（`net11.0` / `net11.0-windows10.0.26100.0`、SDK `11.0.100`）へ移行し、CI・リリースワークフローの SDK 指定を `global.json` 参照へ統一（`#546` / `#550` の前提対応）。
- `README.md` および `.github/RELEASE_TEMPLATE.md` の前提条件（ランタイム・SDK・Windows App SDK）を `.NET 11` / `11.0.100` / `Windows App SDK 2.7` へ同期した。

### Fixed

- 非対話 `codex exec` / `codex exec resume` 起動時に、`$CODEX_HOME/config.toml`（既定 `~/.codex/config.toml`）の `[tui] status_line_provider` に登録された TUI 専用 MCP サーバーを `-c mcp_servers.<name>.enabled=false` で実行時抑止し、不要な子プロセス起動と reviewer LLM へのツール露出を防ぐようにした（#560）。
- `StyleCop.Analyzers` 1.3.180 の厳格化された解析ルール（`SA1143`, `SA1413`, `SA1500`, `SA1504`, `SA1611`）に対応した（[#552](https://github.com/scottlz0310/squirrel-notifier/pull/552) 対応）。

## [0.25.0] - 2026-11-05

### Added

- Copilot の premium requests（月間）の使用率をレートリミットゲージに表示し、Auto-Pause の対象にする。取得元は `gh api copilot_internal/user` で、GitHub が公開していない内部 API のため、仕様変更で取得できなくなる可能性がある（その場合はゲージの取得失敗として通知する）。無制限プランは使用率 0% として扱う（有限枠で停止した後に無制限へ変わった場合も解除できる）。`gh` のログインが必要。

## [0.24.0] - 2026-11-05

### Added

- 実行ウィンドウに、agy の tool 呼び出しの進捗（`[tool] run_command: <コマンド行>` と、完了時の所要時間・非 0 の終了コード）を逐次表示する。agy は tool 呼び出しだけの応答の間、本文を出さないため、これまでは最終回答までウィンドウに何も出なかった。tool の出力本文と、`run_command` 以外の引数は表示しない。
- reviewer の生の標準出力・標準エラーを、起動ごとに `%LocalAppData%/SquirrelNotifier/reviewer-output/<owner>/<repo>/<PR番号>/<開始時刻>.log` へ受信時刻つきで記録する。実行ウィンドウが閉じた後や、レビューが停止・異常終了したときに、agy・codex などの出力から原因を追えるようにする（2026-11-05 の mcp-gateway #251 で、停止の原因を追う手段がなかった）。記録は `SecretMasker` を通し、1 ファイル 32 MB・合計 256 MB・14 日で古いものから削除する。記録に失敗してもレビューは止めず、理由を `winui3.log` に残す。`settings.json` の `ReviewerOutputCaptureEnabled`（既定 true）で無効にできる。

### Changed

- `renovate.json` の `extends` から、中央プリセットで解除済みの非推奨プリセット（`options/automerge`・`options/schedule`・`options/security`・`options/monorepo`）への参照を削除した。スケジュール・待機期間・自動マージ等は中央側で既に解除されているため更新の挙動は変わらず、Dependency Dashboard の警告表示が消える。

## [0.23.2] - 2026-11-03

### Fixed

- 標準Codex reviewerのセッション再開が対象IDの起動競合で失敗した場合、保存情報を破棄し、HEADと設定を確認して同じcycle・roundのまま新規セッションで1回だけ起動し直す。出力開始後・競合以外の失敗は再試行せず、競合の理由と復旧操作をログ・実行画面へ表示する（#502）。

## [0.23.1] - 2026-11-01

### Fixed

- MSI の major upgrade で旧 WinUI DLL の FileVersion が高い場合にも、新しい配布物を欠落なく配置する。更新時は既存の自動起動タスクの条件・引数を保持し、高 FileVersion からの更新・通常更新・同版置換・再インストールの全ファイル照合と WinUI 初回起動を隔離 E2E で検証する（#525）。

## [0.23.0] - 2026-11-01

### Removed

- 廃案が決定した認証付き内部連携の観測送信、サービス主体用設定、依頼cycle相関、専用の永続世代カウンターを撤去した。既存のレビュー起動と公開review-status.jsonの契約は維持する。

## [0.22.0] - 2026-10-31

### Added

- review-status.jsonの起動待ちautoPauseへ、判定対象agent/枠・使用率・閾値・観測時刻・リセット予定を省略可能な項目として公開する。待機理由が同じでも根拠の変化を反映し、別eventや実行中/終了へは流用しない。gateや自動解除/起動の条件は変更しない。


### Changed

- リリース共通workflowをrelease-automate v3.2.1へ更新し、準備時の比較元に対象版以上の旧系列タグを選ばない修正を取り込んだ。

## [0.21.0] - 2026-10-31

### Added

- Copilot の標準プリセットを通常起動・同一会話の再開とも JSONL 出力へ移行し、文章表示とツール実行中の無応答監視に対応した。旧標準の通常引数・再開引数が一致する設定だけを一度更新し、カスタム設定は保持する。
- 無応答からの自動回復を終了した場合に、既存の reviewed 会話へ状態報告を依頼する処理を追加した。通知できない場合は明示設定した review-raven の GitHub App へ固定 HEAD の定型コメントを依頼し、Squirrel にも結果を表示する。投稿試行を送信前に保存し、結果不明や再起動後の二重投稿を防ぐ。
- resume 対応の構造化出力プリセットで、reviewer・reviewed の無進捗600秒と各ツール30分を監視し、PR の HEAD と会話を維持した自動再開を追加した。ツール実行中は launcher の時間予算を停止し、同じ無応答が連続した場合は再開を停止する。

### Fixed

- headless E2E の架空 PR の HEAD 読み取りをテスト用クライアントへ隔離し、resume 無効時に監視と PR 取得を行わないことを両ロールで検証した。

## [0.20.0] - 2026-10-27

### Added

- 起動待ち・実行中・終了の観測を review-raven へ送るようにした（squirrel-notifier#497 の段階 2。review-raven#144 の契約 v1 の `publish_review_observation`）。**既定は無効**で、`settings.json` の `ObservationPublishEnabled` / `ObservationPublishUrl` / `ObservationProducerId` と、環境変数 `SQUIRREL_OBSERVATION_TOKEN`（サービス主体のトークン。設定ファイルに保存せず、ログにも出さず、子プロセスの環境変数にだけ渡す）で有効にする。review-raven 経由の候補だけを送り、状態が変わったときと 60 秒ごとの heartbeat（起動待ち・実行中。終了は受理されたら二度と送らない）に、cycle ごとに増える連番と、起動ごとに増える世代（`observation-producer.json` に保存）を付けて送る。アプリの終了時は `stopped=true` を送る（最大 5 秒）。送信の失敗は reviewer の起動・公開状態・アプリの動作を止めず、送り直せる失敗は次の機会に**最新の状態**を送り直し、送り直しても成功しない拒否はその cycle の送信をやめる。送信が重なっても同時に 1 件だけで、最後の状態が必ず送られる。`review-status.json`（schemaVersion 1）と `statusline-summary.json` の形式は変えず、reviewer の選択変更・外部からの起動 API は追加しない。手順は `docs/review-observation-publishing.md`。実際の thread-owl・review-raven・gateway を経由した送信は未確認。
- review-raven の依頼 cycle との対応（`cycleId` / `candidateId` / `headSha` / `round`。review-raven#144 の契約 v1）を、queue の候補から読み、reviewer の起動待ち・実行中・終了の観測に保持するようにした（squirrel-notifier#497 の段階 1）。review-raven 経由の候補にだけ付き、形式が契約に合わない `cycle` は捨てる（候補は壊さない）。あわせて、review-raven へ送る実行状態の観測（`publish_review_observation` の入力）を組み立てる処理を追加した。起動待ちの理由・終了結果は、公開状態（`review-status.json`）と同じ規則で決め、契約の許可項目だけを出力する（ローカルパス・コマンドライン・ログ本文・秘密値・reviewer の選択は含まない）。`review-status.json`（schemaVersion 1）と `statusline-summary.json` の形式は変えず、相関の ID は載せない。**この変更は、観測を送信しない**（送信するサービス、heartbeat、設定は次の変更）。

### Fixed

- コンテナ再起動などで初回の依存待機（5 分）や通常のリトライ上限を超えて購読が `Error` 状態に遷移したあと、手動で再開するまでエラーのまま復帰できなかった問題を修正した。`Error` 遷移後も、再認証が必要なエラー（`[AUTH_REQUIRED]`）を除き、初回 60 秒・最大 5 分（60 秒 → 120 秒 → 240 秒 → 300 秒）の指数バックオフで自動再試行を継続し、すべての購読対象 URI が正常に戻った時点で `Running`（`Subscribed.`）へ自動復帰する（複数 URI の一部で認証必須エラーなどが残っている間は `Error` を維持する）。待機中の再失敗時は重複ログを抑制し、エラー内容や再認証要否が変化したときは `StateChanged` も発火して UI・トレイ表示を更新する。

### Changed

- リリース準備・公開・確定の共通 workflow を release-automate v3.1.0 の固定 SHA に更新し、準備 PR の認証を `RELEASE_BOT_CLIENT_ID` に移行した。公開承認、CI・ランブック・配布物の検証、日本語リリースノートの生成手順は維持する。
- 観測の送信の運用文書（`docs/review-observation-publishing.md`）に、凍結中であることを明記した。送信の認証に使うサービス主体を専用の GitHub アカウントとする記述を外し、主体の形は未決とした。レビューの進捗は、公開状態（`review-status.json`）を `resource-bridge-cli watch-review-status`（v0.8.0 以降）で読む方式に倒したため。実装と既定（無効）は変えていない。

## [0.19.1] - 2026-10-08

### Fixed

- reviewerのscratchをSettings保存先の短い `s/<owner>/<repo>/<PR>` 配下へ配置し、WinUI生成ファイルの長いパスを短縮。セッション再開用の作業ディレクトリは維持し、PR終了・TTL回収・手動削除でscratchも片付ける。

## [0.19.0] - 2026-10-07

### Changed

- 購読/enqueue/loginの既定CLIを `resource-bridge-cli` へ変更し、案内・エラー・fixture/E2E・文書を整合。新CLIはv0.7.0（Node >=26.10.0）を使用する。保存済みSubscriberCommandPathは旧CLI名/絶対パス/カスタムパスも保持し、自動で書き換えない。JSON/終了コード・認証cache/env・URI/HEAD確認の契約は維持する

## [0.18.0] - 2026-10-07

### Added

- CI最適化の候補を同一ソースで検証する、NuGetキャッシュあり・なしの比較実験を追加。

- ライブログのヘッダーに起動設定のモデルとeffortを表示するようにした。起動引数を優先し、CLI設定ファイルを参照する。取得できない値は「CLI既定」と表示する（#478）。

- 新しく開くライブログウィンドウの最前面ピン留めを、設定から初期状態で有効にできるようにした。既定は無効で、ウィンドウごとのピン留め切り替えは引き続き使える（#476）。

### Fixed

- agy の Auto-Pause を、起動するモデルに対応する Gemini / 3P 枠だけで判定するようにした。実際の起動引数の `--model` を優先し、未指定時は agy の永続モデル設定を読む。取得不能・系列不明時は全枠で判定する。reviewer / reviewed の保留状態を分離し、更新時と実行終了時にも同じモデル・スロットで再評価する（#477）。

- PR 状態の照会を認証済みの `gh api` に移し、private repository のマージ・クローズ済みレビューイベントも自動で片付けられるようにした。取得失敗時のイベント保持、レート制限ヘッダーに基づく待機、初期5回・毎時25回補充の巡回予算は維持する。アプリ起動ユーザーの `gh` の PATH とログイン状態を使う（#475）。

### Changed

- CI の security-scan だけ NuGet キャッシュの復元を省き、job 専用の空のパッケージ領域へ必要な依存を取得するようにした。同一ソースの比較実験を根拠に採用し、CodeQL の manual build・解析範囲・品質ゲートと他 job のキャッシュは維持する（#184）。

## [0.17.0] - 2026-10-03

### Added

- Recent activity に「最新へ戻る」と、過去ログを読む間の「新着 N 件」を追加した。手動で末尾から離れたときは表示位置を維持し、ボタンまたは末尾へのスクロールで自動追従を再開する。24px以内の小さな往復でも、末尾を離れた検出と復帰判定を分けて再開できる。通常は初回表示・サイズ変更・トレイからの再表示でも最終行へ追従する（#452）。

### Fixed

- トレイアイコン画像の読み込みが初期化より遅れた場合に生成を再試行し、レビュー通知の表示にも失敗したときは例外を記録して UI スレッドを維持する。
- 同じログ文字列を持つ行も別参照の表示項目として保持し、Recent activity の UIA 走査が停止する再現経路を修正した。ログ文言と重複行は維持する（#452）。
- `ReviewStatusPipelineTests` の保留待機が、状態の非同期書き出しより先に初期文書の空の `items` を読み、配列の範囲外アクセスで失敗する不安定要因を修正した。項目の公開を確認してから保留理由を読み、空の初期文書から待機を始める回帰テストを追加した。製品の挙動の変更はない。

### Changed

- リリース準備・タグと draft の作成・最終公開を `scottlz0310/release-automate` v2.0.0 の同一 SHA に固定して移行した。マージ後も `release` Environment の承認を待ち、日本語ノート、同一 SHA の CI、別セッションのランブック、添付後の ZIP/MSI/checksum と version/SHA の検証が成功した場合だけ公開する。Squash merge と準備ブランチ削除の後も、ランブックの testedCommit を明示取得して比較する（#443）。
- 配布パッケージ生成、code-behind の行数上限検出、MSI の同一バージョン MajorUpgrade 判定の Pester テストを追加した（#448）。行数検出と MSI table の判定を関数へ切り出し、CI の Ubuntu runner でも境界条件・失敗伝播・成果物の整合性を検証する。PowerShell 全体のゲート化は、未テストの OS 操作スクリプトも残るため見送り、Codecov の `powershell` flag は informational を維持する。
- `review-status.json` の、受信 → 起動待ち → 保留 → 起動 → 終了の流れを、実際のコーディネーター（`ReviewEventProcessingCoordinator`・`ReviewStartCoordinator`・`ReviewCycleCoordinator`・`ReviewStatusService`）をつないだテスト（`ReviewStatusPipelineTests`）で固定した（#462）。保留の理由（`manual` / `busy` / `autoPause` / `ciPending`）と待ち順（`queuePosition`）、起動時の空の文書と終了時の削除、実行中から終了（`recent[]` の `completed` / `failed`）までの遷移を、公開ファイルの内容で検証する。各部品の単体テストでは固定できなかった、保留の観測が公開ファイルへ届くことを確かめる。実機では再現しにくい保留（`manual` は自動起動の off、`autoPause` は Auto-Pause、`ciPending` は required checks の未確定）も、決定的に確認できる。製品の挙動の変更はない（テストのみ）。

## [0.16.0] - 2026-10-01

reviewer の起動待ち・実行中・終了の状態と、時刻・保留の理由を、公開契約 `review-status.json` として書き出すようにし（#462）、reviewer の自動起動を、PR の required checks が確定してから行うようにした（#456）。

### Added

- reviewer の起動待ち・実行中・終了の状態と、時刻・保留の理由・終了コードを、公開契約 `%LOCALAPPDATA%\SquirrelNotifier\review-status.json`（`schemaVersion: 1`）へ書き出すようにした（#462）。reviewed 側の待機を、時間ではなく状態で打ち切れるようにするための契約で、`statusline-summary.json`（#427）は変えない。各項目は、小文字の `key`（`owner/repo#N`。thread-owl の `review://status` の URI と同じ表記）、`state`（`waiting` / `running` / `finished`）、`receivedAt` / `startedAt` / `finishedAt`、`eventId`、`agent`、`holdReason`（`busy` / `ciPending` / `autoPause` / `manual`）と `holdSince`、保留の待ち順 `queuePosition`、プロセスの終了結果 `outcome` / `exitCode`（Verdict ではない）を持つ。終了した PR は `recent[]`（直近 24 時間、最大 50 件）に残るため、「終了した」と「受信していない」を区別できる。`updatedAt` は状態が変わらなくても 60 秒ごとに更新する（アプリの異常終了で残った古いファイルを、消費者が判定できる）。全体の状態として、同時実行の件数（`concurrency`。現在は最大 1）と購読の状態（`subscription`。認証切れを含む）も出す。起動時は空の文書を書き出し、終了時は削除する（ファイル不在 = 未起動）。項目は N 件を前提にしており、並列実行（D8）でも契約は変わらない。パス・コマンドライン・トークン・ログ本文は含まない。スキーマと消費者の判定の例は `docs/review-status-contract.md` に記載した。保留の理由を観測するため、`ReviewStartCoordinator` が保留のたびに `ReviewCycleCoordinator.ObserveHold` で通知し、reviewer の終了コードを `ReviewCycleCoordinator.StateChanged` の通知に添えるようにした（内部の変更。永続化はしない）。
- reviewer の自動起動の前に、PR の required checks が確定するまで待つようにした。reviewer は required checks が未完了のまま起動すると CI を `pending` と判定して Verdict を出さず、`max_cycles` のうち 1 サイクルを余分に消費するため。自動起動（`opened` / `synchronized` / `re-review-requested`）だけが対象で、手動の「レビューする」は従来どおり即時に起動する。`gh api` で 30 秒ごとに確認し、確定（すべて success）で起動する。失敗が出たら待たずに起動し、上限（12 分）に達したら起動して、Recent activity と通知に「CI 待機の上限に達したため起動」と残す。PR が merge / close されたら起動しない。head が動いたら新しい head に対して待ち直す。`gh` が使えない・権限不足などで取得できない場合は待たずに起動し、理由を Recent activity に残す（この待機は最適化であり、安全性の gate ではないため fail-open）。CI の確認中に同じ PR の reviewer が別経路（手動の「レビューする」など）で起動された場合は、二重に起動しないよう自動起動を取りやめる（PR ごとの起動の世代で検出する。別の PR の起動では取りやめない）。待機中の PR は保留キューに載り、通知には「レビューを保留中（CI 完了待ち）」と出す。別の PR の評価は止まらない。間隔と上限は定数で、設定項目は増やしていない。**暫定の処置**である。CI の待ち時間とレビューの時間が直列になるため壁時計としては無駄が多く、恒久案は CI とレビューを並行させ、完了通知の直前にだけ CI の確定を待つ方式である。thread-owl の CI 状態 tool、または終端の待機手段が提供された時点で、取得元（`gh`）を差し替え、起動前のゲートを撤去し、待機の部品（`CiSettleWaiter`）を転用する。詳細は `docs/review-cycle-automation.md`（#456）
- CI の確定を待つ部品（`CiSettleWaiter`）を追加した。取得は `ICiSettleSource` に任せ、待機の規則だけを持つ。未確定の間は確認を続け、確定（すべて成功）・失敗・取得不能・PR の merge / close・上限のいずれかで終える。失敗と取得不能は待たない。待機の開始は最初に未確定を観測した時点で、head が動いたら新しい head に対して待ち直す。`CheckAsync` は予定した次回確認時刻を過ぎ、かつ前回確認から上限以上あいた場合も待ち直し、`WaitAsync` は自身の再確認を途切れと誤認しない閾値を使う。間隔と上限は呼び出し側が引数で決める（間隔が上限を割り切らない場合も、次の確認は残りの上限を越えない）。1 回だけ確認して状態を進める `CheckAsync`（保留キューからの再評価用）と、終端まで待つ `WaitAsync`（キャンセルで状態を破棄）を備える。まだ自動起動の判定には使っていない（#456）
- reviewer を自動起動する前に required checks の確定を待つための前提作業として、PR の head SHA と required checks の確定状態を 1 回取得する部品（`ICiSettleSource`）と、その暫定の実装（`gh api`、読み取りのみ）を追加した。required checks は ruleset を先に、classic の branch protection を後に読んで和集合にし、SHA 固定の check runs（同じ App・同じ名前の run は ID が最大のものだけを採用）と commit status の両方で判定する（App が指定された required check は、その App の check run だけで判定し、別の App が同名の context に送った commit status では通さない）。ruleset は既定 30 件でページングされるため、全ページを取得して集約する。読むのは check の名前と状態だけで、コメント本文などは取り込まない。classic の 404（保護設定なし）は「required なし」、403 は「取得不能」として扱う。まだ自動起動の判定には使っていない。thread-owl が CI の状態を返す tool を提供したら、取得元ごと差し替える暫定の実装である（#456）

### Fixed

- 「購読を停止」を押しても、画面上部の状態表示が `Subscribed.` のまま変わらなかったのを、`Stopped` に切り替わるようにした。ボタンの状態とログは停止を示していたが、状態表示だけは購読ループが最後に書いたメッセージが残っていた。再開すると、購読の状態に応じた表示（`Subscribed.` など）に戻る（#453）

## [0.15.0] - 2026-09-27

reviewer の作業領域を PR 単位に分けて自動で片付けるようにし、agent-statusline 連携用のサマリを追加したリリースです。EC2 の desktop E2E は撤去し、リリース前の実デスクトップの確認は、AI エージェントが実行するランブックに置き換えました。

### Added

- テスト: リリース前に AI エージェントが利用者の実機で実行する、実デスクトップ E2E のランブック（`tests/e2e/agent-runbooks/`）を追加した。シナリオは、隔離したデータディレクトリでの起動、イベントの受信から通知ポップアップ・reviewer の起動・レビューサイクルの更新まで、購読停止中からのレビュー登録（#185）の 3 つ。購読先は headless E2E の fake Gateway（`serve-gateway` モードを追加）、subscriber と launcher は dummy を使い、本番の gateway・queue・PR には書き込まない。後始末では、利用者の実データに fixture の痕跡が無いことを検査する。要素は AutomationId で特定し、ボタンは実際のマウス入力で押す。合否は UIA の値・ログ・dummy の観測ファイルで決める。結果は `results/v<version>.json` に記録し、リリース準備 PR で `runbook-guard` ワークフロー（`scripts/Assert-RunbookResult.ps1`）が、必須シナリオがすべて pass であること、実装したセッションとは別のセッションが実行したこと、テストしたコミットから HEAD までの変更が結果だけであること、テストしたコミットが base を含むことを検査する。Claude Code からは `/desktop-e2e-runbook` で呼び出せる（#433）
- 環境変数 `SQUIRREL_NOTIFIER_DATA_ROOT`（絶対パス）で、設定・ログ・キャッシュ・レビューサイクル・session などを置くデータディレクトリの root を切り替えられるようにした。未設定なら従来どおり `%LOCALAPPDATA%\SquirrelNotifier` を使う。root を切り替えたときは二重起動判定のキーも root ごとに分け、常駐中の既定のインスタンスへ起動が転送されないようにした（既定と同じ root を指定した場合は従来のキーのままにし、同じデータを 2 プロセスで共有しない）。あわせて、シナリオで操作・判定する要素（購読の開始・停止、状態表示、Recent review events と各イベントのボタン、Recent activity、手動開始の入力欄、通知ポップアップ、ライブログウィンドウなど）に `AutomationProperties.AutomationId` を付けた。AI エージェントのランブックで実デスクトップ E2E を行うための前提作業（#433）
- 設定欄に「reviewer 作業領域: すべて削除」を追加した。reviewer が PR ごとに作った clone と一時ファイルを、確認ダイアログのあとで一括削除する。実行中の PR の領域は残し、削除・見送り・失敗の件数をダイアログとログに出す（#403）
- reviewer を最後に起動してから 7 日経った reviewer 作業領域を、アプリの起動時と、常駐中は 24 時間ごとに削除するようにした。Recent review events から外れた PR や、アプリの再起動で再試行の保留が失われた PR の領域も回収する。最終起動は、reviewer を起動するたびに作業領域ディレクトリへ記録する更新時刻で判定する。リンクの扱いは PR 完了時の削除と同じ。実行中の PR は、起動時に最終起動が更新されて期限切れではなくなるため、回収では削除も再試行もしない（#403）
- Recent review events の巡回で PR がマージ済み・クローズ済みと判明したら、その PR の reviewer 作業領域（`launcher-workspace\reviewer\<owner>\<repo>\<PR 番号>`。clone と一時ファイルを含む）を削除するようにした。削除するのはアプリが PR 単位で作ったディレクトリだけで、同じ PR の reviewer が実行中なら見送り、reviewer の終了時に再試行する（ファイルのロックなどで失敗した場合も同じ）。読み取り専用の git object も削除する。領域内のリンク（symlink / junction）と、作業領域そのものがリンクの場合は、先をたどらずリンク自体だけを消す。作業領域のルート・owner・repo の階層がリンクの場合は削除しない。Recent review events から外れた PR の片付け（TTL）と手動のクリーンナップは後続（#403）
- agent-statusline 連携用に、reviewer 起動待ちの PR と実行中のレビューをまとめたサマリ `%LOCALAPPDATA%\SquirrelNotifier\statusline-summary.json`（`schemaVersion: 1`）を書き出すようにした。queue event の受信・reviewer の起動と終了・マージ／クローズ済み PR の自動削除のたびに、一時ファイルからの置換でアトミックに書き出す。起動時は空のサマリを書き出し、終了時は削除する（ファイル不在 = 未起動）。スキーマは `docs/statusline-integration.md` に記載した。実行中レビューの `agent` を出すため、レビューサイクル状態に reviewer のプリセット ID を記録する（#427）

### Changed

- CI: `scripts/` の Pester テストのカバレッジを Codecov の `powershell` flag として送るようにした（Cobertura 形式）。既存の project / patch の 80% ゲートは .NET の `unittests` flag だけに掛け、`powershell` flag は当面 informational とする。Pester は `scripts/` を変更したときだけ実行されるため、両 flag を carryforward にし、基準値を残すために main への push でも実行する。Pester テストの拡充は #448（#447）
- テスト: `changelog-guard.yml` の csproj `<Version>` と CHANGELOG 節の照合と、`reapply-release-notes.yml` の version 入力の検証（x.y.z 形式）を、`scripts/Assert-ChangelogHasVersion.ps1` / `scripts/Assert-ReleaseVersion.ps1` へ切り出して Pester でテストするようにした。workflow の inline に書いた判定は CI で検証されないため。挙動とエラーメッセージは変えていない。`release.yml` の version 抽出は release-automate への移行（#443）で置き換えるため対象外（#384）
- release の publish を desktop E2E（EC2 上の DesktopSmoke）に依存させないようにした。EC2 の desktop E2E は撤去する方針に決めたため（#426）、`desktop-e2e.yml` / `desktop-e2e-dispatch.yml` / `desktop-e2e-reaper.yml` も削除した。代わりに、tag が指すコミットで `ci.yml` の必須ジョブ（`build-and-test` / `headless-e2e` / `distribution-e2e` / `lint`）が成功していることを publish 前に確かめる `verify-ci` ジョブ（`scripts/Assert-CiChecksPassed.ps1`）を追加した。tag push では `ci.yml` が起動しないため。EC2 用のスクリプトと文書の削除、AWS リソースの片付けは後続（#429）
- テスト: `StatuslineSummaryServiceTests` の待機処理が、summary ファイルの置き換えと読み取りの競合（`IOException`）で失敗しないようにした。待機中の一時状態として扱い、読み直す（#438）
- reviewer の作業ディレクトリを、全 PR 共有の `launcher-workspace\reviewer` から PR 単位の `launcher-workspace\reviewer\<owner>\<repo>\<PR 番号>` へ変更した。reviewer プロセスには、その配下の `tmp` を `TEMP` / `TMP` と `SQUIRREL_REVIEW_SCRATCH_DIR` で渡す。これにより、レビューごとに `%TEMP%` へ残っていた clone の置き場所が、アプリの管理するディレクトリ配下にそろう。owner / repo は小文字へ正規化するので、同じ PR の re-review では同じディレクトリになる。session の保存キーも repository の大文字小文字を区別しないようにしたので、表記揺れした re-review でも session を再開できる。保存キーと reviewer の作業ディレクトリが変わるため、更新前に保存した session（reviewer / reviewed とも）は更新後の初回だけ再開されない。PR 完了時の片付けは後続（#403）

### Removed

- EC2 の desktop E2E 用のスクリプトと文書を削除した（#429）。`scripts/aws/`、desktop 専用 harness（`Invoke-DesktopE2E.ps1` / `DesktopE2EEvidence.psm1` / `Measure-DesktopE2EStorage.ps1` とそのテスト）、scenario `desktop-smoke` / `desktop-full`、`.mcp.json`（AWS MCP サーバー）、`windows_only_plan/desktop-e2e/`、`docs/windows-integration-e2e.md` の Phase 2 節が対象。実デスクトップの確認は AI エージェントのランブックで行う方針（#433）

## [0.14.0] - 2026-09-22

desktop E2E 基盤の自動化と、購読 preflight 失敗時のクラッシュ修正を含むリリースです。release 経路で desktop E2E（DesktopSmoke）を実行しますが、publish はまだその結果に依存しません。

### Added

- desktop E2E runner を EC2 起動だけで online にする bootstrap を `scripts/aws/` に追加した。SSM Run Command で自動ログオン・ログオン時の runner 起動・対話セッション維持を適用し、RDP でログオンして `run.cmd` を実行する手作業をなくす。自動ログオンのパスワードは registry へ平文で書かず、SSM Parameter Store から取得して LSA secret へ格納する（#392）
- desktop E2E の失敗時に、製品ログ・Windows Event Log・プロセス状態・window 一覧・UI Automation ツリーを cleanup より前に artifact へ収集するようにした。製品由来のテキストは session ID と資格情報をサニタイズしてから出力する（#386）

### Fixed

- Codex の reviewer / reviewed launcher が skill を `/` で呼び出しており、Codex が skill 呼び出しとして認識しなかったのを修正した。Codex の構文に合わせて `$thread-owl-pr-reviewer` / `$review-raven-thread-owl-cycle` で呼び出し、未変更の旧既定値だけを `CodexSkillPromptPrefixMigrated` で移行する。自由編集された設定は変更しない。「コマンドをコピー」の出力も、`$` / `` ` `` を含む引数は PowerShell で変数展開されない単一引用符形式にした（#395）
- 購読 preflight 失敗直後にトレイアイコンの初期化前へバルーン通知を表示し、Windows Server / RDP 環境でプロセスがクラッシュすることがある問題を修正した。通知をトレイアイコン生成後へ保留し、表示失敗はログへ記録してプロセスを継続する（#388）
- desktop E2E の UI Automation 待機が、製品プロセスの終了を検知せず scenario timeout まで待ち切っていたのを修正した。終了を検知した時点で失敗させ、失敗分類を `TIMEOUT` から `PRODUCT_UI_FAILED` へ改めて終了コードを記録する（#385）
- Desktop E2E Dispatch が再利用ワークフローのジョブを生成できず run が失敗していたのを修正した。`workflow_dispatch` の入力を文字列として受け、`fromJSON` で数値化してから `type: number` の入力へ渡すようにし、あわせて保持日数の範囲を dispatcher 側で検証するようにした（#374）

### Changed

- release workflow の desktop E2E を DesktopSmoke で再有効化した。release 経路で EC2 runner の起動から停止までが人手なしで通ることを観測するためで、publish はまだこの job の結果に依存しない。publish の依存復帰と DesktopFull への引き上げは #381 で追跡する

## [0.13.1] - 2026-09-21

v0.13.0 のリリースが desktop E2E gate で失敗したため、CI・テスト基盤の安定化のみを含む修正リリースです。製品機能の変更はありません。

### Fixed

- desktop E2E の EC2 runner 準備が Runner API の 403 で失敗する問題を解消し、GitHub App から runner 登録用トークンを払い出すようにした（#367）
- headless E2E の `review-event-flow` で launcher 引数の到着順依存をなくし、失敗時の launcher 観測 artifact を保存するようにした（#366）
- DesktopFull の手動実行を `main` / `v*` tag に限定し、任意 target code と secret-bearing driver の同一 runner 実行を防止した（#368）
- ローカルの subscriber `.cmd` shim によるテストモックの誤判定を防ぎ、pre-push coverage hook の testhost ハングを有限時間で診断・終了するようにした（#370）
- Desktop E2E の手動 dispatcher が呼び出す reusable workflow 参照を release gate と同じ相対参照に揃えた
- desktop E2E の runner online 待機で `offline` 分岐が実際の状態文字列 `offline:false` にマッチせず「状態を確認できません」に落ちていたのを修正し、runner が一覧に見つからない場合は token から見える runner 一覧を診断出力するようにした（#376）
- desktop E2E の runner 待機が使う環境変数名を `RUNNER_NAME` / `RUNNER_LABEL` から `TARGET_RUNNER_NAME` / `TARGET_RUNNER_LABEL` へ変更し、GitHub Actions の予約済み環境変数による上書きで runner 名の照合が常に失敗していたのを修正した（#376）
- desktop E2E runner の runbook 記述を harness の要求へ揃え、runner を Windows service として登録せず対話ログオン済みセッションで自動起動する旨を明記した（#376）

### Changed

- desktop E2E release gate を一時的に無効化した。`DesktopFull` の実行前提（`DESKTOP_E2E_GATEWAY_URL` 等の secret と mcp-docker / mcp-gateway / thread-owl / mcp-resource-subscriber の外部 component stack）が未整備で、gate は導入以来一度も成功していない。**このバージョンの配布物は実デスクトップでの install / launch / UI Automation / screenshot / uninstall 検証を経ていない。** gate の復帰は #381 で追跡する

## [0.13.0] - 2026-09-20

Windows の配布物・通知プロセス境界・実デスクトップ E2E と、release 前の AWS runner 運用を強化する機能リリースです。

### Added

- 専用 Windows runner で MSI の install / launch / UI Automation / screenshot / uninstall を検証する Desktop E2E workflow と、release 前 gate、手動検証、runner ストレージ計測を追加した（#224）
- EC2 desktop runner を GitHub OIDC で起動し、runner online 待機後に E2E を実行し、workflow が起動した instance だけを cleanup で停止する運用を追加した（#361）
- 購読開始、`enqueue_review`、`InitialText` / `FinalText` の重複排除、通知モデル、dummy launcher のプロセス境界を実プロセスで検証する Phase 1 headless E2E scenario を追加した（#223）
- release workflow と同じ publish / WiX 経路で実配布物を生成し、MSI と setup ZIP の silent install / uninstall、version、製品登録、Task Scheduler、cleanup を検証する Phase 1 headless E2E scenario を追加した（#221）

### Fixed

- headless E2E の dummy launcher 観測ファイルを writer / reader 間で排他し、`review-event-flow` のファイル競合による flaky failure を防止した（#363）

## [0.12.0] - 2026-09-19

レビューサイクルの可視化、skill ベースの launcher、subscriber・gateway・認証の headless E2E を含む機能リリースです。

### Added

- Recent review events に PR 単位のレビューラウンドと reviewer のローカル実行状態を表示するようにした（#257）。`re-review-requested` ごとにラウンドを進め、reviewer プロセス終了後は「結果未確認」と表示する。レビュー結果の正本は引き続き thread-owl / GitHub とし、状態は `%LocalAppData%\SquirrelNotifier\review-cycles.json` に短期間だけ保存する
- mcp-resource-subscriber の CLI、loopback fake Gateway、認証 device flow、token cache 後の再購読を実プロセスで検証する Windows headless E2E と、artifact の secret scan を追加した（#222）

### Changed

- reviewer / reviewed launcher の既定プロンプトを、MCP ツールの説明全文ではなく `thread-owl-pr-reviewer` / `review-raven-thread-owl-cycle` skill の明示呼び出しへ更新した（#353）。既存の未変更設定だけを一回限り移行し、skill の未配布・未対応 CLI は stderr と原因付き失敗メッセージへ残す

## [0.11.0] - 2026-09-18

レビュー自動起動の保留・再開、設定可能なレビュー対応 UI、ログインダイアログの競合修正などを含む機能リリースです。

### Added

- 全自動レビューサイクルの運用手順を [`docs/review-cycle-automation.md`](docs/review-cycle-automation.md) にまとめた（#87）。責務の分担、前提となる設定と環境変数、自動起動の判定順序、保留と再開の契機、`reason` の使い分け、止まったときに Recent activity から原因を切り分ける手順を、README と `docs/auto-pause.md` に分散していた内容から集約している

### Fixed

- ログインダイアログをユーザーが閉じた直後にログイン完了の継続処理が競合し、既に閉じ始めたダイアログへ `Hide()` を追加で呼び出すフレーキーを修正した（#349）
- `AutoPauseResumeScheduler` の、保留が一度も起きないまま破棄される経路と、`RetryDue` の解除後にタイマーが発火する経路をテストで固定した（#342 のレビューで Codecov が未カバーと報告した分岐）。MainWindow は `RetryDue` を解除してから scheduler を破棄するため、どちらも実際に通り得る

### Changed

- Recent review events の行にある「レビューに対応」を、設定で表示を切り替えられるようにし、**既定を非表示**にした（#256）。レビュー指摘への対応は PR を実装した CLI エージェントが同じセッションで引き受けるほうが良く、このボタンは reviewed 側をコールドスタートする劣った導線になっていた。機能と reviewed launcher スロットの設定は退避手段として残し、設定で表示に切り替えれば従来どおり起動・コマンドコピーができる。切り替えは再起動なしで反映される
- 「レビュー自動開始」で、Auto-Pause が Paused のために自動起動を見送ったイベントを、これまでは見送ったままにしていたが、#339 の保留キューへ保留し、Auto-Pause の解除を確認した時点で自動起動を再評価するようにした（#340）。解除は fresh なレートリミット snapshot でしか確認できないため、保留中はリセット時刻の通過を契機に再評価し、そこで解除を確認できない場合は 15 分ごとに再評価する。レートリミット欄の「更新」やレビューの終了で解除を確認できた場合はその時点で再評価する。再評価でも PR の状態を確認するため、解除前にマージ・クローズされた PR は起動しない
- 保留したイベントのトレイ通知に、保留した理由（Auto-Pause 中・別のレビューが実行中）を表示するようにした（#340）。これまでは自動起動しなかっただけのイベントと同じ文言だったため、無人運用で見送りに気づけなかった
- 「レビュー自動開始」で、別のレビューの実行中または起動処理中のために自動起動を見送ったイベントを保留し、実行終了後（起動処理がレビューを起動せずに終わった場合はその時点）に受信順で 1 件ずつ自動起動を再評価するようにした（#339）。これまでは見送ったまま再試行せず、手動で「レビューする」を押す必要があった。同じ PR のイベントは 1 件にまとめて新しいほうの reason で起動し、再評価でも自動起動の設定・Auto-Pause・PR の状態を確認する。イベント一覧から削除されたイベントと、マージ・クローズ済みの PR は起動しない。保留・再評価の結果は Recent activity に記録する。保留はメモリ上にのみ持ち、アプリの再起動で失われる（イベントは一覧に残るため手動で起動できる）
- 前の実行のライブログウィンドウが開いている間に起動したレビューのウィンドウを、これまでは表示しなかったが、そのウィンドウが閉じた後に起動順で表示するようにした（#339）。セッションの出力はウィンドウを開くまで保持されるため失われない

## [0.10.1] - 2026-09-16

Codex の Auto-Pause 誤発動、GitHub API のレート制限消費、呼出元キャンセルの誤変換などを修正したパッチリリースです。

### Changed

- CI の NuGet cache を restore と保存に分離し、`build-and-test` だけが restore 完了後に保存することで、lint / security-scan の重複保存を削減した（#220）
- headless E2E の scenario manifest から、使われていない `components.squirrel-notifier`（`0.9.0` のまま更新されていなかった）を削除した（#325）。`docs/windows-integration-e2e.md` に、`components` は fixture が再生する外部コンポーネントの契約 version 専用であることを明記した
- `McpSubscriptionService` の依存サービス待ちについて、経過時間の計測と待機の遅延を `TimeProvider` 経由にした（#332）。既定は `TimeProvider.System` のままで挙動は変わらない。これにより、mcp-gateway の起動待ちから購読が復帰する経路（復帰後に待機予算とリトライ回数が数え直されることを含む）を、実時間の 5 秒待機に依存しないテストで固定した

### Fixed

- Codex の Luna Reserve Weekly 枠（bucket `base_model_inference`）の枯渇だけで Auto-Pause が発動していた問題を修正した（#335）。Auto-Pause は通常枠（bucket `codex` の primary / secondary）の使用率だけを判断材料にし、判定は bucket ID と window slot の組み合わせで行う（表示名や `windowDurationMins` には依存しない）。予約枠は情報表示のみに使い、自動モデル切替・フォールバック・consume 系 API の呼び出しには使わない。あわせてレートリミットの表示を `Codex — 5時間制限（全モデル）` / `Codex — Weekly制限（全モデル）` / `Codex — Luna Reserve Weekly制限（Luna専用・Auto-Pause対象外）` のようにサービス名と用途が分かる形にし、エージェント表示名を `Claude Code` / `Antigravity (agy)` / `Codex` へ揃えた（`settings.json` に保存される ID は変更なし）。ライブログのゲージは判定対象の枠を既定選択する。メイン UI の「レートリミット状態」一覧とレートリミットのリマインダー通知にもサービス名を含める（`Codex — Luna Reserve Weekly制限（…）`。MCP の `ratelimit://` リソース由来の枠は URI が出所を示すため従来どおりラベルのみ）
- マージ・クローズ済み PR のレビューイベント自動片付けが、イベント数に比例して未認証 GitHub API（IP あたり 60 req/h）を消費し、状態取得と更新チェックを失敗させ得る問題を修正した（#322）。v0.9.0 の既知の問題として挙げていたもの。照会を PR 単位にまとめ、定期巡回とウィンドウ表示時の照会を任意の 1 時間で最大 30 回に抑え、最後に照会した時刻が古い PR から順に確認する。403 / 429 で再開時刻（`retry-after` または `x-ratelimit-reset`）を受け取った場合はその時刻まで照会を止め、レビュー起動直前の確認は照会せずに許可してログに残す
- mcp-gateway へのログイン成功後の再購読要否を、ログイン開始時ではなく完了時点の購読状態で判定するように修正した（#323）。device flow の途中で購読が Running へ復帰した場合に不要な再購読と「購読を再開しました」表示が出る問題と、途中で Error / Stopped になった場合に再購読されず手動レビュー開始を再試行できない問題を解消する
- ウィンドウアイコンとして読み込んだ非共有 HICON を解放していなかった問題を修正した（#324）。`WindowIconService` が読み込みに成功したハンドルを所有し、ウィンドウ close 後に `DestroyIcon` で 1 回ずつ解放する。あわせて、`docs/mainwindow-responsibility-inventory.md` の Win32 境界表から #290 で移動済みの項目を除き、行番号を現行ソースへ同期した
- `RateLimitRefreshCoordinator` と `ReviewStartCoordinator` が、呼出元のキャンセルを取得エラーの警告・起動失敗に変換していた問題を修正した（#333）。`CancellationToken` がキャンセルされた場合は残りのエージェント・URI の取得を打ち切って `OperationCanceledException` を伝播させ、`ReviewStartCoordinator` は再入抑止を解除して次の起動を受け付ける。HTTP のタイムアウト等、呼出元がキャンセルしていない `OperationCanceledException` は従来どおり取得エラー・起動失敗として扱う。現在の呼出元（`MainWindow`）は `CancellationToken.None` を渡しているため表示上の挙動は変わらない
- GitHub API へ送る User-Agent の version が、PR 状態の照会では `0.8`、更新チェックでは `3.0` に固定されていた問題を修正した（#325）。どちらも実行中アセンブリの version（例: `Squirrel-Notifier-WinUI3/0.10.0`）を送る。呼出元が User-Agent を設定済みの場合は上書きしない

## [0.10.0] - 2026-09-14

セッション resume の実装と Phase 1 headless E2E の追加により、レビュー起動の継続性と検証可能性を高めたリリースです。

### Added

- ReviewLauncherService の ClientAssigned / ParsedFromOutput session resume 境界を、実 dummy process と一時 settings で検証する Phase 1 headless E2E と、cleanup・artifact secret scan の entrypoint を追加した（#307）

- Settings の launcher セクションに、既定 off のセッション resume トグル、reviewer / reviewed 別の resume 引数テンプレート、対応状態表示を追加した。resume 適用・不能理由を短縮 session ID だけでログへ記録し、resume 失敗時は保存情報の破棄と次回の新規起動をライブログで可視化する（#305）
- 既定で無効な `SessionResumeEnabled` gate のもと、claude / copilot の新規セッションへ D 形式 UUID を渡し、成功・キャンセル・タイムアウト後の再起動では保存済みセッションを resume する起動経路を追加した。resume 失敗時は保存情報を破棄し、同一実行内では自動 retry しない（#304）
- codex / agy の既定出力を構造化形式へ切り替え、D 形式 UUID の session ID を抽出して次回の resume 起動へ引き継ぐようにした。既知の agent response は人間向けライブログへ展開し、未知 event・不正な ID・欠落した ID は安全にフォールバックする（#306）

### Changed

- Settings 入力の初期化中・プリセット適用中の保存抑止と LiveLog / AutoReview の toggle 永続化を `SettingsInputCoordinator` へ抽出し、`MainWindow.xaml.cs` には UI 値の読み取りと結果反映だけを残した（#262、#286）
- レビュー通知のポップアップ利用可否、表示失敗時のログ記録とバルーン通知フォールバックを `ReviewNotificationCoordinator` へ抽出し、`MainWindow.xaml.cs` にはトレイUIの接続だけを残した（#286）
- コピー通知の文言・表示期限・再表示時のキャンセルを `CopyFeedbackCoordinator` へ抽出し、`MainWindow.xaml.cs` には InfoBar 反映と UI スレッド配送だけを残した（#262）
- `MainWindow.xaml.cs` の残存責務を棚卸しし、責務境界・検証資産・後続の抽出計画を文書化した（#285）。行数とカバレッジは抽出結果を観測する指標として扱い、数値の達成自体は目的としない
- `MainWindow.xaml.cs` のURL起動を既存の `IUrlOpener` に委譲し、URL経路のプロセス起動をUIコードから分離した（#286）
- `MainWindow.xaml.cs` のログフォルダー起動を `IFileOpener` に委譲し、フォルダー経路のプロセス起動をUIコードから分離した（#286）
- `MainWindow.xaml.cs` のウィンドウアイコン設定を `WindowIconService` に委譲し、アイコンファイルの I/O と Win32 境界を UI コードから分離した（#286）
- `MainWindow.xaml.cs` のクリップボード設定を `IClipboardService` に委譲し、Windows API への直接依存を UI コードから分離した（#286）
- レビュー通知の概要文を `ReviewNotificationFormatter` へ抽出し、ポップアップとバルーンで同じ文言規則を共有する（#286）
- 購読状態に応じたトレイ表示、エラー通知の一回制御、認証 InfoBar の表示判断を `SubscriptionStateCoordinator` へ抽出した（#262、#286）
- トレイメニューの選択コマンド振り分けを `TrayCommandCoordinator` へ抽出し、`MainWindow.xaml.cs` にはメニュー表示と委譲だけを残した（#262、#286）
- ウィンドウ終了要求の冪等性、イベント購読解除、UI所有リソース破棄と `Close()` の順序を `WindowLifecycleCoordinator` へ抽出した（#262、#286）
- レートリミット通知予約の Schedule / Cancel 分岐と表示状態同期を `RateLimitReminderCoordinator` へ抽出した（#262、#286）
- レートリミット監視対象の変更抑止・ID収集・設定永続化を `RateLimitAgentMonitoringCoordinator` へ抽出した（#262、#286）
- Recent activity のログ保持上限と最古行の削除を `LogEntryCollectionCoordinator` へ抽出した（#262、#286）
- Recent review events の表示順、保持上限、最古イベントの追放と削除を `ReviewEventCollectionCoordinator` へ抽出した（#262、#286）
- レビューイベントの一覧追跡、終了済み PR の除外、自動起動呼び出しの順序を `ReviewEventProcessingCoordinator` へ抽出し、`MainWindow.xaml.cs` には実行ウィンドウと通知表示の UI 境界を残した（#262、#286）
- レビュー登録の PR 入力検証、登録結果の分類、理由一覧と表示メッセージを `ReviewRegistrationCoordinator` へ抽出し、`MainWindow.xaml.cs` には UI 反映だけを残した（#262、#286）
- Settings の Gateway URL 自動検出と既知／MCP 取得 Resource URI の選択を `SettingsCoordinator` へ集約し、`SettingsInputParser` の重複除去を通じて `MainWindow.xaml.cs` には Dialog の生成と結果反映だけを残した（#262、#286）
- mcp-gateway の device flow ログインについて、イベント購読、キャンセル、Opened 前のクローズ保留、結果適用を `GatewayLoginWorkflowCoordinator` へ移し、`MainWindow.xaml.cs` には Dialog の生成、DispatcherQueue 配送、UI 反映だけを残した（#262、#286）
- エージェント実行ウィンドウの参照保持とクローズ時の状態解除を `AgentExecutionWindowCoordinator` へ抽出し、`MainWindow.xaml.cs` にはウィンドウ生成と表示の UI 配線だけを残した（#262、#286）

## [0.9.0] - 2026-09-11

v0.8.0 から MainWindow の責務分離を進め、更新チェックの失敗表示とレビューイベントの整理を改善したリリースです。

**主な変更**

- 更新チェックの結果解釈を `UpdateCheckCoordinator` へ抽出し、通信失敗や不正なリリース情報を「最新版」と区別するようになりました（#268）。手動実行時は原因を表示し、起動時はログへ記録します
- 自動起動、設定、レートリミット、レビュー起動、Gateway ログインなどの判断を Coordinator へ分離し、MainWindow の UI 配線を薄くしました（#263〜#268）
- マージ・クローズ済み PR のレビューイベントを定期的に確認し、Recent review events から自動的に片付けるようになりました（#276）。状態取得に失敗した場合はイベントを保持してログに記録します
- Settings の入力レイアウトと、XML ドキュメントコメントの `cref` 検証を改善しました（#271、#274）

**必要な構成**

v0.8.0 から変更ありません。mcp-resource-subscriber v0.6.0 以降 / thread-owl v0.4.0 以降 / review-raven v0.2.0 以降 / mcp-gateway v0.10.0 以降と組み合わせて動作します。

**既知の問題**

更新チェックとレビューイベント自動片付けは常時動作しますが、Windows GUI E2E は未実施です。実機で利用する際は、まず在席時に動作を確認してください。GitHub API は未認証の公開 API のため、非公開リポジトリの PR 状態は取得できず、該当イベントは一覧に残ります。また、イベント数が多い場合は未認証 API の上限（IP あたり 60 req/h）に達し、状態取得と更新チェックが一時的に失敗することがあります。その場合はイベントを保持してログに記録し、手動の更新チェックでは失敗を表示します。Issue #268 は更新ダイアログの実機確認が完了するまで継続します。

### Fixed

- 更新チェックの通信失敗・不正なリリース情報を「最新版」と誤表示しないようにした（#268）。手動実行時は原因を表示し、起動時はログに記録する。結果解釈、スキップ設定、ダイアログ表示中の再入抑止を `UpdateCheckCoordinator` へ抽出し、MainWindow はダイアログの表示と選択結果の変換だけを担当する。MainWindow は 1,634 行から 1,588 行となり、行数チェックの上限も同じ値へ下げた。
- Settings の Gateway URL 入力と操作ボタンを2段に分け、「ログイン」が右端に切れる問題を修正した（#274）。ボタン段はラベル列も含めた幅を使う

### Added
- Settings・レートリミット・レビューイベント・ログの高さを仕切りで調整できるようにした（#274）。Settings は折りたたみ時に空白を残さず、他の3領域はウィンドウの高さに応じて伸縮する。狭い画面では全体をスクロールできる。調整位置はアプリ起動中のみ保持する
- マージ・クローズ済み PR のレビューイベントを定期的に確認し、Recent review events から自動的に片付けるようにした（#276）。状態取得に失敗した場合はイベントを保持してログに記録し、レビュー起動直前にも終了済み PR を起動しない安全弁を設けた

### Changed
- 自動起動タスクの状態解釈と登録・解除・修復の進行状態を `Services/AutoStartCoordinator.cs` へ抽出した（#268）。登録内容が現在のアプリと一致しない場合は「要修復」として表示し、`MainWindow.xaml.cs` には確認ダイアログと UI 反映だけを残す。`MainWindow.xaml.cs` は 1,679 行から 1,634 行になり、行数チェックの上限も同じ値へ下げた
- 設定画面の入力変換・保存、ランチャープリセット適用、Docker の Gateway 検出、MCP Resource URI 取得を `MainWindow.xaml.cs` から抽出した（#267、epic #262）。入力途中の設定は既存値を保持し、予期しない例外は握り潰さない。`MainWindow.xaml.cs` は 1,793 行から 1,679 行になり、行数チェックの上限も同じ値へ下げた
- コードの置き場所を `AGENTS.md` に明文化し、`*.xaml.cs` の肥大化を検知する行数チェックを追加した（#263、epic #262）。`MainWindow.xaml.cs` が 2,058 行まで肥大化し、判断を持つコードが約 800 行、カバレッジ計測の対象外（`ExcludeByFile` / `codecov.yml` の `ignore`）に置かれていた。codecov の `ignore` は patch ゲートにも効くため、`*.xaml.cs` だけを触る PR は patch coverage の分母が空になり 80% ゲートを素通りする。「ロジックを code-behind に書けばテストを書かずに済む」という逆向きのインセンティブが働いていた。置き場所の基準を「状態と依存を持つか」で定義し、`Helpers/` は状態を持たない型（DI されず入力と出力だけでテストできる）、`Services/` は状態を持つか DI 対象の型とした。`*.xaml.cs` には判断・状態・I/O・文字列の組み立て規則を置かない。除外設定自体は維持する（WinUI 3 の `Window` / `UserControl` はプレーンな xUnit プロセスで instantiate できず、外せば書けないテストのために CI が落ち続けるため）。除外を外すのではなく除外領域を薄く保つ方針
- この基準に従い、`Services/` にあった状態を持たない 8 型を `Helpers/` へ移動した（#263）。`ReviewNotificationPolicy` / `ReviewAutoStartPolicy` / `RateLimitFreshnessPolicy` / `ProgressEventParser` / `RateLimitStatusParser` / `ClaudeStreamJsonEventExtractor` / `ReviewEventParser` / `ReviewEventParseResult` とそれぞれのテスト。既存の `Helpers/` 21 件はすべて基準を満たしているため移動していない。型の実装は変更していない
- 型の移動にあわせて `Services/RateLimitFileService.cs` のドキュメントコメントの `cref` を `Helpers.RateLimitStatusParser` へ修正した（#263）。通常ビルドは `GenerateDocumentationFile` が無効なため、解決不能な `cref` があっても CI・テスト・`dotnet format` はすべて緑のまま通る。この検知手段の不在は #271 で別途扱う
- レビュー起動の手続きと分岐を `Services/ReviewStartCoordinator.cs` へ抽出した（#264、epic #262）。多重起動の抑止（起動中フラグと `IsRunning` の二段ガード）・Auto-Pause（#147）の評価と手動 / 自動での分岐・レートリミット snapshot の取得・セッション生成・自動起動（#254）の判定と記録が `MainWindow.xaml.cs` にあり、カバレッジ計測の対象外だった。起動可否と理由を `ReviewStartResult` で返し、`ContentDialog` の表示とライブログウィンドウの生成だけを code-behind に残す。Auto-Pause override の確認は delegate として受け取る（確認ダイアログの表示中も起動中フラグを保持する必要があり、二相 API では #147 で修正した ContentDialog 多重表示が再発するため）。挙動は変えていない。`MainWindow.xaml.cs` は 2,058 行から 1,964 行になり、行数チェックの上限も同じ値へ下げた
- Auto-Pause 関連 InfoBar（#147 / #233）の文言組み立てを `Helpers/AutoPauseInfoBarFormatter.cs` へ抽出した（#264）。`InfoBar` への代入は code-behind に残る
- mcp-gateway の device flow ログイン（#183）の進行状態と結果解釈を `Services/GatewayLoginCoordinator.cs` へ抽出した（#265、epic #262）。多重ログインの抑止・Gateway URL の検証・`McpLoginResult` から「InfoBar を閉じるか / 購読を再開するか / どのダイアログを出すか」への変換・device flow の承認情報のうち表示するフィールドの判断が `MainWindow.xaml.cs` にあり、カバレッジ計測の対象外だった。認証処理そのものは従来どおり `McpLoginService` の責務で、`ContentDialog` の組み立て・クリップボード・`DispatcherQueue` マーシャリング・ダイアログのクローズ競合処理は code-behind に残る。挙動は変えていない。`MainWindow.xaml.cs` は 1,964 行から 1,947 行になり、行数チェックの上限も同じ値へ下げた
- `scripts/check-code-behind-size.ps1` を追加し、CI の `lint` ジョブと lefthook の pre-commit で実行するようにした（#263）。ファイルごとの行数上限を現在の実測値に設定する ratchet 方式で、抽出が進んだら上限も下げる。上限を超える追加は同じ PR で上限を引き上げれば通るが、無意識には増やせない。上限が未登録の `*.xaml.cs` を追加した場合も失敗する。行数は空行を含む物理行数で数える（`Measure-Object -Line` は空行を数えず、エディタや `wc -l` が示す行数と食い違うため）
- XML ドキュメントコメントの `cref` 解決を通常ビルドで検証するようにした（#271）。`GenerateDocumentationFile` が無効なあいだは解決不能な `cref` があっても CS1574 が発生せず、#263 で型を `Services/` から `Helpers/` へ移動した際に壊れた `cref` が CI・`dotnet build -c Release`・`dotnet format`・全テストを緑のまま通り抜けていた。epic #262 では型の移動を伴う抽出が続くため、同じ壊れ方を機械的に検知する。`lint` ジョブへ専用ビルドを足すのではなく `build-and-test` の既存ビルドで検証する方式を採ったので、CI のジョブもステップも増えない（ローカルの `dotnet build` でも同時に落ちる）。コメント欠落（CS1591）は既に `NoWarn` 済みの StyleCop SA1600 と同じ扱いで対象外とし、生成した XML は `PublishDocumentationFile=false` で publish 出力から除くため、配布物（MSI / zip）の中身は変わらない
- 未解決だった `Helpers/ProcessOutputDecoder.cs` の `cref`（`ProcessStartInfo.StandardOutputEncoding`）を完全修飾名へ修正した（#271）。同ファイルは `System.Diagnostics` を `using` していないため、単純名では解決できない
- レートリミット更新経路を `Services/RateLimitRefreshCoordinator.cs` へ抽出した（#266、epic #262）。監視対象エージェントの列挙と経路別（codex は App Server、それ以外は statusline フックのローカルファイル）の snapshot 取得、取得失敗の分類、旧形式 snapshot（#168）の検出、MCP `ratelimit://` リソースの取得、Auto-Pause gate（#147/#167）の再評価が `MainWindow.xaml.cs` にあり、カバレッジ計測の対象外だった。個々のサービス（`RateLimitSnapshotResolver` / `RateLimitSnapshotService` / `RateLimitFreshnessPolicy`）はテスト済みだったが、それらを束ねて「何を表示し何を警告するか」を決める部分だけが未検証だった。表示する一覧・提示する警告・旧形式の警告文を 1 つの結果型で返し、`ObservableCollection` への反映と `InfoBar` ・ダイアログの表示だけを code-behind に残す。Auto-Pause gate の所有者は #264 と揃えて Coordinator 側に置いた。挙動は変えていない。`MainWindow.xaml.cs` は 1,953 行から 1,793 行になり、行数チェックの上限も同じ値へ下げた
- レートリミット更新でユーザーへ提示する文言の組み立てを `Helpers/RateLimitAlertFormatter.cs` へ抽出した（#266）。codex の取得不可理由の出し分け（#174）・statusline 未拡張の案内・読み取り失敗・旧形式 snapshot の警告を持つ

## [0.8.0] - 2026-09-07

v0.7.0 で「既知の問題」として挙げた 5 件をすべて解消し、あわせてレビューサイクルの自動化を一歩進めたリリースです。

**主な変更**

- review event を受信した時点で reviewer 側エージェントを自動起動できるようになりました（#254）。設定「レビュー自動開始」で有効にすると、キューに載った PR のレビューがクリックなしで始まります。**既定は無効**で、無効時の挙動は従来と変わりません。無人で起動するため、Auto-Pause 中と他のレビュー実行中は自動起動せず、理由を「Recent activity」に記録します
- 起動時に稀に異常終了する問題を修正しました（#229）。トレイポップアップ用 Window の生成を XAML ロードの外へ移し、失敗しても通知をバルーンへフォールバックするようにしています
- PC 起動直後（Docker / mcp-gateway の初期化前）でも購読が自動復帰するようになりました（#236）。接続拒否のときだけ 5 秒間隔・上限 5 分で待機し、待っても解決しない認証・DNS・TLS のエラーは従来どおり早期に確定します
- メイン画面の「Recent activity」が最新行へ自動スクロールするようになりました（#232）。過去ログを読むために上へスクロールしている間は引き戻しません
- キューが空のときに約 60 秒ごとに出ていた誤った警告が出なくなりました（#230）
- `.cmd` / `.bat` 形式のランチャーの出力が文字化けしなくなりました（#231）
- ランチャーの引数を編集して「カスタム」になったスロットでも Auto-Pause が機能するようになりました（#233）。あわせて、Auto-Pause の対象外になっているスロットをメイン画面に表示するようにしました

**必要な構成**

v0.7.0 から変更ありません。mcp-resource-subscriber v0.6.0 以降 / thread-owl v0.4.0 以降 / review-raven v0.2.0 以降 / mcp-gateway v0.10.0 以降と組み合わせて動作します。

**既知の問題**

v0.7.0 で挙げた 5 件（#229 / #230 / #231 / #232 / #233）はすべて解消しました。未修正の既知の問題はありません。

ただし、新規機能である「レビュー自動開始」（#254）は実機での E2E 検証を行っていません。`MainWindow.xaml.cs` はカバレッジ計測の対象外のため、自動起動の経路は単体テストの範囲外です。有効にする場合は、まず在席時に動作を確認してください。

### Added
- review event の受信時に reviewer 側エージェントを自動起動する設定「レビュー自動開始」を追加した（#254）。従来は queue に event が載ってから起動まで必ずユーザーのクリックが 1 回挟まり、席を外しているとレビューサイクル全体が止まっていた。起動判断は実質的に定型（キューに載った＝レビューする）のため、opt-in で自動化できるようにした。**既定は無効**で、無効時の挙動は従来と完全に同じ（通知のみ）。起動経路は「レビューする」と同じ `ExecuteReviewAsync` を再利用し、自動起動専用の経路は作らない。無人で走るため、Auto-Pause（#147）が Paused のときは強行確認ダイアログを出さずに見送り、別のレビューが実行中のときも起動しない。見送った理由・自動起動した事実・自動起動時のエラーはいずれも「Recent activity」に記録する。見送ったイベントはイベント一覧に残るため手動起動で拾える（実行終了後の自動リトライは行わない）。自動起動したイベントの通知は「自動でレビューを開始しました」と文言を変え、押しても同時実行抑止で弾かれるだけの「レビューする」ボタンを出さない。イベント受信から起動可否までの判定は `ReviewAutoStartPolicy` として UI から切り離した
- Auto-Pause の対象外になっているランチャースロットをメイン画面に表示するようにした（#233）。command がどのプリセットとも一致しない場合や、レートリミットを取得できないエージェント（copilot）が設定されている場合、危険水域でも新規起動は停止されないが、これまで UI には何の表示も出ずユーザーが気づけなかった

### Fixed
- メイン画面の「Recent activity」が最新行へ自動スクロールするようになった（#232）。`OnLogAppended` は行を追加するだけで `ScrollIntoView` に相当する処理を持たず、リストは常に起動直後の数行を表示し続けていた。データは追加されているのにビューが動かないため、「Recent activity」という名前に反して現在の動作状況が一切見えなかった。ただし無条件追従にはせず、`LogFollowPolicy` が ScrollViewer の位置から判定して**末尾付近にいるときだけ**追従する。ユーザーが過去ログを読むために上へスクロールしている間は引き戻さず、末尾へ戻れば追従が再開する。判定は行を追加する前の位置で行う（追加後は `ScrollableHeight` が伸び、末尾にいた状態が末尾付近でなくなるため）。ライブログウィンドウ側（`AgentExecutionWindow`、現状は無条件追従）の挙動を揃えるかは別途判断する
- 空のレビューキュー（`[]`）を「Malformed or unsupported」警告として記録しなくなった（#230）。`ProcessReviewEventPayloadAsync` はパース結果が 0 件であることだけを見て一律に不正 payload と扱っていたため、**キューに候補が無いという最頻の正常状態**が、再購読サイクルごと（既定 60 秒）に警告として記録され続けていた。1 日あたり 1,400 行以上の偽警告がログを占め、実際に payload が壊れたときの警告が意味を失っていた。`ReviewEventParser.Parse` が `ReviewEventParseResult` を返すようにし、「解釈できて 0 件（空キュー）」と「JSON として解釈できない・想定スキーマから 1 件も構築できない」を `Status` で区別する。併せて、毎サイクル生 payload を再掲していた `InitialText payload received: []` も、イベントが 1 件以上あるときだけ記録するようにした
- `.cmd` / `.bat` ランチャーの出力が文字化けする問題を修正した（#231）。`cmd.exe` は自身のメッセージ（「内部コマンドまたは外部コマンド…」等）を OEM コードページで書き出すが、その先で起動される実エージェントは UTF-8 を書き出すため、1 本のハンドルに 2 種類のエンコーディングが混在する。読み取り側が UTF-8 固定だったため、**失敗時に原因を示す唯一のメッセージが読めなくなっていた**。`ReviewLauncherService` は `Encoding.Latin1` でストリームを開いてバイト値を保存したまま行に分割し、`ProcessOutputDecoder` が行ごとに UTF-8 として厳密にデコードして、不正バイト列だった行のみ OEM コードページで再デコードする。妥当な UTF-8 は往復して元の文字列に戻るため、UTF-8 のみを出力するネイティブ実行形式の経路は影響を受けない
- ランチャーの引数を編集して「カスタム」になったスロットでも Auto-Pause が機能するようにした（#233）。`ResolveLauncherRateLimitAgentId` はプリセット ID からのみ `rateLimitAgentId` を解決していたため、コマンドが `claude` のままでも引数を 1 つ足しただけでプリセット判定が `custom` に落ち、そのスロットのレートリミット保護が黙って外れていた。プリセット ID で解決できない場合は command 一致（`LauncherAgentCatalog.FindByCommand`）へフォールバックする。引数のカスタマイズ（モデル指定・権限フラグ・追加スキル指定など）はごく一般的な運用で、実行されるエージェントは変わらない。なお progress event 対応度（#151）は `--output-format stream-json` の有無に依存するため、このフォールバックの対象外とする
- 起動時に `TaskbarIcon.TrayPopup` の代入が失敗してプロセスが異常終了する経路をなくした（#229）。H.NotifyIcon 2.5.0 の `TrayPopup` セッターは同期的に専用 Window（HWND + AppWindow + presenter 設定）を生成する。これを XAML に書くと `MainWindow.InitializeComponent()` の最中、すなわち MainWindow 自身の構築が終わる前に別 Window を作ることになり、cold start では HRESULT が返って `XamlParseException` としてプロセスが落ちる。代入を `MainWindow.AttachTrayPopup()` へ移し、XAML ロードの外で行うことで失敗を捕捉できるようにした。失敗した場合はログへ記録してレビュー通知をバルーン通知へフォールバックする。#199 で入れた防御は `ShowTrayPopup` 時点のもので、XAML ロード時の失敗はその外側にあった
- トレイポップアップ用 Window に owner window が設定されるようになった（#229）。`TaskbarIcon` は自身の `Loaded` ハンドラでトレイアイコンを生成し、そこで初めて `TrayIcon.WindowHandle` が確定する。XAML ロード時点ではまだ 0 のため `CreateTrayPopupWindow` の `SetOwnerWindow` が黙ってスキップされていた。代入を `TrayIcon.Loaded` 後へ移して解消した

### Changed
- mcp-gateway が未 Ready のときに購読を待機してから確定エラーにするようになった（#236）。PC 起動時（ログイン時）の自動起動では、Docker / WSL2 / mcp-gateway コンテナの初期化が終わる前に接続を試みるため接続拒否になる。従来は指数バックオフ 5 回（合計約 31 秒）で打ち切って `Error` に遷移し、購読が止まったまま復帰しなかった。新しい `SubscriptionRetryPolicy` は失敗をクラス分けし、接続拒否（`fetch failed` / `ECONNREFUSED`）だけは 5 秒間隔・上限 5 分で待機する。待機中は `Error` に遷移せず、状態表示に「mcp-gateway の起動を待機中... (経過 s / 上限 s)」を出す。待っても解決しないエラー（認証・404 等）は従来どおり指数バックオフで早期に確定させるため、設定不備の検知が遅くなることはない。待機は起動直後に限定せず接続拒否全般に適用するため、Docker Desktop の再起動やコンテナ再作成中も自動復帰する。併せて、mcp-resource-subscriber がネットワーク失敗時に返す `CONNECTION_REFUSED` / `TLS_CERT_UNTRUSTED` / `DNS_LOOKUP_FAILED` を構造化 ErrorCode として明示分類した。undici はいずれも `fetch failed` として包むため、legacy 文字列判定に落とすと TLS 証明書不信頼（`NODE_EXTRA_CA_CERTS` 未設定など）や DNS 解決失敗まで接続拒否と同じ扱いになり、5 分待たされたうえに原因を示さないメッセージが出ていた。待機対象は `CONNECTION_REFUSED` のみとし、TLS・DNS はそれぞれ対処方法を示すメッセージで早期に確定させる
- `H.NotifyIcon.WinUI` の prerelease 採用理由を `Directory.Packages.props` の実態へ合わせた（#229）。コメントは「beta を明示的に採用する」と書かれたまま、実際の指定は Renovate が更新した `2.5.0-dev.2` になっていた。2.5.0 の正式版は未リリースで prerelease チャンネルの最新が dev.2 のため、beta.1 へ戻さず dev.2 を採用する方針を明記した

## [0.7.0] - 2026-08-26

MCP プロトコル `2026-07-28` へ移行したリリースです。基盤側のサーバー（thread-owl・review-raven）は既に旧プロトコルの接続を拒否しているため、**本リリースへの更新が必要です**。v0.6.0 のままでは購読・レビュー登録とも接続できません。

**主な変更**

- MCP プロトコル `2026-07-28` へ移行しました（#238、横断 tracker: thread-owl#165）。購読は session を持たない stateless な往復になり、`Mcp-Session-Id` を送出しなくなりました
- 未移行のサーバーへ接続したとき、旧プロトコルへ黙って降格せず明示的に失敗するようになりました
- `server/discover` の probe timeout を廃し、接続全体の上限を `InitializationTimeout`（既定 60 秒）に一本化しました。`localhost` が IPv6 に解決される環境で接続確立に 20 秒以上かかり、ネゴシエーションが必ず失敗していた問題が解消します
- mcp-resource-subscriber v0.6.0 で新設された ErrorCode を診断できるようになり、「予期しないエラー」としか表示されなかった失敗の原因が分かるようになりました

**必要な構成**

本リリースは以下のバージョン以降と組み合わせて動作します。いずれか一つでも古いと接続に失敗します。

| コンポーネント | 必要バージョン |
|---|---|
| mcp-resource-subscriber | v0.6.0 以降 |
| thread-owl | v0.4.0 以降 |
| review-raven | v0.2.0 以降 |
| mcp-gateway | v0.10.0 以降（透過契約がテストで保証された版） |

**既知の問題**

v0.6.0 から引き続き未修正です。次回以降で対応します。

| Issue | 内容 | 回避策 |
|---|---|---|
| [#229](https://github.com/scottlz0310/squirrel-notifier/issues/229) | 起動時に稀（27 回中 1 回）に異常終了することがある | トレイアイコンが出ていない場合は再起動してください |
| [#233](https://github.com/scottlz0310/squirrel-notifier/issues/233) | ランチャー設定を編集して「カスタム」になると Auto-Pause が無効になる（警告表示なし） | レートリミット保護が必要な場合はプリセットのまま使用してください |
| [#231](https://github.com/scottlz0310/squirrel-notifier/issues/231) | `cmd` / `bat` 形式のランチャーの出力が文字化けする | 終了コードは正しく表示されます。詳細は `winui3.log` を参照してください |
| [#230](https://github.com/scottlz0310/squirrel-notifier/issues/230) | キューが空のとき、約 60 秒ごとに誤った警告がログへ出力される | 動作への影響はありません |
| [#232](https://github.com/scottlz0310/squirrel-notifier/issues/232) | メイン画面の「Recent activity」が最新行へ自動スクロールしない | リスト内を手動でスクロールすると最新行を確認できます |

### Changed
- `ModelContextProtocol.Core` を 1.4.1 から 2.2.0 へ更新し、MCP プロトコル `2026-07-28` へ移行した（#238、横断 tracker: thread-owl#165）。`McpResourceProbe` は `McpClientOptions.ProtocolVersion` を `2026-07-28` に固定する。未指定にすると SDK は `server/discover` に応答しないサーバーへ `initialize` handshake で自動降格し、旧プロトコルでの接続を成功として返すため、降格したこと自体を呼び出し側から観測できない。基盤全体で legacy 経路を残さない方針（thread-owl v0.4.0 は legacy を reject 済み）に合わせ、未移行サーバーへの接続は降格せず失敗させる。この移行により、resource の取得は session を持たない stateless な往復になり、`Mcp-Session-Id` を一切送出しなくなった
- `server/discover` の probe timeout を無効化し、接続全体の上限を `InitializationTimeout`（既定 60 秒）に一本化した（#238）。SDK 既定の 5 秒は legacy へ素早く降格するための値であり、降格先を持たない本 probe では「接続が遅いだけ」を「サーバーが discovery 非対応」と誤断させるだけになる。Gateway URL のホスト名が IPv6 に解決される環境（`localhost` など）では接続確立に 20 秒以上かかるため、既定値のままではネゴシエーションが必ず失敗していた
- MCP 接続に失敗したときのメッセージに、プロトコルネゴシエーション失敗の分類を追加した（#238）。ネゴシエーション失敗は「接続先が未対応」「認証が通っていない」「エンドポイントに到達できない」を SDK 側で区別できないため、断定せず確認すべき箇所（Gateway URL・`MCP_PROBE_AUTH_TOKEN`・各サーバーのバージョン）を提示する

### Removed
- `SubscriptionResult` から `subscribed` / `unsubscribed` を削除した。MCP `2026-07-28` には subscribe / unsubscribe RPC が存在せず、subscriber v0.6.0 は両フィールドを出力しない（購読の成立は `listenAcknowledged`、解除は stream を閉じることで表現される）。いずれもロジックからは参照されていなかった

### Fixed
- MCP のテスト境界を再設計した（#238）。`initialize` 前提の手書き HTTP handler が MCP のプロトコルライフサイクルを複製しており、SDK 更新のたびに乖離していた。公式 SDK のサーバー実装をインメモリで動かす fixture へ置き換え、テストを「resource の振る舞い」「認証ヘッダー」「プロトコル互換性」「メッセージ分類」に分割した。未知のメソッドへ `204 No Content` を返す曖昧な fixture の挙動は廃止した
- mcp-resource-subscriber v0.6.0（MCP `2026-07-28`）で新設された ErrorCode を診断できるようにした。`SUBSCRIPTION_DISCONNECTED` / `SUBSCRIPTION_CLOSED` / `SUBSCRIPTION_NOT_HONORED` / `PROTOCOL_UNSUPPORTED` はホワイトリスト外だったため、原因の分からない「予期しないエラー」として表示されていた。これらの経路は ErrorCode が stdout の JSON にのみ乗り stderr が空になるため、legacy 文字列マッチングでは何も判定できない
- レビュー登録が exit code 3 で失敗したとき、原因を切り分けて表示するようにした。subscriber v0.6.0 は tools/call 自体の拒否（`TOOL_REQUEST_REJECTED`、不明なツール名・不正な引数）と protocol negotiation 失敗（`PROTOCOL_UNSUPPORTED`）も exit 3 で返すが、いずれも「通信エラーが発生しました。Gateway URL や mcp-resource-subscriber の設定を確認してください」と案内していた

## [0.6.0] - 2026-08-01

購読の開始・レビュー登録まわりを中心に、運用で詰まっていた箇所をまとめて解消したリリースです。アプリ内から mcp-gateway へログインできるようになり、購読が止まっている状態でもレビュー登録の導線が破綻しなくなりました。あわせてトレイまわりのクラッシュ・テーマ追従・エージェント起動時の作業ディレクトリなど、実機で見つかった不具合を修正しています。

**主な変更**

- アプリ内から mcp-gateway の初回認証（device flow）を実行できるようになりました（#183）
- 購読停止中にレビューを登録すると、購読の開始を確認してから enqueue するようになりました（#209）
- アプリ停止中に queue へ入った既存のレビュー候補も、購読開始時に通知されるようになりました（#210）
- レビューイベント受信時にアプリが異常終了する問題を修正しました（#199）
- トレイの右クリックメニューがダークテーマに追従し、購読状態に応じて活性制御されるようになりました（#202）

**既知の問題**

本リリース時点で未修正の問題があります。次回以降で対応します。

| Issue | 内容 | 回避策 |
|---|---|---|
| [#229](https://github.com/scottlz0310/squirrel-notifier/issues/229) | 起動時に稀（27 回中 1 回）に異常終了することがある | トレイアイコンが出ていない場合は再起動してください |
| [#233](https://github.com/scottlz0310/squirrel-notifier/issues/233) | ランチャー設定を編集して「カスタム」になると Auto-Pause が無効になる（警告表示なし） | レートリミット保護が必要な場合はプリセットのまま使用してください |
| [#231](https://github.com/scottlz0310/squirrel-notifier/issues/231) | `cmd` / `bat` 形式のランチャーの出力が文字化けする | 終了コードは正しく表示されます。詳細は `winui3.log` を参照してください |
| [#230](https://github.com/scottlz0310/squirrel-notifier/issues/230) | キューが空のとき、約 60 秒ごとに誤った警告がログへ出力される | 動作への影響はありません |
| [#232](https://github.com/scottlz0310/squirrel-notifier/issues/232) | メイン画面の「Recent activity」が最新行へ自動スクロールしない | リスト内を手動でスクロールすると最新行を確認できます |

### Added
- 購読開始時に subscriber が返す `InitialText` を処理し、アプリ停止中や別経路から queue に登録された既存のレビュー候補を新しい notification が届く前に通知できるようにした（#210、epic #185）。`FinalText` と同じ parse・重複排除・通知・キャッシュ保存経路を使うため、両方に含まれる同一候補やキャッシュ復元済みの候補は再通知しない。`InitialText` が空または不正 JSON の場合は購読を失敗させず、正常な待機満了後も再購読を継続する
- 購読停止中の手動レビュー登録を「購読開始 → `Running` 確認 → enqueue」の順序へ変更した（#209、epic #185）。`Stopped` / `Error` では enqueue 前に「購読を開始して登録／キャンセル」を確認し、開始失敗・タイムアウト・キャンセル時は queue を変更しない。順序制御は `ReviewRegistrationService` に集約し、確認待ちを含む一連の操作を直列化して多重クリックによる重複 enqueue を防止する。認証要求は既存の `AuthRequiredInfoBar` から mcp-gateway のログイン導線へ接続し、成功ダイアログには画面を閉じても登録済みであることを明示する
- 購読開始の完了を待てる `McpSubscriptionService.StartAsync` を追加した（#208、epic #185）。従来の `Start()` は `void` で購読ループを投げて即座に戻るため、呼び出し側は購読が `Running` に到達したか `Error` で終わったかを知る手段がなく、「購読を開始してからレビューを登録する」導線（#209）を UI 側で実装できなかった。新 API は状態遷移を `StateChanged` だけで観測し（ポーリングしない）、`Started` / `Failed` / `TimedOut` / `Cancelled` を区別した `SubscriptionStartResult` を返す。既に `Running` なら即座に成功を返し、`Starting` 中の多重呼び出しは進行中の開始結果を待って購読プロセスを二重起動しない。停止処理中（`Stopping`）の呼び出しは、新しいループを起動した直後に `StopAsync` の後始末が `State = Stopped` を書き込んで状態と実体が食い違うのを避けるため、開始せずに失敗を返す。この判定は開始可否の確認と `State` / `_stopCts` / `_loopTask` の差し替えを同一の排他区間で行うことで実現しており、`StopAsync` の `Stopping` 遷移も同じロック配下に置いて開始・停止を直列化している（確認と生成が分かれていると、その隙間に停止が割り込んだ場合に停止中の購読ループを起動してしまい、`StopAsync` が新しいループを待ち続ける）。購読ループ側の `Running` / `Error` 遷移にも同じ規約を適用し、停止処理中は状態を書き戻さない（`StopAsync` はロックを解放してから cancel するため、その後にループが `Error` を書き戻すと、通知を受けた側が `Stopping` ガードをすり抜けて新しいループを開始でき、`StopAsync` が捕捉済みの `loopTask` に含まれない実体だけが残る）。タイムアウトは DI 可能（既定 30 秒）。既存の `Start()` 呼び出し経路（起動時の自動開始・Start / Retry ボタン・トレイメニュー）は変更していない。なお mcp-gateway の認証要求はこの結果では表現しない。購読開始の可否は preflight（subscriber の `--help`）だけで決まり、gateway への接続は `Running` 到達後の購読プロセスが初めて行うため、認証要求は購読ループが `Error` へ落ちた時点の `IsAuthenticationRequired` に現れる
- mcp-gateway の初回認証（RFC 8628 device flow）をアプリ内から開始できる導線を追加した（#183）。Settings の Gateway URL 欄に「ログイン」ボタンを、認証エラー時のメイン画面に「mcp-gateway にログイン」ActionButton 付き InfoBar を追加し、設定済みの `SubscriberCommandPath` と `GatewayUrl` を使って `mcp-resource-subscriber --login --url <gateway>` を安全に起動する。OAuth / device flow / token refresh は Squirrel Notifier に再実装せず、subscriber の既存 device flow とトークンキャッシュ（`%LOCALAPPDATA%\mcp-resource-subscriber\tokens.db`）を利用する。subscriber が出力した `verification-uri` を既定ブラウザで開き、ブラウザ起動に失敗しても認証を中断せず、承認 URL と user code をコピー可能な UI で提示する。ログインの進行中・成功・失敗・キャンセル・タイムアウトを区別して表示し、認証成功後に購読が停止中／Error なら再購読を自動で開始する。subscriber 未検出・`--login` 非対応の古いバージョン（v0.3.0 未満）・gateway 到達不可・device flow 拒否は原因を含むメッセージで通知する。アクセストークン・リフレッシュトークン・Authorization ヘッダーは設定・ログ・プロセス引数へ出力しない。プロセス起動・URL 抽出・ブラウザ起動失敗・終了コード・キャンセル・タイムアウトを DI 可能な単体テスト（`McpLoginService` / `DeviceLoginOutputParser`）で検証する。README に GUI / CLI の初回認証手順とトラブルシューティング（トークン優先順位・gateway 再構築後の `--logout` → `--login`・再購読）を追記した

### Changed
- PR CI の壁時計を計測可能にし、重複処理を削減した（#220、epic #184）。品質ゲート（`dotnet format`、build、unit test、coverage 閾値 line / branch / method 各 80%、Roslyn analyzer、StyleCop、Roslynator、SecurityCodeScan、CodeQL、MSI MajorUpgrade 検証）と target SDK / runtime / toolchain は一切変更していない。削減内容は次の 7 点。(1) Chocolatey による Windows SDK install を削除した。これは TFM が `net10.0-windows10.0.22621.0` だった時期の windows-2025 対応で、同じ PR 内で TFM が `10.0.26100.0` へ移行した時点で不要になっていた（`windows-sdk-10.1` は 26100 を提供せず、`WindowsSdkPackageVersion` は NuGet の参照アセンブリで解決される）。(2) solution が `net10.0-windows` のみを対象とするため、`8.0.x` SDK の導入を削除した。(3) NuGet global packages folder を `global.json` / `nuget.config` / `Directory.Packages.props` / project file の hash をキーにキャッシュし、共通の composite action へ集約した。(4) coverage の `dotnet test` を種別ごとの 3 回実行から、`ThresholdType=line,branch,method` による 1 回実行へまとめた。(5) `Code Analysis` step の再ビルドを `Build solution` へ統合した（差分は `TreatWarningsAsErrors` / `RunCodeAnalysis` の指定のみで、両方を 1 回目のビルドへ渡して検出範囲を保つ）。(6) 非推奨の `dotnet-format` グローバルツール導入を削除し、lefthook の pre-commit と同じ SDK 組み込みの `dotnet format` を使うようにした。(7) `pull_request` の後続 push で先行 run を自動 cancel するようにした（`main` / `develop` への push は検証記録を残すため対象外）。あわせて job / step / 壁時計の所要時間を job summary へ記録する `timing-report` job と `scripts/report-ci-timings.ps1` を追加し、baseline と Phase 1 E2E の時間予算を [`docs/ci-wall-clock.md`](docs/ci-wall-clock.md) に文書化した。実測は同一 HEAD の 5 回で中央値 368 秒（baseline 518 秒に対し 29.0% 短縮、warm cache のみでは 355 秒 / 31.5%）。#220 の目標である 30% 短縮には届いていないため、残りの最適化は #220 で継続する。critical path の `security-scan` は CodeQL 関連が約 250 秒を占めるが、`build-mode: none` は XAML codegen 等の生成コード 8,204 LOC と依存パッケージ由来ソースが解析対象から欠落し CodeQL の解析完全性が下がるため不採用とした（検証結果は `docs/ci-wall-clock.md` に記録）
- メイン画面の購読操作ボタンを「購読を開始」「購読を停止」「再試行」に日本語化し、トレイメニューおよび購読開始確認ダイアログと用語を統一した（#211、epic #185）

### Fixed
- トレイの右クリックメニューがシステムのダークテーマに追従せず、購読状態に応じた活性制御もない問題を修正した（#202）。原因は、`TaskbarIcon.ContextFlyout` に置いた XAML `MenuFlyout` が XAML として描画されていなかったことにある。`H.NotifyIcon` は既定の `ContextMenuMode.PopupMenu` でメニューを Win32 のネイティブメニューへ変換して表示するため、`ThemeResource` による配色も `MenuFlyoutItem.IsEnabled` も反映されない。`ContextMenuThemeMode`（`System` / `Dark` いずれも）や `XamlUICommand.CanExecuteRequested` を設定しても実機では効果がなく、`ContextMenuMode.SecondWindow` はメニュー自体が表示されなかった。そこで `MenuActivation="None"` でライブラリ側のメニュー表示を止め、`RightClickCommand` から自前の Win32 ポップアップメニュー（`TrayContextMenu`）を表示するようにした。メニューは表示のたびに現在の購読状態で組み直し、購読中は「購読を開始」を、停止中は「購読を停止」を `MF_GRAYED` で無効化する（メインウィンドウの Start / Stop ボタンと同じ `SubscriptionControlAvailability` の判断を共有する）。テーマ追従は uxtheme の `SetPreferredAppMode(AllowDark)` で有効化し、表示直前に `RefreshImmersiveColorPolicyState` と `FlushMenuThemes` を呼ぶことでアプリ再起動なしにライト／ダークの切り替えへ追従する。これらは非公開の ordinal API のため、呼び出しに失敗しても機能は落とさずライト表示のまま継続する
- subscriber 子プロセスのエラーハンドリング不備 2 件を修正した（#201）。(1) `McpSubscriptionService.PreflightCheckAsync` は subscriber の起動に失敗した場合しか `LastError` を設定せず、起動できて終了コードが非 0 だった場合は空のまま `State = Error` へ遷移していたため、トレイのバルーン通知が「接続エラー: 」とだけ表示され原因を判断できなかった。終了コードと出力の要約（stderr、空なら stdout）を含むメッセージを設定するようにした。(2) `McpLoginService.CheckSubscriberVersionAsync` は `RedirectStandardError = true` としながら stderr を読み出さずに `WaitForExitAsync` を待っていたため、subscriber がパイプバッファ（既定 4KB 程度）を超える stderr を出力すると子プロセスが書き込みでブロックし、バージョン確認が返らなくなりうる状態だった。stderr も読み出し、バージョン判定に失敗した場合はその要約をメッセージへ含める。同一パターンの `EnqueueReviewService.CheckSubscriberVersionAsync` も併せて修正した。UI・ログへ出す出力は `SecretMasker` と `AnsiControlSanitizer` を通す共通ヘルパー `ProcessOutputSummarizer` に集約し、`ReviewLauncherService` の同等実装を置き換えた
- mcp-gateway のログインダイアログが処理完了後も「認証を開始しています...」のまま残る問題を修正した（#200）。`ContentDialog.ShowAsync()` は呼び出し直後には開き終わっておらず、その途中で `Hide()` が到達すると無視されるため、ログインが速く完了するとダイアログが閉じず、ユーザーがキャンセルを押すまで成功・失敗の結果が表示されなかった。`ContentDialog.Opened` までクローズ要求を保留する `DeferredDialogCloseGate` を追加し、開き終わってから閉じるようにした。`DispatcherQueue.TryEnqueue` が失敗した場合はログに記録する。あわせて、値が届く前にラベルだけが並んで何を待っているのか分からなかったため、「承認 URL:」「認証コード:」のラベルを対応する値と同時に表示するようにした
- レビューイベントを受信するとアプリがプロセスごと異常終了する問題を修正した（#199）。`H.NotifyIcon.WinUI 2.4.1` の `TrayPopup` は WinUI3 でも `Popup` を生成して `IsOpen = true` する実装で、生成された `Popup` に `XamlRoot` が設定されないため、表示のたびに `E_UNEXPECTED`（stowed exception `0xC000027B` / 障害モジュール `CoreMessagingXP.dll`）でプロセスが落ちていた。`TrayPopup` が専用ウィンドウ方式へ書き直された `2.5.0-beta.1` を採用し、併せて `TaskbarIcon.TrayPopup` の `<Popup>` ラッパーを外して `ReviewNotificationPopup` を直接ホストするようにした（`Popup` を渡すとライブラリがそれをそのまま採用してしまうため）。通知表示に失敗した場合もプロセスを落とさず、原因をログへ記録したうえでバルーン通知へフォールバックする。`H.NotifyIcon.WinUI` は正式版 `2.5.0` がリリースされ次第、安定版へ戻す
- レビューイベントのトースト通知ボタンが `AppNotificationManager.Register()` 失敗時に反応しない場合がある問題を修正した（#181）。トレイ実装と通知表示を `H.NotifyIcon.WinUI` に統合し、レビューイベントはトレイアイコン付近の `TrayPopup` に「PRを開く」「レビューする」「アプリを開く」ボタンを表示する。従来の `AppNotificationManager` 登録・activation 処理、`Shell_NotifyIcon` / WndProc / 自前コンテキストメニュー、通知無効警告 InfoBar を削除した。左クリックでメイン画面を開く操作、右クリックメニュー、購読状態に応じたアイコン変更、操作不要の標準通知は維持する。`H.NotifyIcon.WinUI 2.4.1` が要求する `WinRT.Runtime 2.2` と整合させるため、Windows SDK .NET 参照は同じ 26100 系の `10.0.26100.84` へ更新した
- `claude` launcher プリセットで実行中の phase 表示（progress event）がライブログウィンドウへ逐次反映されず、セッション終了時にまとめて表示される問題を修正した（#187）。claude の print mode 既定（`--output-format text`）は最終応答しか stdout へ出力しないため、スキルが echo する `@squirrel-progress` マーカーを実行中に取得できなかった。既定引数へ `--verbose --output-format stream-json` を追加し（`-p` + stream-json は CLI 仕様で `--verbose` が必須）、新設の `ClaudeStreamJsonEventExtractor` が stream-json イベントの `tool_result` からマーカーを抽出して既存の progress event contract へ接続する。assistant テキスト（ナレーション・最終応答）は通常ログとして逐次表示し、マーカー以外のツール出力（ファイル全文等）はライブログへ流さない。malformed JSON・未知イベントは生の行を通常ログとして扱い、レビュー実行は失敗させない。既存の未変更 `claude` プリセットは一回限りの migration（`ClaudeStreamJsonMigrated`）で更新し、カスタマイズ済みの command / arguments は変更しない
- AI エージェント起動のコマンド解決と Windows shim の起動規約を、レビュー起動とレートリミット取得で共通化した（#186 の残タスク）。PATH / PATHEXT 解決を共通の `CommandPathResolver` に集約し、launcher 側も PATHEXT に従ってコマンドを解決するようにした。`.cmd` / `.bat` シムは `CreateProcessW` の暗黙の cmd.exe 起動（`ArgumentList` の引用規約と cmd.exe のパース規則が一致せず、引数内のメタ文字が再解釈されうる経路）に頼らず、共通の `AgentProcessStartInfoFactory` が `cmd.exe /d /s /v:off /c` で明示的にラップし、実行パスと各引数を環境変数の引用符内展開で安全に受け渡す。引用符・改行を含み安全に渡せない引数は起動前に明示エラーで拒否する。`.exe` / `.cmd` / `.bat` の実プロセス起動テストと、タスクスケジューラ起動相当の初期 cwd（System32）から dummy agent を起動する回帰テストを追加した
- タスクスケジューラー等から launcher を起動した際に不定な current directory（例: `C:\Windows\System32`）を継承し、Codex の Git repository check や reviewed 側の checkout 操作が失敗する問題を修正した（#186）。reviewer は Settings 配下の専用 workspace、reviewed は Settings の `owner/repo=絶対パス` mapping で解決した Git checkout を明示的な `WorkingDirectory` として起動する。reviewed の mapping 不備・非 Git directory・システム／インストール先 directory はプロセス起動前に拒否する。Codex reviewer 既定引数には `--skip-git-repo-check` を追加し、未変更の旧既定値だけを一回限りで移行する。永続ログには実効 cwd・解決済み executable・実行形式・終了コードと、非ゼロ終了時のマスク済み stderr 要約を残す
- `agy` launcher プリセットが CLI 内部の既定 `--print-timeout 5m` で終了し、squirrel-notifier の Launcher Timeout（既定30分）より先にレビューが失敗する問題を修正した（#180）。reviewer / reviewed の既定引数へ `--print-timeout 30m` を追加し、既存の未変更プリセットは一回限りの migration で更新する。カスタマイズ済みの command / arguments は変更しない

## [0.5.2] - 2026-07-14

### Fixed
- codex レートリミット取得が PATHEXT 非解決で `CommandNotFound` になる問題を修正した（#177）。`CodexAppServerRateLimitClient` は `FileName="codex"` かつ `UseShellExecute=false` で `Process.Start` していたため、npm 経由でインストールされた `codex.cmd` シム環境では Win32 `CreateProcessW` が `.exe` のみを暗黙補完し、ターミナルでは実行できるのに `ERROR_FILE_NOT_FOUND` で失敗していた。PATH / PATHEXT を自前で解決し、`.cmd` / `.bat` が見つかった場合は `cmd.exe /c` 経由で起動するようにした
- 「トースト通知が無効です」という警告文言が誤りだったため、README と InfoBar・トレイバルーン通知の文言を修正した。`AppNotificationManager.Register()` の `Insights.Resource.dll` 読み込み失敗（#169、[microsoft/WindowsAppSDK#6071](https://github.com/microsoft/WindowsAppSDK/issues/6071) — Microsoft 側の self-contained 配布における既知の未解決バグ）はボタン操作（`NotificationInvoked`）の受信にのみ影響し、`AppNotificationManager.Show()` によるトースト表示自体は妨げない。実機ログ・実機確認でも `Register()` 失敗時にトースト自体は表示されることを確認した

## [0.5.1] - 2026-07-14

### Added
- UIスレッド・AppDomain・未observeなTaskの未処理例外をグローバルに捕捉し、`winui3.log` へ記録するようにした（#174）。従来はグローバル例外ハンドラが存在せず、真に未捕捉の例外が発生した場合はログに一切証跡が残らずアプリが終了していた。原因不明の「予期しないエラー」報告の切り分けに必要な最低限の証跡を残す
- 旧形式ステータスライン警告とトースト通知無効警告の InfoBar に `ActionButton` を追加し、それぞれ `docs/statusline-integration.md` と README の既知の制約セクションを外部ブラウザで開けるようにした（#174）。従来は参照先をドキュメント名で案内するのみでクリック導線がなかった
- codex レートリミット取得不可時のエラーメッセージを原因ごとに分離した（#174）。`CodexAppServerRateLimitClient.CaptureWithFailureReasonAsync` が「CLI 未検出」「タイムアウト」「その他（未ログインの可能性を含む）」を区別して返すようにし、`codex` コマンド未インストールやタイムアウトの場合まで一律「ログイン済みか確認してください」と表示していた問題を解消した。JSON-RPC error の code/message は codex CLI バージョンにより変わりうるため、確実に判別できないケースは断定的な理由を出さない。「CLI 未検出」は `Win32Exception.NativeErrorCode` が `ERROR_FILE_NOT_FOUND` / `ERROR_PATH_NOT_FOUND` の場合のみとし、アクセス拒否等コマンド自体は存在するケースを誤って「未インストール」と案内しないようにした

### Fixed
- MSI インストーラー / セットアップ Zip による正規インストールでも「トースト通知が無効です」警告が発生しうることを README と InfoBar の文言に反映した（#174）。本アプリは `WindowsPackageType=None` かつ self-contained でビルドされており、正規インストールも実行形態としては unpackaged であるため、`AppNotificationManager.Register()` の `Insights.Resource.dll` 読み込み失敗（#169）は配布形態に関わらず発生しうる。#169 時点の「正規配布物では発生しない想定」という記述は誤りだった

## [0.5.0] - 2026-07-14

### Added
- 開発ビルド（unpackaged 実行）で `AppNotificationManager.Register()` が `Insights.Resource.dll` 読み込み失敗（8007007E）で失敗した場合に、トレイバルーン通知と InfoBar（「トースト通知が無効です」）でフォールバック表示するようにした（#169）。従来は WARN ログのみでユーザーへのフィードバックがなく、トースト通知が無効なことに気づきにくかった。正規配布物（MSI / セットアップ Zip）ではこの制約は発生しない想定で、`README.md` の手動起動セクションに既知の制約として明記した
- statusline snapshot が旧形式（`schemaVersion` 等を欠く resetAt-only）のままの場合に警告する InfoBar を追加した（#168）。旧形式はレートリミット一覧には引き続き表示されるため気づきにくいが、`RateLimitSnapshotService` は常に `null` を返すため Auto-Pause（#147）が silent に無効化されていた。`RateLimitStatusParser.IsLegacySchema` で検出し、「レートリミット状態」セクションの「更新」実行時に対象エージェント名を明示する。`docs/statusline-integration.md` に旧形式 → 新スキーマの移行手順を追記した

### Fixed
- レートリミット一覧の「更新」ボタンで Auto-Pause gate が再評価されず、fresh な使用率 95% 未満への回復が反映されない不具合を修正した（#167）。`OnRefreshRateLimitClick` に reviewer / reviewed 両スロットの `rateLimitAgentId` を対象とした `AutoPauseGate.Evaluate` 呼び出しを追加し、「更新」実行時点で Paused の解除（および開始）を InfoBar に即時反映する。実行中プロセス・MCP subscription・thread-owl queue には作用しない
- `ReviewLauncherServiceTests.StartSession_ShouldNotStartProcess_WhenCancelledImmediatelyAfterStartSession` が稀に失敗する不安定性を修正した。`RunSessionAsync` の先頭で `LogAsync`（`File.AppendAllTextAsync`）が OS キャッシュヒット等で同期的に完了すると、コンパイラの完了済みタスク最適化により `StartSession` の呼び出しスレッド上でプロセス起動直前まで同期的に進んでしまい、直後の `Cancel()` が開始前レースに間に合わないことがあった。`RunSessionAsync` の先頭に `Task.Yield()` を追加し、`StartSession` が確実に呼び出し元へ制御を返してから本体処理を継続するようにした

## [0.4.0] - 2026-07-11

### Added
- Codex のレートリミットを App Server 経由で取得できるようにした（#163、spike #157）。`codex app-server`（stdio JSON-RPC）を snapshot 取得時にオンデマンド起動し、`account/rateLimits/read` の結果を共通スキーマへ正規化する（`rateLimitsByLimitId` 優先・`rateLimits` フォールバック、`{limitId}:primary` / `{limitId}:secondary` の安定 ID、`windowDurationMins` からのラベル導出）。statusline 連携が不要になり、レートリミット監視対象として codex を選択できる。App Server 経由の snapshot は取得時刻が観測時刻になるため常に fresh であり、ヘッドレス実行でも Delta と Auto-Pause の解除判定が機能する。未ログイン・起動失敗・タイムアウト・JSON-RPC error は「取得不可」の正常系として扱い、レビュー実行を妨げない。認証ファイルの読み取り・TUI 出力のパース・consume 系 API の呼び出しは行わない
- `LauncherAgentDefinition` に progress event 対応度（`ProgressEventSupport`）を追加した（#151）。#143 で確定した contract では consumer 側の挙動は「構造化イベントを出力する統合が存在するか」のみで決まるため `Structured` / `None` の 2 値とし、claude は `Structured`（スキルへの progress スニペット組み込みが存在）、codex / agy / copilot / カスタム設定は `None`。ライブログウィンドウは未対応プリセットの実行開始時に「進捗表示に未対応（ログのみ）」であることを明示し、イベントが来ないことを異常に見せない。対応度は初期表示のヒントであり、`None` でも `@squirrel-progress` イベントを受信すれば phase 表示へ切り替わる（カスタム構成の producer を妨げない）
- 危険水域で新規エージェント起動を停止する Auto-Pause を追加した（#147）。起動する launcher スロットのプリセットに対応する agent（#149 の rateLimitAgentId）の fresh な snapshot を起動直前に評価し、いずれかの limit の使用率が 95% 以上なら Paused へ遷移して新規起動を拒否する。gate は agent 単位で独立し、rateLimitAgentId を持たないプリセット（copilot / カスタム）は常に許可する。解除は fresh な snapshot で 95% 未満を確認した場合のみで、stale / missing data や resetAt 通過だけでは解除しない。Paused の理由（agent・limit・使用率・観測時刻・リセット時刻）は起動時ダイアログ・メイン UI・ライブログウィンドウに表示し、確認ダイアログ付きの「今回だけ起動を強行」で 1 回だけ override できる。実行中プロセス・MCP subscription・thread-owl queue には作用しない。運用手順は `docs/auto-pause.md` を参照
- ライブログウィンドウへレートリミット燃料ゲージを統合した（#146）。実行中の launcher に対応する agentId を最優先し、同一エージェント内では使用率が最大の枠を既定表示する。複数 agent / limit は ComboBox で手動切替でき、使用率・残量・リセット時刻・観測時刻・鮮度・実行前後の Delta を同一領域で確認できる。70% 以上を注意、90% 以上を危険としてテキストと InfoBar で明示し、stale・欠損・旧スキーマ・不整合な agentId・snapshot ファイルの読み取り失敗は「取得不可」の正常系として扱い、レビュー実行本体を中断しない。Delta は開始／終了 snapshot が有効な場合のみ表示し、それ以外は取得不可の理由を表示する
- レートリミットスキーマを使用率・鮮度・Delta対応へ拡張した（#145）。`RateLimitStatusPayload` / `RateLimitInfo` に `schemaVersion` / `agentId` / `observedAt` / `limits[].usedPercentage` を追加（agy の `remaining_fraction` はサンプルスクリプト側で使用率へ正規化）。`schemaVersion` 等を持たない旧形式（resetAt-only）の payload は引き続き通知予約用途で読み取れるが、使用率・Delta・freshness 判定の対象外として扱う。新スキーマの snapshot 取得には `RateLimitSnapshotService`、2つの snapshot 間の使用率差分（Delta）計算には `RateLimitDeltaCalculator` を追加し、`RateLimitDeltaUnavailableReason`（欠損・stale・reset 境界跨ぎ・usedPercentage 欠損等）により「取得不可」を例外ではなく正常系として扱う。snapshot の鮮度判定は `RateLimitFreshnessPolicy` が担い、閾値は Settings の `RateLimitFreshnessThresholdMinutes`（既定15分）で変更できる。**設計上の制約**: launcher が起動するのは `claude -p` 等のヘッドレス実行であり statusline はインタラクティブセッションの表示機構のため、ヘッドレス実行前後で fresh な snapshot が得られず Delta が「取得不可」になることが多い。Delta は best-effort と位置づけ、Claude Code の `Stop` / `SessionEnd` hooks も rate-limit snapshot を渡さないため代替経路にできない（#159）。claude-code / agy のサンプルスクリプトと `docs/statusline-integration.md` を新スキーマへ更新した

### Added
- エージェント実行ライブログウィンドウを追加した（#144 第2弾）。「レビューする」「レビューに対応」の実行時に、従来のモーダルダイアログ（実行中 ContentDialog + 終了後の結果ダイアログ）に代えて専用サブウィンドウを表示し、stdout / stderr / progress を色分けした逐次ログ、phase 進捗（ProgressBar、非対応ランチャーは indeterminate）、Verdict と terminal 状態（InfoBar）をリアルタイム表示する。ウィンドウは現在モニターの work area 内・右下へ DPI を考慮して配置され、最前面ピン留めトグルを持つ。成功時は 3 秒後に自動クローズ（Settings の「ライブログ自動クローズ」トグルで無効化可能）、失敗・キャンセル・タイムアウト時は診断のため保持する。「キャンセル」ボタンと実行中のウィンドウクローズで実行をキャンセルできる（従来ダイアログのキャンセル動作を踏襲）。イベント反映は DispatcherQueue への coalescing バッチ化で UI 更新頻度を抑制する

### Added
- エージェント実行ライブログウィンドウ（#144）の表示ロジック層を追加した（第1弾。Window / XAML と MainWindow 統合は次の PR）。`AgentExecutionViewModel` が #143 の型付きイベントを表示状態（phase 進捗・Verdict・terminal 状態・ログ行）へ変換し、行数上限 1000 行の rolling buffer で長時間実行でも UI メモリを無制限に増やさない。表示前の各行には ANSI エスケープ・制御文字の除去（`AnsiControlSanitizer`）と機密値マスキング（`SecretMasker`）を適用する。マスキング対象は「既知トークン形式のパターン（GitHub PAT / sk- 系 API キー / Bearer ヘッダ）」と「squirrel-notifier 自身が参照する `MCP_PROBE_AUTH_TOKEN` の値」に明示的に限定し、ルール外の機密値は保護対象外であることを `docs/live-log-window.md` に明記した。あわせて work area 内右下へ clamp 配置する `WindowPlacementCalculator` と、成功時自動クローズの設定（`LiveLogAutoCloseEnabled`、既定有効）を追加した

### Fixed
- reviewed launcher 既定値のスキル呼び出し名が実在しない `/thread-owl-review-cycle` になっており、デフォルト設定のまま「レビューに対応」を実行しても意図したレビュー対応サイクルが起動しない不具合を修正した（#150）。`AppSettings.ReviewedLauncherArguments` の既定値と `LauncherAgentCatalog` の claude プリセットを実在するスキル名 `/review-raven-thread-owl-cycle` へ修正。旧既定値のまま使っている既存ユーザーは一回限りの migration（`ReviewedLauncherSkillMigrated`）で新既定値へ移行し、カスタマイズ済みの値は変更しない。この migration はプリセット判定（`LauncherPresetsMigrated`）より先に実行され、`ReviewedLauncherPresetId` が「カスタム」に誤判定されることを防ぐ

### Added
- エージェント実行イベントのストリーミング基盤と構造化 progress event contract を導入した（#143）。`ReviewLauncherService` がプロセス終了後に stdout / stderr を一括取得していた方式を行単位の逐次読み取りへ変更し、`AgentExecutionSession` から stdout / stderr / progress / completed の型付きイベントを実行中に購読できるようにした（`IReviewLauncherService.StartSession`。既存の `LaunchAsync` と `LauncherResult` の意味は維持）。progress event は stdout に混在する行頭マーカー `@squirrel-progress ` 付きの 1 行 JSON（schemaVersion / phaseIndex / totalPhases / phaseLabel / message / verdict / timestamp）とし、phase はエージェント非依存の汎用構造（0 始まり index / total / label）で phase 数を固定しない。マーカー不一致・malformed JSON・未知 schemaVersion の行は通常ログとして安全に流し、実行は失敗させない。成功・失敗・キャンセル・タイムアウトは区別された terminal event として通知する。producer 側の統合は `docs/progress-event-contract.md` とスキル組み込み用スニペット `docs/samples/skill-progress-snippet.md` を参照（statusline 連携と同じく、スキル定義への適用はユーザーの dotfiles / skills 側で行う）

### Changed
- Launcher Timeout の既定値を 5 分から 30 分へ、設定上限を 5 分から 2 時間へ変更した（#143）。レビューサイクルは 5 分を大きく超えることがあり、「長時間実行の可視化」という親 Epic #142 の前提と矛盾していたため。既存ユーザーの保存済み設定値は変更されない

### Added
- reviewer / reviewed launcher スロットの実行エージェントを claude 固定から、claude / codex / agy / copilot のプリセットから選択できるようにした（#149）。`LauncherAgentCatalog` にエージェントごとの既定コマンド・引数テンプレート（codex / agy / copilot はスキル呼び出し機構を持たないため、プロンプト全文をテンプレートに埋め込む方式）と、レートリミット監視 agentId（`RateLimitAgentCatalog`）への対応付けを集約した。Settings UI にスロットごとのプリセット選択 ComboBox を追加し、選択時に command / arguments を既定値で埋める一方、従来どおりの自由編集も維持。保存時に現在の command / arguments を各プリセットの既定値と突き合わせて一致状況を判定し、どれとも一致しなければ「カスタム」として扱う。既存ユーザーの設定は一回限りの migration（`LauncherPresetsMigrated`）で移行時点の一致状況から初期プリセットを判定する。`SettingsService.ResolveLauncherRateLimitAgentId(LauncherRole)` により、launcher スロットからレートリミット監視 agentId を解決できるようにし、Auto-Pause（#147）が利用できるようにした。各エージェントへの MCP サーバー接続設定自体は Mcp-Docker の責務であり squirrel-notifier のスコープ外であることを `docs/launcher-agent-presets.md` に明記した。また、codex 等スキル機構を持たないエージェントが標準入力の EOF 待ちでハングする既知の問題（[openai/codex#20919](https://github.com/openai/codex/issues/20919)）を回避するため、`ReviewLauncherService` は起動直後に標準入力を閉じるようにした

## [0.3.0] - 2026-07-06

### Added
- レートリミット監視対象の CLI エージェントを Settings で選択できるようにした（#139）。「レートリミット状態」セクションに claude-code / agy（Antigravity CLI）のチェックボックスを追加し、選択したエージェントの statusline フックが書き出すローカル JSON ファイル（`%LOCALAPPDATA%\SquirrelNotifier\ratelimit-status\<agentId>.json`）を「更新」時に読み取って表示する。調査の結果 `ratelimit://` を提供する MCP サーバーは存在せず、レートリミット情報は各 CLI エージェント自身の statusline フックからローカルに取得する必要があることが判明したため、既存の MCP `resources/read` 経由の取得（`ratelimit://` URI、サーバー側の将来対応に備え維持）とは別に、ローカルファイル経由の取得経路を追加した。statusline スクリプト自体の拡張（レートリミット検知時のファイル書き出し）はユーザーの dotfiles 側で行うため、`docs/statusline-integration.md` と claude-code / agy 向けのサンプルスクリプトを追加した。エージェント定義は `RateLimitAgentCatalog` に集約し、将来の追加・削除が容易な構成にした。codex は statusline フックが外部コマンドに JSON を渡さず現時点で技術的に対応不可能なため、対応待ちとして選択不可の状態で表示する

### Changed
- 起動ロールの設定切替を廃止し、イベント行で両ロールのアクションを提供するようにした（#127）
  - Settings の「起動ロール」ラジオボタンと settings.json の `launcherRole` を削除。ランチャースロットは「どのボタンを押したか」だけで決まるため、`re-review-requests` の reviewer 強制ロジックも不要になり削除
  - イベント行のアクションを「レビューする」（reviewer スロット起動）と「レビューに対応」（reviewed スロット起動）の 2 つの `SplitButton` に集約。primary クリックで起動、flyout の「コマンドをコピー」で従来どおり起動コマンドをクリップボードへコピーできる
  - トースト通知の起動ボタンは推奨ロールに基づき「レビューする」（reviewer）を表示する。現行の購読イベント（`opened` / `synchronized` / `re-review-requested`）はいずれも次のアクションが reviewer side のため。reviewed side を推奨するイベント種別（レビューが投稿された等）は queue に未定義のため、未知の reason では起動ボタンを出さず「アプリを開く」で行 UI へ誘導する

### Added
- Recent review events の各行に ✕（片付ける）ボタンを追加し、対応が完了した PR のイベントを一覧から除去できるようにした。除去は行（eventId）単位で、同一 PR の後続イベントは通常どおり表示される。イベント一覧はアプリ再起動時に復元されないため片付け状態の永続化は行わない（#128）

### Changed
- Recent review events のイベント行キャプションに PR 番号を表示するようにした（`owner/repo #123` 形式）。キャプションは `HyperlinkButton` になり、クリックで PR を直接開ける（URL は既存の `UrlValidator.IsSafeGitHubUrl` で検証）。これに伴い行の「PRを開く」ボタンは削除し、行 UI のボタン過密を緩和した（#129）。レビュー対応として、`PrNumber` が 0 以下（JSON 未指定等）の場合は `owner/repo #0` のような無効なキャプションにならないよう `Repository` のみへフォールバックするようにし、`AutomationProperties.Name` の固定文字列指定を削除して `Content`（`PrCaption`）がそのままアクセシブル名として使われるようにした（スクリーンリーダーで全リンクが同一名に聞こえる問題を解消）

### Fixed
- レビューイベントのトースト通知で「アプリを開く」等のボタンを押しても反応しない不具合を修正。実行中プロセスで通知アクティベーションを受け取るには `NotificationInvoked` ハンドラの登録を `AppNotificationManager.Register()` より前に行う必要があるため、購読順序を入れ替えた。また、アプリ未起動時に通知ボタンから新プロセスが起動された場合は `NotificationInvoked` が発火しないため、`OnLaunched` で activation kind が `AppNotification` の場合に起動引数（`openUrl` / `launchReview` / `openApp`）を処理し、ウィンドウを表示するようにした（#130）。レビュー対応として、`NotificationService.Initialize()` を `Register()` より前に呼ぶよう順序を変えたことで、self-contained モードで `Insights.Resource.dll` が見つからない環境では `Initialize()` 側でも同じ `COMException` が発生しうるため、`Register()` と同条件で捕捉して警告ログに落とし、起動クラッシュを防ぐようにした

## [0.2.0] - 2026-07-05

### Fixed
- mcp-resource-subscriber が `AUTH_LOGIN_REQUIRED`、`invalid_token` などの再認証を要するエラーを返した場合、汎用の接続エラーではなく「認証が必要です」と通知するように修正（#113）。レビュー対応として、認証必須バルーンの文言重複を解消し、非ゼロ終了時の例外メッセージに stdout / JSON パース失敗情報を含めて原因特定しやすくし、401 判定時のメッセージに `MCP_PROBE_AUTH_TOKEN` 設定不備の可能性も併記するように調整。さらに、serverUrl のポート番号や resourceUri のパスセグメントとして単独の `401` が現れるケースでも誤って認証エラーと分類されないよう、`GetErrorInfo` を構造化された `result.ErrorCode` 優先で判定する設計に変更。`RESOURCE_NOT_FOUND` 等の意味が確定した非認証コードのみホワイトリストで legacy マッチングをスキップし、`INTERNAL_ERROR` / `SUBSCRIPTION_FAILED` のような詳細不明な汎用コードでは stderr の認証エラー詳細を見逃さないよう legacy マッチングにフォールバックする。さらに、`SUBSCRIPTION_FAILED` は実際には詳細を握りつぶし JSON stdout に resourceUri 等の URL・URI のみを返す出力契約であるため、legacy マッチングの判定対象を stdout 全文ではなく stderr / result.FinalText のみの診断テキストに限定し、URI パスセグメントとしての `401` による誤判定も回避する（#120）
- MSI を同一バージョンで再ビルドした場合でも、旧 ProductCode の製品を MajorUpgrade で置き換えるように修正。生成 MSI の Upgrade table を CI とリリース時に検証する回帰チェックも追加（#117）
- single-instance ガードが無く、アプリを 2 回起動すると 2 インスタンスが同時に常駐して同一 Resource URI を並行購読してしまう不具合を修正。Windows App SDK の `AppInstance.FindOrRegisterForKey` + `RedirectActivationToAsync` による instance redirection を導入し、2 個目の起動はアクティブ化イベントを既存インスタンスへリダイレクトして自身は起動せず終了する。既存インスタンス側はリダイレクトを受け取るとウィンドウを前面化する（#116）
- `queue://review/*` の購読ループで、待機時間内にイベントが無い正常な満了（`route=timeout` / `errorCode=NOTIFICATION_TIMEOUT`）を購読失敗として扱い、リトライを消費して最大リトライ超過で購読が恒久停止していた不具合を修正。`NOTIFICATION_TIMEOUT` はリトライを消費せずそのまま再購読へ進むようにした。subscriber が timeout 時に非ゼロ終了することがあるため、終了コードより先に stdout の JSON で idle timeout を判定する（#111 の手動検証で発見）
- レビュー起動結果ダイアログの標準出力・標準エラーが文字化けする不具合を修正。GUI プロセスにはコンソールが無く、リダイレクトした子プロセス出力の既定エンコーディングが UTF-8 に解決されないため、`ReviewLauncherService` と `McpSubscriptionService` の `ProcessStartInfo` に `StandardOutputEncoding` / `StandardErrorEncoding = UTF-8` を明示した（#111 の手動検証で発見）
- Settings の Resource URI 複数行 TextBox で、`Enter` 入力による改行が `\r`（WinUI3 TextBox の既定の改行文字）であるため `Split('\n')` では分割されず、複数 URI を手入力すると1要素に `\r` が混入したまま保存されていた不具合を修正。`\r` と `\n` の両方で分割するように変更（#111 の手動検証で発見）

### Added
- レートリミット解除の事前通知予約機能を追加。メインウィンドウに「レートリミット状態」セクションを新設し、「更新」ボタン押下時に Resource URIs 欄に設定された `ratelimit://` スキームの URI を MCP の `resources/read`（`McpResourceProbe.ReadResourceTextAsync`）で読み取り、`{"limits":[{"id","label","resetAt"}]}` 形式の JSON を一覧表示する。各項目の「通知予約」ボタンで解除予定時刻までのメモリ内タイマー（`RateLimitReminderService`、`Task.Delay` ベース）を起動し、満了時にトースト通知で解除を知らせる。既存の常時購読（notification 待ち）方式とは別に、都度取得する軽量な手動更新方式を採用。アプリ終了時にタイマーは破棄され、通知予約は永続化しない（#114）
- Recent review events の各項目に「コマンドをコピー」アクションを追加。「レビュー起動」と同じスロット選択（reviewer/reviewed）・引数展開（`{owner}`/`{repo}`/`{prNumber}`/`{reason}`）ロジックを再利用し、実際に起動せずにフルコマンド文字列をクリップボードへコピーできる。任意のターミナルや既存セッションへ貼り付けて実行する用途を想定し、コピー成功・失敗は InfoBar で軽くフィードバックする（#121）
- PR URL（`https://github.com/{owner}/{repo}/pull/{number}`）または `owner/repo#number` をメインウィンドウに入力すると、mcp-resource-subscriber の `call --tool enqueue_review` 経由で thread-owl の review queue へ enqueue し、既存の購読 → 通知 → ランチャーの正規経路でレビューサイクルを手動開始できる機能を追加。queue をバイパスして直接ランチャーを起動する経路は作らない。reason（`opened` / `synchronized` / `re-review-requested`、既定 `opened`）を選択でき、enqueue 失敗はツールエラー（allowlist 外等）・認証エラー・通信エラーを exit code で区別してユーザーに通知する。購読が停止中に登録した場合は通知が届かない旨も案内する。レビュー対応として、購読側と同じ固定引数（`SubscriberArguments`）を `call` モードにも引き継ぐようにし、`call` サブコマンドが存在しない mcp-resource-subscriber v0.3.0 以下を `--version` の事前確認で検出して案内するようにし、認証エラー（exit code 2）は `errorCode` に応じて `AUTH_FAILED`（`MCP_PROBE_AUTH_TOKEN` 不備等、`--login` では解消しない）と `AUTH_LOGIN_REQUIRED` 等（`--login` で解消する）を区別して案内するように改善（#122）
- ランチャー設定を reviewer-side / reviewed-side の 2 スロット化。Settings に「起動ロール」（reviewer / reviewed）の RadioButton と、各スロットの Path・Arguments 入力欄を追加。`ReviewEvent.Source` が `queue://review/re-review-requests` の場合は常に reviewer スロットを使用し、`queue://review/queue` の場合は LauncherRole 設定で切り替える（#91）
- `LauncherArgumentBuilder` に `{reason}` プレースホルダーを追加。`reviewEvent.Reason`（`opened` / `synchronized` / `re-review-requested` 等）を引数テンプレートに埋め込めるようになった。値は既存の `_safeNameRegex` で検証する（#91）
- デフォルトのランチャー設定を `review-raven` から `claude -p "/thread-owl-pr-reviewer ..."` / `claude -p "/thread-owl-review-cycle ..."` に更新（#91）
- 旧単一スロット設定（`LauncherCommandPath`）をユーザーがカスタマイズしていた場合、`SettingsService` コンストラクタ起動時に reviewer スロットへ自動移行（#91）
- Settings の「Resource URI」欄に「MCP から取得」ボタンを追加。`ModelContextProtocol.Core` v1.4.0（公式 C# MCP SDK）を使用し、MCP Streamable HTTP transport（initialize handshake → Mcp-Session-Id セッション管理 → resources/list）を通じて mcp-gateway から Resource URI を動的に取得できるようになった。`MCP_PROBE_AUTH_TOKEN` 環境変数が設定されている場合は Bearer トークンを全リクエストに付与する（#103）
- Gateway URL の「コンテナから自動設定」で、検出したポートに加えて MCP route パス（既定 `/mcp/thread-owl`）を選択・入力できるダイアログを追加。`docker ps` から取得した `http://localhost:PORT` に route を結合して設定するため、gateway root（`/`）に繋いで `resources/list` が 404 になる問題を回避できる。Gateway URL 入力欄にも route を含むプレースホルダーを表示（#102）
- Settings の「Resource URI」欄を複数行 TextBox（`ResourceUrisBox`）に変更し、1 行 1 URI で複数の URI を設定できるようになった。`AppSettings.ResourceUris`（`List<string>`）に保存し、旧単一フィールド `ResourceUri` からの自動移行も対応（#92）
- 複数 Resource URI に対して並行購読ループを実行。`McpSubscriptionService` が `Task.WhenAll` を使って各 URI の購読ループを独立したタスクとして並行実行し、`_activeProcesses`（`ConcurrentDictionary`）で全プロセスを追跡する。`StopAsync()` および `DisposeAsync()` が全プロセスをキルして確実に停止する（#92）

## [0.1.3] - 2026-06-27

### Added
- 自動起動（タスクスケジューラ）が未登録の場合に、メインウィンドウ上部に設定画面への誘導を促すオンボーディング案内（InfoBar）を表示する機能を追加（#83）

### Fixed
- mcp-gateway のエンドポイントが 404 を返した際や、接続エラーが発生した際のエラーメッセージをパースし、設定画面への確認を促す分かりやすいメッセージに変換するよう改善。また、ログに `[CONN_REFUSED]`、`[HTTP_404]`、`[AUTH_ERROR]` などのエラータグを出力するようにした（#85）
- `--tray`（トレイ）モードで起動した際、WinUI 3 (Windows App SDK) の仕様で `Window.Activate` を呼ばないとメッセージループが開始せずプロセスが即時終了してしまう問題を修正（#84）
- Settings の「自動起動」トグルで `schtasks.exe /SC ONLOGON` が UAC 有効環境で Access denied になる問題を修正。`Register-ScheduledTask` / `Unregister-ScheduledTask` PowerShell コマンドレット（CIM API 経由）に切り替え、非昇格プロセスでも登録・削除できるようにした（#86）

### Changed
- 「自動起動」トグルのオン・オフ時に確認ダイアログを表示するようにした。「いいえ」を選択するとトグルが元の状態に戻り、操作を中断できる（#86）
- `mcp-resource-subscriber` コマンドの自動検索に `pnpm bin -g` によるグローバル bin ディレクトリのフォールバックを追加。PATH に含まれない環境でも自動解決できるようになった（#88）
- `SettingsService.ResolveCommandPath` に重複していた `McpSubscriptionService` 内の同名メソッドを統合（#88）

## [0.1.2] - 2026-06-21

### Fixed
- MSI: `schtasks /SC ONLOGON` が非昇格環境（UAC 有効）で Access denied になる場合にインストールがロールバックされていた問題を修正。`RegisterScheduledTask` カスタムアクションを `Return="ignore"` に変更し、タスク登録失敗でもインストールを続行するようにした。タスク登録はインストール後にアプリ内 UI またはセットアップ Zip の `install.cmd` / `install.ps1` から行う（#79）
- MSI: `[SystemFolder]` は 32-bit コンテキストで `SysWOW64` に解決されるため `[System64Folder]` に変更し 64-bit `schtasks.exe` を明示（Register・Unregister 両アクション）

### Added
- `scripts/install.cmd`・`scripts/uninstall.cmd`・`scripts/create-shortcuts.cmd` を追加。PowerShell の ExecutionPolicy に関わらずダブルクリックで実行可能な `.cmd` ラッパー（#79）
- セットアップ Zip（`SquirrelNotifier-Setup-*.zip`）に `.cmd` ラッパーを同梱

### Removed
- リリース成果物から `SquirrelNotifier-WinUI3-*.zip`（バイナリのみ zip）を廃止。`SquirrelNotifier-Setup-*.zip`（バイナリ＋スクリプト同梱）に一本化

## [0.1.1] - 2026-06-21

### Fixed
- MSI インストール時に `WixQuietExec` が `CustomActionData` を取得できず「Setup Wizard ended prematurely」でロールバックされる問題を修正。`SetProperty Id` をカスタムアクション名と同一にする必要があるため `RegisterScheduledTaskCmdLine` → `RegisterScheduledTask`、`UnregisterScheduledTaskCmdLine` → `UnregisterScheduledTask` に変更（#74, PR #75）

### Documentation
- README に `mcp-resource-subscriber` および `mcp-gateway` の前提ツール・セットアップ手順セクションを追加（#73, PR #76）

## [0.1.0] - 2026-06-21

### Added
- WiX 7 SDK 形式 MSI インストーラー（`SquirrelNotifier.Installer`）を追加。`%LocalAppData%\Programs\SquirrelNotifier\` への per-user インストール、スタートメニューショートカット、インストール時のタスクスケジューラ自動登録・アンインストール時の自動削除に対応
- `scripts/create-cert.ps1` を追加。ローカルでのテスト署名用に自己署名 CA 証明書とコード署名 PFX を生成するスクリプト（管理者権限必須、本番配布には商用証明書を使用すること）
- リリース CI (`release.yml`) に WiX 7 インストールおよび MSI ビルドステップを追加。リリース成果物として `SquirrelNotifier-Setup-<version>-<platform>.msi` を追加
- アプリ内から Windows タスクスケジューラへの自動起動タスク登録・解除・修復が可能になった。設定パネルに「自動起動」トグルとタスク状態表示・修復ボタンを追加（`ITaskSchedulerService` / `TaskSchedulerService`）
- エラー状態（`SubscriptionState.Error`）時にトレイアイコンを警告マーク付きアイコン（`squirrel-notifier-error.ico`）に自動で差し替え、エラー内容をツールチップに表示するように変更
- エラー状態への初回遷移時にトレイバルーン通知（Windows 標準 `NIF_INFO` / `NIIF_WARNING`）でエラーメッセージを通知する機能を追加。エラーが解消されて再度エラー状態になった場合は再通知する
- `TrayIconService` に `UpdateIcon(string iconFileName)`（アイコン差し替え）および `ShowBalloonTip(string title, string text)`（バルーン通知）メソッドを追加
- 通知の重複排除キャッシュおよび直近イベント履歴をアプリ終了をまたいで永続化する機能を実装（`CacheService` / `ICacheService`）。起動時に `Cache restored` ログを出力し、前回セッションの既読イベント ID を自動復元するよう変更
- `App.xaml.cs`: self-contained モードで `Microsoft.WindowsAppRuntime.Insights.Resource.dll` が見つからない場合でもクラッシュせず起動できるよう `AppNotificationManager.Default.Register()` に例外ハンドリングを追加
- 起動時自動チェック等において、特定のバージョンをスキップするための「スキップされたバージョン」保存機能 (`LastSkippedVersion`) を `AppSettings`/`SettingsService` に追加
- 自動更新通知のダイアログに「このバージョンをスキップ」ボタンを追加し、手動チェックと自動チェックの切り分け・スキップ動作の永続化をサポート
- `AutoUpdateService.CheckForUpdatesAsync` に、一時的なネットワーク障害に対応するための自動リトライ機能（最大3回、指数バックオフ）および個別リクエストのタイムアウト処理（5秒）を導入
- ユーザー起点の安全な外部 launcher (`ReviewLauncherService`) を実装。通知またはアプリ UI から、設定された外部レビューアクションを安全に起動可能に
- 安全な引数置換機構 (`LauncherArgumentBuilder`) を導入。プレースホルダー (`{owner}`, `{repo}`, `{prNumber}`, `{prUrl}`) を用いて、シェルインジェクションを完全に防ぎつつ安全に引数を構築
- 設定ウィンドウに外部 launcher 用の設定項目 (Launcher Path, Launcher Args, Launcher Timeout) を追加
- トースト通知に「レビューを起動」ボタンを追加し、通知から即座にレビュー実行をトリガー可能に
- レビュー実行中のステータス表示、ユーザーからのキャンセル、実行完了後の詳細な結果 (終了コード、stdout/stderr) を表示するダイアログ UI を MainWindow に追加
- MCP 購読ブリッジ機構 (`McpSubscriptionService`) を新設。`mcp-resource-subscriber` と連携し、外部 MCP リソースからのレビュー更新イベントを取得可能に
- `McpSubscriptionService` 用の動作確認 UI を設定ウィンドウに追加（コマンド実行パス、引数、URL、リソース URI、タイムアウト of 編集に対応）
- `mcp-resource-subscriber` から受信した JSON 形式のレビューイベント（`ReviewEvent`）をパースするデシリアライズ・検証機構を導入
- レビューイベント専用の Windows 通知を構築（通知から検証済み PR URL をブラウザで開くアクション、およびアプリを開くアクションに対応）
- メモリ内の重複排除キャッシュ（最大100件）による、同一 `eventId` を持つレビューイベントの重複通知防止機能を実装
- メイン画面 UI に直近のレビューイベント（Recent review events）の履歴リストを追加し、一覧から直接 PR を開けるボタンを配置

### Removed
- 旧 WSL カーネル監視機能 (`KernelWatcherService` および関連 UI / ロジック) を完全に廃止

### Fixed
- `RestoreCacheAsync`: キャッシュ復元時に seen IDs / recent events の上限トリミングが行われず、100件制限が崩れる問題を修正
- `CacheService.LoadAsync`: デシリアライズ結果の `SeenEventIds` / `RecentEvents` が null の場合に `RestoreCacheAsync` の `foreach` で例外が発生しキャッシュ全体が無視される問題を修正。null コレクションを空リストに正規化するよう変更
- `CacheService.SaveAsync`: 例外を内部で握り潰していたためキャッシュ書き込み失敗の原因がトラブルシュートできなかった問題を修正。例外を上位に伝播し、`PersistCacheAsync` 側で警告ログ出力するよう設計を統一
- `App.xaml.cs`: `CacheService` のフィールド初期化時に `Directory.CreateDirectory` 等の I/O 例外が発生するとアプリが起動前にクラッシュする問題を修正。`try/catch` に変更し失敗時はキャッシュなしで起動継続するよう変更
- `App.xaml.cs`: `AppNotificationManager.Default.Register()` が失敗した状態で `_notificationService.Initialize()` を呼び出すと再び `COMException` が発生し起動クラッシュする可能性を修正。`Register()` 成功フラグで通知サービス初期化をスキップするよう変更
- `install.ps1` のパス解決を修正し、`publish/` 配下の自己完結型成果物のみを検索・登録するよう変更（`bin/` 直下の非自己完結型 EXE が誤って選択される問題を解消）
- MCP 購読接続の一時的なエラー（サーバー未起動や認証切れによる `fetch failed` 等）発生時に、即座に `Error` 状態で停止していた問題を修正。指数バックオフ（初期 1 秒、最大 32 秒、最大 5 回）による自動リトライを導入し、一時的な障害からの自動回復を可能にした
- リトライバックオフ待機中に `StopAsync` を呼び出しても遅延が終わるまで戻らない問題を修正。待機トークンを `processToken` に変更し、停止操作に即応答するよう改善
- `OperationCanceledException` を無条件に正常停止として扱うため、停止操作と無関係な OCE でも `State` が `Running` のまま通知が届かなくなる問題を修正。`token`・`_activeProcessCts` のキャンセル時のみ正常停止、それ以外はリトライ/エラーへ流すよう条件を修正

### Changed
- `.csproj` に `<WindowsPackageType>None</WindowsPackageType>` を追加（WinUI3 unpackaged self-contained アプリとして正しく起動するための標準設定）
- `ReviewEventParser.Parse` の戻り値を `List<ReviewEvent>` に変更し、`ReviewCandidate` 配列内の全新着イベントをパース・ループ処理するよう拡張
- `ReviewCandidate` ペイロードの変更（`url` 等の欠落）に合わせ、`Owner`/`Repo`/`PrNumber` からの PR URL 自動構築と、`queuedAt` 等による `eventId` 自動生成を追加、および `sourceCommentId` の型を `long?` に修正しデシリアライズエラーを防止
- 重複排除とトースト通知の安定動作を検証するユニットテストを `ReviewEventParserTests` 等に新設・追従
- アプリケーション、ソリューション、プロジェクト、アセンブリ名、および C# の名前空間を `SquirrelNotifier` へ統一
- 設定保存先ディレクトリを `%LocalAppData%\WSLKernelWatcher` から `%LocalAppData%\SquirrelNotifier` に変更
- ウィンドウタイトル、トレイアイコンのツールチップ、メニュー、アプリ表示名を `Squirrel Notifier` へ変更
- 自動更新用の GitHub リポジトリ URL および User-Agent を `squirrel-notifier` に追従
- タスクスケジューラのタスク登録（`install.ps1`）を `Squirrel Notifier` に変更し、旧タスク検出時に手動移行手順を促すよう改善
- タスクスケジューラのタスク登録スクリプト (`install.ps1`) の説明文を MCP リソース監視のものに更新
- アプリケーションのアイコンファイルを `squirrel-notifier.ico` (新アセット `assets/squirrel-notifier.png` を基に生成) に差し替え
- 開発用ツールセットの Python プロジェクト名を `squirrel-notifier-devtools` に変更
- トレイ通知のイベント発生時、レビュー URL 開くボタンを（今回のスコープ外のため）一旦削除

[Unreleased]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.30.1...HEAD
[0.30.1]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.30.0...v0.30.1
[0.30.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.29.0...v0.30.0
[0.29.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.28.0...v0.29.0
[0.28.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.27.1...v0.28.0
[0.27.1]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.27.0...v0.27.1
[0.27.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.26.1...v0.27.0
[0.26.1]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.26.0...v0.26.1
[0.26.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.25.0...v0.26.0
[0.25.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.24.0...v0.25.0
[0.24.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.23.2...v0.24.0
[0.23.2]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.23.1...v0.23.2
[0.23.1]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.23.0...v0.23.1
[0.23.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.22.0...v0.23.0
[0.22.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.21.0...v0.22.0
[0.21.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.20.0...v0.21.0
[0.20.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.19.1...v0.20.0
[0.19.1]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.19.0...v0.19.1
[0.19.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.18.0...v0.19.0
[0.18.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.17.0...v0.18.0
[0.17.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.16.0...v0.17.0
[0.16.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.15.0...v0.16.0
[0.15.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.14.0...v0.15.0
[0.14.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.13.1...v0.14.0
[0.13.1]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.13.0...v0.13.1
[0.13.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.12.0...v0.13.0
[0.12.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.11.0...v0.12.0
[0.11.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.10.1...v0.11.0
[0.10.1]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.10.0...v0.10.1
[0.10.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.9.0...v0.10.0
[0.9.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.8.0...v0.9.0
[0.8.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.7.0...v0.8.0
[0.7.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.6.0...v0.7.0
[0.6.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.5.2...v0.6.0
[0.5.2]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.5.1...v0.5.2
[0.5.1]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.5.0...v0.5.1
[0.5.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.4.0...v0.5.0
[0.4.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.3.0...v0.4.0
[0.3.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.2.0...v0.3.0
[0.2.0]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.1.3...v0.2.0
[0.1.3]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.1.2...v0.1.3
[0.1.2]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.1.1...v0.1.2
[0.1.1]: https://github.com/scottlz0310/squirrel-notifier/compare/v0.1.0...v0.1.1
[0.1.0]: https://github.com/scottlz0310/squirrel-notifier/releases/tag/v0.1.0
