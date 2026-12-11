# MSIX パッケージ

MSI に加えて、MSIX（自己署名 + 信頼ストア登録 + `.appinstaller`）を配布します（[#569](https://github.com/scottlz0310/squirrel-notifier/issues/569)）。MSI の配布は続けます。**MSIX を添付するのは v0.26.1 より後のリリースです。**

## 制限: Smart App Control

Windows の Smart App Control がオン（適用）のマシンでは、MSI 版も MSIX 版も起動が止められることがあります。実行ファイルは公的な認証局の署名を受けていないため、Windows がクラウドの評価で安全と判断しない場合は実行されません。状態は「Windows セキュリティ」の「アプリとブラウザー コントロール」で確認できます。

Windows Sandbox（OS build 26100）で、v0.26.1 の MSI の実行ファイルと、自己署名の証明書を信頼登録して導入した開発版の MSIX の起動が止められました（MSIX は Code Integrity のイベント 3077）。MSIX の公開証明書の信頼登録では回避できませんでした。

## 導入

MSI 版を使っている場合は、先に [MSI 版から MSIX 版へ](#msi-版から-msix-版へ)の手順でアンインストールします。

管理者ではない PowerShell で、次の 1 行を実行します。**`install.ps1` は v0.27.1 より後のリリースに添付します。**

```powershell
iex ([Text.Encoding]::UTF8.GetString((iwr -UseBasicParsing https://github.com/scottlz0310/squirrel-notifier/releases/latest/download/install.ps1).Content).TrimStart([char]0xFEFF))
```

スクリプトは次の順に処理し、途中で失敗した場合は理由を表示して中止します。

1. MSI 版が導入されていれば、何も変更せずに、[乗り換え](#乗り換え)を案内して中止する。
2. 公開証明書を取得し、拇印がスクリプトに埋め込まれた値と一致することを確かめる。
3. 証明書が未登録の場合だけ、登録の処理を管理者権限で実行する（管理者の確認が 1 回表示されます）。
4. 元の利用者として、`.appinstaller` の固定 URL を指定して導入し、状態を確かめる。導入済みの場合は、導入し直さない。

この方法で導入すると、アプリ内で[更新を適用](#更新の適用)できます。管理者の確認を取り消した場合は、導入せずに、理由を表示して終了します。同じ 1 行を実行し直します。

拇印の確認で防げるのは、添付物の取り違えや不整合です。スクリプトも同じ Release から取得するため、Release 自体が改ざんされた場合は防げません。

### 内容を確認してから実行する

同じ PowerShell で、手順を 1 つずつ実行します。**エラーが出た場合と、手順 2 でファイルが表示されない場合は、手順 3 に進みません。**

1. 取得します。専用のフォルダー（`%TEMP%\squirrel-notifier-scripts`）の下に、実行ごとの新しいフォルダーを作って保存します。取得に失敗しても、以前のファイルは残らず、ほかの PowerShell で実行中の手順にも影響しません。削除するのは、1 日以上前の、このフォルダーの下の古いフォルダー（途中で止めた回の残り）だけです。

   ```powershell
   $root = Join-Path $env:TEMP 'squirrel-notifier-scripts'
   Get-ChildItem -LiteralPath $root -Directory -ErrorAction SilentlyContinue | Where-Object LastWriteTime -lt (Get-Date).AddDays(-1) | Remove-Item -Recurse -Force
   $folder = New-Item -ItemType Directory -Path (Join-Path $root ([guid]::NewGuid().ToString('N')))
   $path = Join-Path $folder.FullName 'install.ps1'
   iwr -UseBasicParsing https://github.com/scottlz0310/squirrel-notifier/releases/latest/download/install.ps1 -OutFile $path
   ```

2. 今回取得したファイルがあることを確かめて、内容を確認します。

   ```powershell
   Get-Item -LiteralPath $path
   notepad $path
   ```

3. 実行します。

   ```powershell
   powershell -ExecutionPolicy Bypass -File $path
   ```

4. 後片付けとして、この回に作ったフォルダーだけを削除します。

   ```powershell
   Remove-Item -LiteralPath $folder.FullName -Recurse -Force
   ```

   途中で止めた場合の残りは、1 日以上たってから、次の手順 1 が削除するため、増え続けません。親のフォルダー（`squirrel-notifier-scripts`）は、空のまま残ります。

#### 実行ポリシーで拒否される場合

ダウンロードしたスクリプトには署名がないため、`.\install.ps1` のように直接実行すると、「デジタル署名されていません」として拒否されることがあります。対処は、**有効なポリシーの値**と、**それを設定したのがグループポリシーか**で決まります。

`Get-ExecutionPolicy -List` で、上から `Undefined` ではない最初の行が、有効なポリシーです（`MachinePolicy`、`UserPolicy`、`Process`、`CurrentUser`、`LocalMachine` の順。Microsoft の[実行ポリシーの説明](https://learn.microsoft.com/ja-jp/powershell/module/microsoft.powershell.core/about/about_execution_policies)による）。その行が `MachinePolicy` か `UserPolicy` の場合は、グループポリシーの設定です。

| 有効なポリシーの値 | 「許可する」（`Unblock-File`） | 手順 3 の `-ExecutionPolicy Bypass` |
|---|---|---|
| `RemoteSigned`（Windows の既定） | 使えます。拒否の原因が、ダウンロード元のマークの場合です。グループポリシーの設定でも使えます（組織の運用ルールに従います） | 設定元がグループポリシーではない（`Process`、`CurrentUser`、`LocalMachine`）場合に使えます。グループポリシーの設定は、この指定より優先されるため、使えません |
| `AllSigned` | 使えません（ダウンロード元のマークを外しても、署名が必要です） | `RemoteSigned` と同じです |
| `Restricted` | 使えません（スクリプトを実行できません） | `RemoteSigned` と同じです |

どちらの方法も使えない場合（たとえば、グループポリシーで `AllSigned` が設定されている場合）は、組織の管理者の判断に従い、[手動で導入する](#手動で導入する)手順を使います。内容の確認と署名の検査を省くため、ファイルを経由しない 1 行の実行（`iex`）へ切り替えることは勧めません。

### 手動で導入する

1. 最新の[リリース](https://github.com/scottlz0310/squirrel-notifier/releases/latest)から `SquirrelNotifier-signing.cer` をダウンロードし、[信頼登録](#信頼登録利用する各マシン)します。マシンごとに 1 回だけです。
2. 管理者ではない PowerShell で、`.appinstaller` の固定 URL を指定して導入します。

   ```powershell
   Add-AppxPackage -AppInstallerFile https://github.com/scottlz0310/squirrel-notifier/releases/latest/download/SquirrelNotifier.appinstaller
   ```

## アンインストール

管理者ではない PowerShell で、次の 1 行を実行します。**`uninstall.ps1` は v0.28.0 より後のリリースに添付します。**

```powershell
iex ([Text.Encoding]::UTF8.GetString((iwr -UseBasicParsing https://github.com/scottlz0310/squirrel-notifier/releases/latest/download/uninstall.ps1).Content).TrimStart([char]0xFEFF))
```

スクリプトは次の順に処理し、途中で失敗した場合は理由を表示して中止します。

1. 現在の利用者の MSIX 版を削除する。起動中のアプリは終了します。削除を確認できない場合は、信頼登録を残して中止する。
2. 公開証明書が登録されている場合だけ、解除の処理を管理者権限で実行する（管理者の確認が 1 回表示されます）。この PC のほかの利用者に MSIX 版が残っている場合は、その利用者の更新が失敗しないように、登録を残して終わります。導入の有無を確認できない場合も、登録を残して中止します。削除するのは、拇印がスクリプトに埋め込まれた値と一致する証明書だけです。

導入していない場合と、登録していない場合は、何も変更せずに終わります。管理者の確認を取り消した場合は、同じ 1 行を実行し直すと、解除だけを行います。設定とログ（`%LocalAppData%\SquirrelNotifier`）は削除しません。MSI 版は変更しません。

ほかの利用者がアンインストールした後に同じ 1 行を実行すると、残した登録を解除します。

署名の証明書を[更新](#更新)した後は、最新の `uninstall.ps1` が解除するのは新しい証明書だけです。古い証明書は手動で削除します。

### 内容を確認してからアンインストールする

同じ PowerShell で、手順を 1 つずつ実行します。**エラーが出た場合と、手順 2 でファイルが表示されない場合は、手順 3 に進みません。**

1. 取得します。専用のフォルダー（`%TEMP%\squirrel-notifier-scripts`）の下に、実行ごとの新しいフォルダーを作って保存します。取得に失敗しても、以前のファイルは残らず、ほかの PowerShell で実行中の手順にも影響しません。削除するのは、1 日以上前の、このフォルダーの下の古いフォルダー（途中で止めた回の残り）だけです。

   ```powershell
   $root = Join-Path $env:TEMP 'squirrel-notifier-scripts'
   Get-ChildItem -LiteralPath $root -Directory -ErrorAction SilentlyContinue | Where-Object LastWriteTime -lt (Get-Date).AddDays(-1) | Remove-Item -Recurse -Force
   $folder = New-Item -ItemType Directory -Path (Join-Path $root ([guid]::NewGuid().ToString('N')))
   $path = Join-Path $folder.FullName 'uninstall.ps1'
   iwr -UseBasicParsing https://github.com/scottlz0310/squirrel-notifier/releases/latest/download/uninstall.ps1 -OutFile $path
   ```

2. 今回取得したファイルがあることを確かめて、内容を確認します。

   ```powershell
   Get-Item -LiteralPath $path
   notepad $path
   ```

3. 実行します。

   ```powershell
   powershell -ExecutionPolicy Bypass -File $path
   ```

4. 後片付けとして、この回に作ったフォルダーだけを削除します。

   ```powershell
   Remove-Item -LiteralPath $folder.FullName -Recurse -Force
   ```

   途中で止めた場合の残りは、1 日以上たってから、次の手順 1 が削除するため、増え続けません。親のフォルダー（`squirrel-notifier-scripts`）は、空のまま残ります。

拒否された場合の対処は、導入の[実行ポリシーで拒否される場合](#実行ポリシーで拒否される場合)の表と同じです。どちらの方法も使えない場合は、[手動でアンインストールする](#手動でアンインストールする)手順を使います。

### 手動でアンインストールする

1. 「設定 > アプリ > インストールされているアプリ」で「Squirrel Notifier (MSIX)」をアンインストールします。起動中のアプリは、アンインストールで終了します。
2. この PC のほかの利用者が MSIX 版を使っていないことを確かめてから、「コンピューター証明書の管理」（`certlm.msc`）の「信頼されたユーザー > 証明書」で、公開証明書の登録を削除します。件名（`CN=scottlz0310`）が同じ別の証明書がある場合があるため、拇印が `SquirrelNotifier-signing.cer` と一致するものだけを削除します。

## MSI 版との併用

MSI 版と MSIX 版は併用できません。2 つは同じデータディレクトリを使います。MSIX 版の表示名は、MSI 版（`Squirrel Notifier`）と見分けられるように `Squirrel Notifier (MSIX)` です。乗り換える場合は、[乗り換え](#乗り換え)の手順で、使っている版をアンインストールしてから、もう片方をインストールします。後から入れる側を、次の方法で拒否します。

| 状況 | 動作 |
|---|---|
| MSIX 版がある状態で MSI を新規インストール | インストーラーが中止する。パッケージ別フォルダ `%LocalAppData%\Packages\<パッケージファミリ名>` の有無で判定する（`Package.wxs`） |
| MSI 版がある状態で MSIX 版を起動 | MSIX の導入は防げないため、起動の最初に Windows Installer へ MSI の製品とその状態を問い合わせ、現在の利用者に導入済みなら案内を表示して終了する（広告登録だけの製品は数えない）。購読も自動起動も開始しない |

- 導入済みの MSI の更新、修復、削除は、MSIX 版があっても妨げません。
- パッケージ別フォルダがアンインストール後も残った場合は、MSI をインストールできません。MSIX 版がないことを確認して、そのフォルダを削除します。
- MSI を使わずに実行ファイルを直接置いて使う場合は、検出できません。
- パッケージ名か発行者を変える場合は、`Package.wxs` のフォルダ名も変わります（テストが一致を検証します）。

## 乗り換え

設定とログは `%LocalAppData%\SquirrelNotifier` にあり、どちらの版をアンインストールしても残るため、もう片方の版がそのまま使います。自動起動の設定は引き継がれません。実行中と待機中のレビューがないときに行います。

### MSI 版から MSIX 版へ

1. 最新の[リリース](https://github.com/scottlz0310/squirrel-notifier/releases/latest)に、`SquirrelNotifier-<版>-x64.msix`、`SquirrelNotifier.appinstaller`、`SquirrelNotifier-signing.cer` の 3 つが添付されていることを確認します。**そろっていない場合は、MSI 版を削除せずに作業を止めます。**
2. 公開証明書をダウンロードし、[信頼登録](#信頼登録利用する各マシン)します。
3. トレイアイコンの右クリックメニューの「終了」で、アプリを終了します。**終了せずにアンインストールすると、削除は成功しても、起動中のプロセスが残ります。**
4. 「設定 > アプリ > インストールされているアプリ」で「Squirrel Notifier」をアンインストールします。スタートメニューの項目と、自動起動タスクも削除されます。
5. [導入](#導入)の 1 行（または手動の手順 2）で MSIX 版を導入し、スタートメニューの「Squirrel Notifier (MSIX)」から起動します。
6. ログオン時に起動する場合は、設定画面の「自動起動」を有効にします（[既定は無効](#自動起動)です）。

### MSIX 版から MSI 版へ

1. [アンインストール](#アンインストール)の 1 行で、MSIX 版の削除と信頼登録の解除を行います。MSIX 版に戻す予定がある場合は、手動の手順 1 だけを行います。
2. MSI をインストールし、スタートメニューの「Squirrel Notifier」から起動します。新規インストールのため、自動起動タスクを登録します。登録されない環境では、設定画面の「自動起動」を有効にします。

Windows Sandbox（OS build 26100、Smart App Control は Sandbox 内で無効化）で、v0.26.1 の MSI から開発版の MSIX へ、続けて開発版の MSI へ乗り換え、設定の引き継ぎ、削除されるもの、再インストールを確認しました。アンインストールは `msiexec /x` と `Remove-AppxPackage` で行い、設定アプリの画面操作は確認していません。

## 構成

| 場所 | 内容 |
|---|---|
| `winui3/SquirrelNotifier.Msix/AppxManifest.xml` | マニフェスト。版は生成時に csproj の `<Version>`（4 番目は 0）へ置き換える |
| `winui3/SquirrelNotifier.Msix/Assets/` | ロゴ。`assets/squirrel-notifier.png` から作成した |
| `winui3/SquirrelNotifier.Msix/SquirrelNotifier-signing.cer` | 署名の公開証明書 |
| `scripts/Build-MsixPackage.ps1` | 生成（手元の証明書を指定すれば署名もする） |
| `scripts/Complete-ReleasePackage.ps1` | 公開の工程の署名と、`.appinstaller`・`install.ps1`・`uninstall.ps1`・checksum の生成 |
| `scripts/Install-SquirrelNotifier.ps1` | `install.ps1` の雛形。値は `scripts/Get-ReleaseScriptContent.ps1` が定義元から置き換える |
| `scripts/Uninstall-SquirrelNotifier.ps1` | `uninstall.ps1` の雛形。値の置き換えは `install.ps1` と同じ |

パッケージ名は `scottlz0310.SquirrelNotifier`、発行者は `CN=scottlz0310` です。どちらかを変えると、導入済みの環境を更新できなくなります。

## 仮想化の除外

パッケージ化したアプリが `AppData` に新しく作るファイルは、既定ではアプリ専用の場所に書かれ、ほかのプロセスから読めません。`review-status.json` などの[公開契約](review-status-contract.md)を保つため、`%LocalAppData%\SquirrelNotifier` を `ExcludedDirectory` で除外し、必要な制限付き capability `unvirtualizedResources` を宣言します。起動したエージェント CLI（パッケージ外の exe）は仮想化されません（#569 の検証結果）。

## 生成

```powershell
dotnet publish winui3\SquirrelNotifier.WinUI3\SquirrelNotifier.WinUI3.csproj -c Release -r win-x64 --self-contained true -p:Platform=x64 -o publish\x64
.\scripts\Build-MsixPackage.ps1 -PayloadDirectory publish\x64
```

対象は x64 だけで、実行ファイルが x64 でなければ生成前に失敗します。生成と署名がすべて成功してから出力先を置き換えるため、失敗しても同じ版の既存パッケージは残ります。

`makeappx` と `signtool` は、`Directory.Packages.props` が指定する `Microsoft.Windows.SDK.BuildTools` の NuGet パッケージから解決します。署名するには `-CertificateThumbprint`（`CurrentUser\My` の証明書）と、必要に応じて `-TimestampUrl` を指定します。

## 試験導入

未署名のパッケージは導入できません。手元のマシンの証明書ストアを変えないよう、試験は Windows Sandbox で行います。

```powershell
# Sandbox 内の管理者 PowerShell で実行する
$cert = New-SelfSignedCertificate -Type Custom -Subject 'CN=scottlz0310' -KeyUsage DigitalSignature `
    -CertStoreLocation Cert:\CurrentUser\My -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
Export-Certificate -Cert $cert -FilePath .\msix-test.cer
signtool sign /fd SHA256 /sha1 $cert.Thumbprint .\SquirrelNotifier-<版>-x64.msix
Import-Certificate -FilePath .\msix-test.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople
Add-AppxPackage .\SquirrelNotifier-<版>-x64.msix
```

配布する MSIX は、公開の工程が次の節の証明書で署名します。

## 公開と配信

`publish-release.yml` の手順は[リリース運用](release-automation.md)を参照してください。MSIX に関係する部分は次のとおりです。

1. ビルドのジョブは、MSI と未署名の MSIX を作ります。
2. CI とランブックの確認が済んだ後、署名のジョブが `Complete-ReleasePackage.ps1` を実行します。署名の鍵を使えるのはこのジョブだけで、依存の復元やビルドはしません。
   - 鍵の拇印がコミットされた公開証明書と一致し、件名がマニフェストの Publisher と一致し、有効期間内の場合だけ署名します。それ以外は公開を止めます。
   - 実行環境の Windows SDK の `signtool` で署名し、タイムスタンプを付けます。鍵は署名の間だけ証明書ストアに置きます。
   - 署名の検証（署名のジョブと、公開前の確認）は、公開証明書をその実行環境の `LocalMachine\TrustedPeople` へ一時的に登録し、状態が `Valid` の場合だけ合格します。管理者権限が要ります。
3. `.appinstaller`、公開証明書、`install.ps1`、`uninstall.ps1`、checksum をそろえて draft に添付します。
4. draft から取得し直して、checksum、署名者とタイムスタンプ、MSIX の識別子と版、中の実行ファイルの ProductVersion（対象 SHA を含む）、公開証明書、`.appinstaller`、`install.ps1`、`uninstall.ps1` の内容を確認してから公開します。

Release に添付するファイルは次のとおりです。

| ファイル | 内容 |
|---|---|
| `SquirrelNotifier-Setup-<版>-x64.msi` | MSI インストーラー |
| `SquirrelNotifier-<版>-x64.msix` | 署名した MSIX |
| `SquirrelNotifier.appinstaller` | 導入と更新の確認に使う。固定 URL を保つため、名前に版を含めない |
| `SquirrelNotifier-signing.cer` | 信頼登録する公開証明書 |
| `install.ps1` | 信頼登録と導入を行う。期待する証明書の拇印を埋め込むため、名前に版を含めない |
| `uninstall.ps1` | アプリの削除と信頼登録の解除を行う。解除する証明書の拇印を埋め込む |
| `checksums-x64.txt` | 上の 6 件の SHA256 |

`.appinstaller` の自身の URI は `releases/latest/download/SquirrelNotifier.appinstaller` で、導入したマシンはこの URI を記録します。`MainPackage` の URI は、その版のタグの MSIX を指します。適用は利用者がアプリで選んだ場合だけ行うため、`UpdateSettings`（OS の自動更新）は指定しません。

## 公開後の確認

配布 E2E は使い捨ての鍵と手元の配信先で確認し、管理者として実行するため、次は公開したリリースで確認します。実デスクトップの
ランブックは、常駐中の MSI 版と併用できないため、MSIX 版を対象にしません。結果は
[#569](https://github.com/scottlz0310/squirrel-notifier/issues/569) に記録します。確認には、Smart App Control が
オフで、MSI 版がないマシンを使います。

最初に MSIX を添付したリリース:

- [ ] Release に MSI、MSIX、`.appinstaller`、公開証明書、`checksums-x64.txt` の 5 件があり、latest がその版を指す
- [ ] 公開証明書を信頼登録し、固定 URL の `.appinstaller` を指定して導入、起動できる
- [ ] `review-status.json` と `statusline-summary.json` を、パッケージ外のプロセスから読める
- [ ] 設定画面で自動起動を有効にすると、ログオン時にトレイへ常駐する
- [ ] パッケージ版から reviewer を起動し、完了まで確認できる
- [ ] MSI 版を使っていたマシンで、[乗り換え](#msi-版から-msix-版へ)の手順で移れる

`install.ps1` を最初に添付したリリース:

- [ ] Release に `install.ps1` があり、`checksums-x64.txt` に含まれる
- [ ] 証明書が未登録のマシンで、管理者ではない PowerShell の 1 行で導入でき、管理者の確認は 1 回だけ表示される（Windows PowerShell 5.1 と PowerShell 7）
- [ ] 導入後に、アプリ内で次の版への更新を適用できる

`uninstall.ps1` を最初に添付したリリース:

- [ ] Release に `uninstall.ps1` があり、`checksums-x64.txt` に含まれる
- [ ] 管理者ではない PowerShell の 1 行で、アプリの削除と信頼登録の解除ができ、設定とログが残る
- [ ] 続けて `install.ps1` で導入し直せる

その次のリリース:

- [ ] 前の版の MSIX 版が常駐中に更新を通知し、「更新して再起動」で新版になる（再インストールは不要）

## 署名証明書

配布する MSIX は、自己署名のコード署名証明書（CA ではない末端の証明書、件名はマニフェストの Publisher）で署名します。有効期限は 3 年で、署名にはタイムスタンプを付けます。秘密鍵は GitHub の Environment `msix-signing`（`main` ブランチ限定）の secret にだけ置き、リポジトリや手元のファイルには残しません。公開証明書は `winui3/SquirrelNotifier.Msix/SquirrelNotifier-signing.cer` としてコミットします。

### 作成と登録（署名鍵を管理する人）

リポジトリの管理権限で `gh` にログインした Windows の PowerShell 7 で実行します。管理者権限は要りません。

```powershell
./scripts/create-cert.ps1
```

Environment の用意、証明書の作成、secret `MSIX_SIGNING_PFX` の登録、公開証明書の書き出し、手元の証明書ストアからの削除までを行います。書き出された公開証明書をコミットします。Environment が `main` ブランチ以外の規則（タグ用を含む）を持つ場合やブランチを限定していない場合は、設定を変えずに停止します。証明書か secret が既にある場合は、`-Force` を指定しなければ何も作りません。

登録先は引数で変えられません。同じ出力先に対する実行は 1 つに限り、別の実行がある場合は何も変えずに停止します。別の端末や別の clone から同時に実行しないでください（そのロックは及びません）。

署名の鍵は、秘密鍵を含む PFX を Base64 にした secret 1 つです。PFX にパスワードは付けません。公開証明書を一時ファイルに書き出せることを確かめてから secret を登録し、成功した場合に出力先を置き換えます。登録や置き換えに失敗した場合は、出力先を変えずに新しい公開証明書の一時ファイルを残して知らせます。原因を直して `-Force` を付けて実行し直します。

### 信頼登録（利用する各マシン）

[導入](#導入)の `install.ps1` は、この登録を行います。手動で行う場合は、管理者の PowerShell で、公開証明書（リリースに添付した `SquirrelNotifier-signing.cer`）を「信頼されたユーザー」へ登録します。登録すると、この鍵で署名したパッケージをそのマシンに導入できるようになります。管理者の PowerShell はダウンロード先と別のフォルダで始まるため、ファイルの場所を指定します。

```powershell
Import-Certificate -FilePath "$env:USERPROFILE\Downloads\SquirrelNotifier-signing.cer" -CertStoreLocation Cert:\LocalMachine\TrustedPeople
```

### 更新

期限が切れる前に `./scripts/create-cert.ps1 -Force` で作り直し、公開証明書をコミットします。件名が同じなのでパッケージの識別子は変わりません。**`-Force` を実行すると、公開の workflow が使う secret はその時点で新しい鍵に切り替わります。公開証明書をコミットして、利用する各マシンへの信頼登録が終わるまで、リリースを公開しません。** `install.ps1` は公開中のリリースの証明書を登録するため、公開前の新しい証明書は[手動](#信頼登録利用する各マシン)で登録します。公開した後に登録する場合は、`install.ps1` を実行し直します（導入済みの環境では、登録だけを行います）。 登録していないマシンでは、更新の適用が失敗します。secret の鍵とコミットされた公開証明書が一致しない間は、署名のジョブが公開を止めます。導入済みのアプリは、期限が切れても動き続けます。鍵が漏れた場合は、作り直したうえで、各マシンから古い証明書を削除します。

## 自動起動

パッケージ版は、タスクスケジューラの代わりにマニフェストのスタートアップタスク（`SquirrelNotifierStartup`）を使います。設定画面の「自動起動」で切り替え、有効にするとログオン時にトレイへ常駐します。

- 既定は無効です。一度アプリを起動して、設定画面で有効にします。
- Windows の「設定 > アプリ > スタートアップ」で無効にした場合は、アプリからは有効にできません。同じ画面で有効にします。
- 引数は渡さず、起動の種別（`StartupTask`）でトレイ常駐を判定します。
- タスクスケジューラのタスク `Squirrel Notifier` は、パッケージ版の設定画面では扱いません。MSI のアンインストールはこのタスクも削除します。MSI を使わずに登録したタスクが残っている場合は、手動で削除します。

## 更新の適用

`.appinstaller` から導入したパッケージは、アプリ内で更新を適用して再起動します。

1. 更新の確認は、導入に使った `.appinstaller` を取得し、`MainPackage` の版を実行中のパッケージの版と比べます。確認の契機は、ウィンドウを表示する起動、トレイメニューの「アプリの更新を確認」、常駐中の定期確認です。
2. 「更新して再起動」を選ぶと、実行中のレビューがなくなり、起動から 65 秒が経過するまで待ちます。Windows は起動から 60 秒未満のプロセスを再起動しないためです。待つ間は新しいレビューを開始せず、「アプリの更新を確認」から取りやめられます。待つ理由（実行中のレビュー、起動からの経過）と、起動からの待機の残り時間は、待機のダイアログに表示します（表示した時点の値です）。
3. 購読を止めて適用が終わるまで開始を受け付けないようにし、保留中のレビューと、PR の状態確認などの処理中のレビュー（受信後に同じ PR の reviewer を起動した分は除く）を `update-carryover.json` に保存してから、`RegisterApplicationRestart` と `PackageManager.AddPackageByUriAsync`（`ForceTargetAppShutdown`）で適用します。追加の capability は要りません。適用を始めるとトレイ通知で知らせ、ウィンドウの見出しとトレイアイコンの説明に「更新をダウンロード中」と表示し、Windows から最初の進捗の通知を受けた時点で「更新を登録中」に切り替えます。進捗率は表示しません。Windows の進捗は、ダウンロードの間は届かず、32% までが一度に届いた後は再起動まで増えないためです（Windows 11 26100 で確認）。受けた通知の値は、`winui3.log` に「適用の進捗の通知を受けました: N%」として記録します（Windows Sandbox での更新では、1% から 32% までが、ダウンロードの後に同じ秒の中で届きました）。適用の終盤は、ウィンドウが操作に応答しません。続けて Windows がアプリに終了を通知し、アプリは[通知を受けて終了](#終了の通知への対応)します。
4. 再起動後、保存したレビューを受信したときと同じ経路で処理します。ウィンドウを表示していなかった場合は `--tray` で起動します。再起動の引数には、更新の前の版を `--updated-from=<版>` で渡し、起動した新版は、版が変わっていれば「バージョン X から Y に更新しました。」とトレイから通知します（Windows が再起動したプロセスにだけ引数が届くため、状態のファイルは使いません）。版が変わっていない場合は、更新が適用されていないため通知せず、`winui3.log` に記録します。更新の適用でない起動では何も出しません。引数を渡すのは更新を適用する旧版なので、この通知は、この機能を含む版から、次の版へ更新したときから出ます（この機能を含む最初の版への更新では、旧版が引数を渡さないため出ません）。実機で確認するときは、この機能を含む版から、別の版へアプリ内で更新します。

適用に失敗した場合と、再起動されずに戻った場合は、適用中の表示を消してトレイに理由を通知し、購読を再開します。保存した引き継ぎは破棄し、削除できない場合は `update-carryover.discarded` に記録して、次の起動で処理しません。`.msix` を直接導入した場合は、MSI 版と同じく GitHub の最新リリースを確認してリリースページを開きます。

### 終了の通知への対応

MSIX の更新と削除は、起動中のアプリのトレイの隠しウィンドウとメインウィンドウに `WM_QUERYENDSESSION`、`WM_ENDSESSION`、`WM_CLOSE` を順に送ります。アプリは通常、閉じる要求を取り消してトレイに隠れるため、メインウィンドウとトレイの隠しウィンドウで `WM_ENDSESSION` を受け取り（`SessionEndSubscription`）、トレイメニューの「終了」と同じ処理で終了します。

- 通知の後の `WM_CLOSE` は処理しません。トレイの隠しウィンドウが閉じる要求で破棄されると、所有されるポップアップも破棄され、終了の処理でトレイアイコンを破棄する時にアクセス違反で異常終了します。
- 監視は、トレイアイコンを破棄した後に解除します。先に解除すると、破棄の途中で届いた `WM_CLOSE` でメインウィンドウが閉じ、後始末が完了してもメッセージループを抜けずにプロセスが残ります（#621。実機では、解除の順序を変えると、削除にかかる時間が 33.4 秒から 2 秒未満になりました）。
- 通知を受けて終了しないと、Windows は約 30 秒後にプロセスを強制終了し、応答停止（`Application Hang` と `MoAppHang`）として記録します。
- この対応の対象は MSIX の更新と削除です。ログオフとシャットダウンでは、終了の処理の完了を保証しません。Windows は、各アプリが `WM_ENDSESSION` の処理から戻るとセッションを終えられますが、アプリは処理を抜けてから終了するためです。
- 起動中のまま削除・更新する確認を Windows Sandbox で行う場合は、起動ごとに新しい Sandbox を使い、更新は異なる版へ進めます。同じ Sandbox で同じ版の組の更新を繰り返すと、2 回目以降は再起動しなくなります（Windows が何も記録せずに再起動しません。原因は未確認）。新しい Sandbox で、異なる版へ続けて 5 回更新したときは、5 回とも再起動しました（#621）。
- 終了が遅れた場合に止まった位置を調べられるよう、アプリは終了の各段階を `winui3.log` に `終了処理:` として記録します。終了の要求から 5 秒経っても終了していない場合は、5 秒ごと（最大 6 回）に、最後の段階、残っているウィンドウ、スレッド数を `[WARN]` で記録します（#621）。
- 手元のビルドで削除の経路を確かめるには、開発者モードの実機で、配布と同じ指定で publish し、`winui3/SquirrelNotifier.Msix` の `Assets` と `AppxManifest.xml`（`Version` を書き換える）を加えて `Add-AppxPackage -Register <AppxManifest.xml>` で登録し、起動してから `Remove-AppxPackage` にかかる時間を測ります。署名、証明書の登録、リリースは要りません。導入済みのパッケージは先に削除し、終わったら公開版を入れ直します。自動起動の登録は削除で外れるため、設定し直します。#621 の事象は、Sandbox と、パッケージ化しない隔離環境では再現しませんでした。

### 常駐中の定期確認と通知

常駐中の定期確認は、MSI 版も同じです。

- 起動の 15 分後に最初の確認を行い、以降は前回の確認から 6 時間が経過した後に確認します。間隔は 15 分ごとに時計で判定するため、スリープ中の時間も経過に含まれます。
- まだ知らせていない版だけをトレイ通知で知らせます。起動時や手動の確認でダイアログに表示した版と、「このバージョンをスキップ」を選んだ版は通知しません。知らせた版の記録は、アプリを終了すると消えます。
- 通知を選ぶと、ウィンドウを開いて更新を確認し直し、ダイアログを表示します。後から別の通知が表示された場合は、更新の通知を選んでも何も起きません。トレイメニューの「アプリの更新を確認」を使います。
- 通知だけでは適用しません。確認の失敗はログに残し、次の時期まで待ちます。
- トレイ通知は数秒で消えて通知センターに残らないため、新しい版がある間はトレイアイコンに印を付け、ツールチップと右クリックメニューの項目を「更新があります（版）」にします。確認で更新が無いと分かった場合と、その版をスキップした場合に消えます。確認の失敗では変えません。

### 実験で確認した挙動

Windows Sandbox（OS build 26100）で、`runFullTrust` だけを持つ実験用アプリで確認しました。

| 操作 | 結果 |
|---|---|
| `.appinstaller` を指定した適用（起動から 60 秒以上） | 旧プロセスが閉じ、新版が指定の引数で起動する。`.appinstaller` の関連付けとスタートアップタスクの状態は維持される |
| 起動から 60 秒未満の適用 | 適用されるが、再起動されない |
| `.appinstaller` に `DeferRegistrationWhenPackagesAreInUse` | `0x80070057` で失敗する |
| `.msix` に Defer を指定して `AppInstance.Restart` | 旧版のまま起動し直し、全プロセスの終了後に適用される |
