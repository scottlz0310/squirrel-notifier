---

## インストール

### MSI インストーラー
`SquirrelNotifier-Setup-{{VERSION}}-x64.msi` をダウンロードしてダブルクリックで実行してください。

> **注意:** 環境によっては自動起動タスクの登録がスキップされる場合があります（インストール自体は正常に完了します）。その場合は、アプリの設定画面の「自動起動」を有効にしてください。

<!-- after: 0.26.1 -->
### MSIX 版
MSI 版と MSIX 版は併用できません。MSI 版を使っている場合は、アプリを終了してから、先にアンインストールしてください（[乗り換え手順](https://github.com/scottlz0310/squirrel-notifier/blob/main/docs/msix.md#乗り換え)）。

1. `SquirrelNotifier-signing.cer` をダウンロードし、管理者の PowerShell で信頼登録します（マシンごとに 1 回）。
   ```powershell
   Import-Certificate -FilePath .\SquirrelNotifier-signing.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople
   ```
2. 管理者ではない PowerShell で導入します。以降の更新は、アプリ内で適用できます。
   ```powershell
   Add-AppxPackage -AppInstallerFile https://github.com/scottlz0310/squirrel-notifier/releases/latest/download/SquirrelNotifier.appinstaller
   ```

詳しくは [MSIX パッケージ](https://github.com/scottlz0310/squirrel-notifier/blob/main/docs/msix.md) を参照してください。

### 以前のセットアップ Zip を使っている場合
セットアップ Zip の配布は終了しました。アプリを終了し、展開したフォルダで `uninstall.cmd -KeepSettings` を実行してからフォルダを削除し、MSI をインストールしてください。設定は引き継がれます。

`create-shortcuts.cmd` で作ったショートカットは残ります。スタートメニュー（`%AppData%\Microsoft\Windows\Start Menu\Programs` の直下）とデスクトップの、展開先を指す `Squirrel Notifier.lnk` を削除し、MSI が作るスタートメニューの「Squirrel Notifier」フォルダの項目から起動してください。
<!-- /after -->

---

## 前提条件

| 項目 | 内容 |
|------|------|
| OS | Windows 11 24H2 (10.0.26100) 以降 |
| ランタイム | .NET（self-contained のためインストール不要） |
| 外部ツール | `resource-bridge-cli` と Node.js（MCP 購読機能を使用する場合）。必要な Node.js の版は、[npm のパッケージ](https://www.npmjs.com/package/resource-bridge-cli)の指定に従います |

> **注意:** `resource-bridge-cli` は本アプリには同梱されていません。
> MCP 購読機能を使用する場合は別途インストールし、設定画面の「Command Path」にコマンド名またはフルパスを指定してください。
