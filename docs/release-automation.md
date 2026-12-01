# リリースの準備と公開

`scottlz0310/release-automate` の reusable workflow（prepare / publish / finalize）を使う。3 つは同じコミット SHA に固定し、
版と SHA は [prepare-release.yml](../.github/workflows/prepare-release.yml) と
[publish-release.yml](../.github/workflows/publish-release.yml) の指定を正とする。Squirrel Notifier 側は x64 の配布物生成、
日本語ノートの合成、CI・ランブック・配布物の検証を担当する。安定版 `X.Y.Z` のみを受け付ける。

## 準備 PR

1. main の `Prepare Release` を手動実行し、`target_version` に `0.17.0` のような安定版を指定する。
2. GitHub App が `release/vX.Y.Z` の PR を作成する。csproj、CHANGELOG のバージョン節、比較リンクを確認する。
   本文は日本語の `.github/RELEASE_PREPARATION_TEMPLATE.md` に置き換える。
3. 準備の変更をすべて済ませてから、実装セッションとは別のセッションで
   [実デスクトップのランブック](../tests/e2e/agent-runbooks/README.md) を実行する。追加コミットは結果 JSON だけにする。
4. 同一 HEAD の CI・Runbook Guard の成功と独立レビュー、未解決スレッド 0 件を確認する。
5. 明示的なマージ許可を得て Squash merge する。コミットのタイトルを **`chore(release): vX.Y.Z`** にする。
   通常の PR 番号の接尾辞を付けず、この形式を維持する。

Organization の `RELEASE_BOT_CLIENT_ID` / `RELEASE_BOT_PRIVATE_KEY` を準備 workflow に渡す。
鍵の管理・ローテーションは release-automate 側の責務で、個別 repo に秘密鍵を置かない。

## 公開承認

`Release` は main へのリリースコミットだけで開始し、最初の `authorize` ジョブが
GitHub Environment **`release`** の承認を待つ。マージだけではタグ・draft の作成を開始しない。

Environment は次の保護設定を必須とする。workflow の名前だけでは承認を強制できないため、
GitHub 側の設定も維持する。

- required reviewer: `scottlz0310-user`
- deployment branch: `main` のみ
- 管理者による承認のバイパス: 無効
- 自己承認の禁止: 無効（個人開発でもマージと公開を別の操作として承認できるようにする）

公開する対象 SHA と version を確認してから Environment を承認する。
エージェントはマージ許可を公開許可として扱わず、承認操作を自律実行しない。

MSIX の署名ジョブは、別の Environment **`msix-signing`**（deployment branch は `main` のみ、承認者なし）の
secret を使う。作成と鍵の更新は [MSIX パッケージ](msix.md#署名証明書) を参照する。

## 承認後の流れ

1. タイトル・csproj・CHANGELOG の安定版の一致を検証する。
2. reusable publish が main のトリガー SHA に固定したタグと **draft** を作成する。
3. 同じ SHA を checkout して `Build-ReleasePackage.ps1` で MSI と未署名の MSIX を生成する。
   同時に同じ SHA の `build-and-test` / `headless-e2e` / `distribution-e2e` / `msix-e2e` / `lint` の成功を待ち、
   直前の main を base としてランブックの結果を再検証する。Squash merge 後は main の履歴に
   testedCommit が含まれないため、記録した SHA を origin から明示 fetch して比較する。
   取得できなければ公開を停止する。準備ブランチはマージ後に削除してよい。
4. 3 の確認がそろったら、Environment `msix-signing` の署名ジョブが `Complete-ReleasePackage.ps1` で
   MSIX に署名し、`.appinstaller`、公開証明書、`install.ps1`、`uninstall.ps1`、checksum をそろえる。署名の鍵がコミットされた
   公開証明書と一致しなければ停止する（[MSIX パッケージ](msix.md#公開と配信)）。
5. `extract-release-notes.ps1` が CHANGELOG と RELEASE_TEMPLATE を合成する。テンプレートの
   `<!-- after: x.y.z -->` から `<!-- /after -->` までは、x.y.z より後の版だけに載せる（過去の版の本文を
   再適用しても、その版に無い配布物を案内しない）。
   固定 SHA の draft であることを確認し、配布物と日本語ノートを添付する。
6. draft から配布物をダウンロードし、ノート一致、配布物の SHA256、
   MSI の ProductVersion と同一版の MajorUpgrade、更新時だけ Costing 前に適用するファイル選択規則とタスク保持条件、MSI の中の EXE の `X.Y.Z+<対象 SHA>`（`msiexec /a` で展開して読む）を検証する。
   MSIX は、署名者とタイムスタンプ、識別子と版、中の EXE の `X.Y.Z+<対象 SHA>`、公開証明書、`.appinstaller`、`install.ps1`、`uninstall.ps1` の内容を検証する。
7. 検証成功を `needs` で受けた reusable finalize だけが公開する。

タグは GITHUB_TOKEN で作成するため、タグ push から別 workflow が起動することに依存しない。
一連の caller の依存関係で最後まで接続する。配布物の名前と日本語ノートの原稿は変更しない。

## 失敗・再実行

検証失敗時は draft のまま停止する。原因を修正した上で同じ run を再実行する。
同じ SHA の draft は再利用し、添付ジョブが asset を置換した後、毎回再取得・検証する。
タグが異なる SHA を指す場合は停止する。コードの修正で対象 SHA が変わる場合は、
新しい準備とランブックの再実行が必要になる。タグの移動・削除を自動で行わない。
公開済み Release は再実行しても添付・公開し直さない。

公開済みの本文の修正には既存の `Reapply Release Notes` を使用する。
既定の preview を確認し、明示許可後に `apply: true` を使う。

配布物の構成を変えた後の最初のリリースでは、公開後のタグ SHA、Release の targetCommitish、
配布物、日本語ノート、latest を確認する。MSIX は[公開後の確認](msix.md#公開後の確認)の項目を確認する。
