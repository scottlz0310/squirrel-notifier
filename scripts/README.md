# scripts フォルダ概要

## MSIX（#569）
- `Build-MsixPackage.ps1`: アプリのビルド出力から MSIX を生成します。手順は [MSIX パッケージ](../docs/msix.md) を参照してください。
- `Get-ProjectVersion.ps1`: csproj の `<Version>` を取得します。MSI と MSIX の生成で共有します。
- `create-cert.ps1`: MSIX の署名に使う自己署名証明書を作り、秘密鍵を GitHub の Environment の secret に登録して、公開証明書を書き出します。手順は [MSIX パッケージ](../docs/msix.md#署名証明書) を参照してください。`Remove-CertificateWithKey.ps1` は、そこで使う証明書の削除です。

## 開発用フック
- `scripts/hooks/pre-commit-format.ps1`: コミット前フォーマットチェック。
- `scripts/hooks/pre-commit-build.ps1`: コミット前ビルドチェック。
- `scripts/hooks/pre-commit-test.ps1`: プッシュ前テスト（カバレッジ閾値を含む）。

## その他
- `scripts/setup-dev.ps1`: 初回セットアップ（pre-commit インストール、NuGet 復元など）。
- `Build-ReleasePackage.ps1`: publish、MSI、checksum を生成します。
- `Get-MsiPayloadProductVersion.ps1`: MSI を導入せずに展開し、中の実行ファイルの ProductVersion を読みます。公開前の検証と配布 E2E が使います。
- `Assert-CiChecksPassed.ps1`: 指定コミットで CI の必須ジョブ（GitHub Actions の check run）が成功していることを確認します。`publish-release.yml` の `verify-ci` が finalize 前に使います。
- `Assert-ReleaseCommit.ps1`: タグ作成前に、安定版のコミットタイトル・csproj・CHANGELOG の一致を確認します。
- `Manage-DraftReleaseAssets.ps1`: 固定 SHA の draft に配布物と日本語ノートを添付し、再取得して checksum、MSI、MSI の中の EXE の version/SHA を検証します。手順は [リリース運用](../docs/release-automation.md) を参照してください。

