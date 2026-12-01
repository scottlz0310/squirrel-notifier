# scripts フォルダ概要

## MSIX（#569）
- `Build-MsixPackage.ps1`: アプリのビルド出力から MSIX を生成します。手順は [MSIX パッケージ](../docs/msix.md) を参照してください。
- `Get-ProjectVersion.ps1`: csproj の `<Version>` を取得します。MSI と MSIX の生成で共有します。
- `create-cert.ps1`: MSIX の署名に使う自己署名証明書を作り、秘密鍵を GitHub の Environment の secret に登録して、公開証明書を書き出します。手順は [MSIX パッケージ](../docs/msix.md#署名証明書) を参照してください。`Remove-CertificateWithKey.ps1` は、そこで使う証明書の削除です。

## 開発用フック
Lefthook が実行します。実行する内容と時期は `lefthook.yml` が定義します。

- `scripts/hooks/pre-commit-checks.ps1`: コミット前の品質・秘密情報チェック。
- `scripts/check-code-behind-size.ps1`: コミット前の code-behind の行数チェック。
- `scripts/hooks/pre-commit-format.ps1`: コミット前フォーマットチェック。
- `scripts/hooks/pre-commit-build.ps1`: コミット前ビルドチェック。
- `scripts/hooks/pre-commit-test.ps1`: プッシュ前テスト（カバレッジ閾値を含む）。

## その他
- `scripts/setup-dev.ps1`: 初回セットアップ（Lefthook の Git フックの設定と、NuGet の復元）。
- `Build-ReleasePackage.ps1`: publish、MSI、未署名の MSIX を生成します。
- `Uninstall-SquirrelNotifier.ps1`: Release に添付する `uninstall.ps1` の雛形です。MSIX の削除と、署名証明書の信頼登録の解除を行います。
- `Install-SquirrelNotifier.ps1`: Release に添付する `install.ps1` の雛形です。署名証明書の信頼登録と MSIX の導入を行います。`Get-ReleaseScriptContent.ps1` が、値を定義元から置き換えて生成します。
- `Complete-ReleasePackage.ps1`: 公開の工程で MSIX に署名し、`.appinstaller`、公開証明書、`install.ps1`、`uninstall.ps1`、checksum をそろえます。`Invoke-MsixSigning.ps1`（署名鍵と公開証明書の一致の検査と署名）、`Add-SigningCertificate.ps1`、`Assert-MsixSignature.ps1`、`Add-TrustedPeopleCertificate.ps1`（検証の間だけの信頼登録）、`Get-AppInstallerContent.ps1`、`Get-ReleaseAssetNames.ps1`（添付するファイル名）を使います。
- `Assert-ReleaseMsix.ps1`: 配布する MSIX、公開証明書、`.appinstaller` を公開前に検証します。
- `Get-MsiPayloadProductVersion.ps1`: MSI を導入せずに展開し、中の実行ファイルの ProductVersion を読みます。公開前の検証と配布 E2E が使います。
- `Read-ReviewStatus.ps1`: MSI の更新と MSIX の E2E が、公開状態（`review-status.json`）を読みます。アプリの置き換えと重なる共有違反は読み直します。
- `RunbookWorktree.ps1`: 実デスクトップ E2E ランブックの別の作業ツリーを、決まった場所に作成・削除し、実行する場所を確認します。
- `Assert-CiChecksPassed.ps1`: 指定コミットで CI の必須ジョブ（GitHub Actions の check run）が成功していることを確認します。`publish-release.yml` の `verify-ci` が finalize 前に使います。
- `Assert-ReleaseCommit.ps1`: タグ作成前に、安定版のコミットタイトル・csproj・CHANGELOG の一致を確認します。
- `Manage-DraftReleaseAssets.ps1`: 固定 SHA の draft に配布物と日本語ノートを添付し、再取得して checksum、MSI、MSI の中の EXE の version/SHA、MSIX と `.appinstaller` を検証します。手順は [リリース運用](../docs/release-automation.md) を参照してください。

