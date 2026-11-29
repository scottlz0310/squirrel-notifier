# MSIX パッケージ

MSI に加えて、MSIX（自己署名 + 信頼ストア登録 + `.appinstaller`）の配布を追加します（[#569](https://github.com/scottlz0310/squirrel-notifier/issues/569)）。MSI の配布は続けます。**現在のリリースに MSIX は含まれません。**

## MSI 版との併用

MSI 版と MSIX 版は併用できません。2 つは同じデータディレクトリを使います。MSIX 版の表示名は、MSI 版（`Squirrel Notifier`）と見分けられるように `Squirrel Notifier (MSIX)` です。乗り換える場合は、使っている版を「インストールされているアプリ」でアンインストールしてから、もう片方をインストールします。後から入れる側を、次の方法で拒否します。

| 状況 | 動作 |
|---|---|
| MSIX 版がある状態で MSI を新規インストール | インストーラーが中止する。パッケージ別フォルダ `%LocalAppData%\Packages\<パッケージファミリ名>` の有無で判定する（`Package.wxs`） |
| MSI 版がある状態で MSIX 版を起動 | MSIX の導入は防げないため、起動の最初に Windows Installer へ MSI の製品とその状態を問い合わせ、現在の利用者に導入済みなら案内を表示して終了する（広告登録だけの製品は数えない）。購読も自動起動も開始しない |

- 導入済みの MSI の更新、修復、削除は、MSIX 版があっても妨げません。
- パッケージ別フォルダがアンインストール後も残った場合は、MSI をインストールできません。MSIX 版がないことを確認して、そのフォルダを削除します。
- MSI を使わずに実行ファイルを直接置いて使う場合は、検出できません。
- パッケージ名か発行者を変える場合は、`Package.wxs` のフォルダ名も変わります（テストが一致を検証します）。

## 構成

| 場所 | 内容 |
|---|---|
| `winui3/SquirrelNotifier.Msix/AppxManifest.xml` | マニフェスト。版は生成時に csproj の `<Version>`（4 番目は 0）へ置き換える |
| `winui3/SquirrelNotifier.Msix/Assets/` | ロゴ。`assets/squirrel-notifier.png` から作成した |
| `scripts/Build-MsixPackage.ps1` | 生成と署名 |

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

配布する MSIX の署名は、次の節の証明書を使います。公開の workflow での署名は未対応です（#569）。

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

管理者の PowerShell で、公開証明書を「信頼されたユーザー」へ登録します。登録すると、この鍵で署名したパッケージをそのマシンに導入できるようになります。

```powershell
Import-Certificate -FilePath .\SquirrelNotifier-signing.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople
```

### 更新

期限が切れる前に `./scripts/create-cert.ps1 -Force` で作り直し、公開証明書をコミットします。件名が同じなのでパッケージの識別子は変わりません。**`-Force` を実行すると、公開の workflow が使う secret はその時点で新しい鍵に切り替わります。公開証明書をコミットして、利用する各マシンへの信頼登録が終わるまで、リリースを公開しません。** 登録していないマシンでは、更新の適用が失敗します。導入済みのアプリは、期限が切れても動き続けます。鍵が漏れた場合は、作り直したうえで、各マシンから古い証明書を削除します。

## 自動起動

パッケージ版は、タスクスケジューラの代わりにマニフェストのスタートアップタスク（`SquirrelNotifierStartup`）を使います。設定画面の「自動起動」で切り替え、有効にするとログオン時にトレイへ常駐します。

- 既定は無効です。一度アプリを起動して、設定画面で有効にします。
- Windows の「設定 > アプリ > スタートアップ」で無効にした場合は、アプリからは有効にできません。同じ画面で有効にします。
- 引数は渡さず、起動の種別（`StartupTask`）でトレイ常駐を判定します。
- タスクスケジューラのタスク `Squirrel Notifier` は、パッケージ版の設定画面では扱いません。MSI のアンインストールはこのタスクも削除します。MSI を使わずに登録したタスクが残っている場合は、手動で削除します。

## 更新の適用

`.appinstaller` から導入したパッケージは、アプリ内で更新を適用して再起動します。

1. 更新の確認は、導入に使った `.appinstaller` を取得し、`MainPackage` の版を実行中のパッケージの版と比べます。確認の契機は、ウィンドウを表示する起動、トレイメニューの「アプリの更新を確認」、常駐中の定期確認です。
2. 「更新して再起動」を選ぶと、実行中のレビューがなくなり、起動から 65 秒が経過するまで待ちます。Windows は起動から 60 秒未満のプロセスを再起動しないためです。待つ間は新しいレビューを開始せず、「アプリの更新を確認」から取りやめられます。
3. 購読を止めて適用が終わるまで開始を受け付けないようにし、保留中のレビューを `update-carryover.json` に保存してから、`RegisterApplicationRestart` と `PackageManager.AddPackageByUriAsync`（`ForceTargetAppShutdown`）で適用します。追加の capability は要りません。
4. 再起動後、保存したレビューを受信したときと同じ経路で処理します。ウィンドウを表示していなかった場合は `--tray` で起動します。

適用に失敗した場合と、再起動されずに戻った場合は、トレイに理由を通知し、購読を再開します。`.msix` を直接導入した場合は、MSI 版と同じく GitHub の最新リリースを確認してリリースページを開きます。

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

## 未対応

`.appinstaller` の配信、リリース工程への組み込み、MSI から乗り換える手順の案内は未対応です（#569）。
