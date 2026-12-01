# CI 壁時計の計測と時間予算

PR CI の壁時計を継続的に観測し、Windows 統合 E2E（#184 Phase 1）を required check へ
追加できる時間的余地を確保するための記録。Issue #220 に対応する。

## 計測方法

`CI` workflow の `timing-report` job が、run 完了後に job / step の所要時間を job summary へ
markdown 表として出力する。壁時計は run 開始から最後に完了した job までを取り、
`timing-report` 自身は baseline との比較が崩れないよう除外する。

ローカルから過去 run を再集計する場合は同じ script を使う。

```powershell
./scripts/report-ci-timings.ps1 `
  -Repository scottlz0310/squirrel-notifier `
  -RunId <run id> `
  -RunAttempt 1 `
  -SummaryPath ""
```

## Baseline（2026-07-26 / 最適化前）

直近 5 回の成功した `pull_request` の `CI` run。

| Run | 壁時計 |
|---|---:|
| 30198732424 | 560 秒 |
| 30128411814 | 586 秒 |
| 29941015539 | 518 秒 |
| 29961453102 | 514 秒 |
| 30197162596 | 498 秒 |
| **中央値** | **518 秒** |

代表 run（30198732424、壁時計 560 秒）の内訳。

| Job | 所要時間 | 主な step |
|---|---:|---|
| `security-scan` | 9m18s | Setup .NET 1m30s / Install Windows SDK 1m53s / CodeQL init 1m10s / restore 1m00s / build 1m55s / analyze 1m34s |
| `build-and-test` | 7m10s | Setup .NET 56s / Install Windows SDK 1m50s / restore 57s / build 50s / coverage 1m51s / Code Analysis 16s |
| `lint` | 3m09s | Setup .NET 1m02s / dotnet format 1m48s |

critical path は `security-scan` で、`Install Windows SDK` と `Setup .NET` が両 Windows job の
先頭で合計 3〜5 分を占めていた。

## 現行 baseline の再計測（2026-09-14 / #220 継続）

v0.10.0 リリース前後の成功した `pull_request` CI を、同じ job API と
`scripts/report-ci-timings.ps1` の算出方法で再集計した。#307/#222 の headless E2E は既存 job と
並列で追加され、#319 は version bump により NuGet cache key が変わっているため、#226 の
baseline と同条件ではない。したがって、この表は現行の観測値であり、#220 の 30% 短縮達成判定には
使用しない。

| PR | Run | 壁時計 | `security-scan` | `headless-e2e` | 備考 |
|---|---:|---:|---:|---:|---|
| [#314](https://github.com/scottlz0310/squirrel-notifier/actions/runs/34749739624) | 34749739624 | 427 秒 | 426 秒 | — | warm cache |
| [#315](https://github.com/scottlz0310/squirrel-notifier/actions/runs/34754627549) | 34754627549 | 413 秒 | 413 秒 | — | warm cache |
| [#317](https://github.com/scottlz0310/squirrel-notifier/actions/runs/34828979170) | 34828979170 | 400 秒 | 400 秒 | — | warm cache |
| [#318](https://github.com/scottlz0310/squirrel-notifier/actions/runs/34836773718) | 34836773718 | 442 秒 | 442 秒 | 261 秒 | E2E 導入後 |
| [#319](https://github.com/scottlz0310/squirrel-notifier/actions/runs/34841026520) | 34841026520 | 653 秒 | 653 秒 | 237 秒 | release version bump / cache key 変更 |
| **中央値** | | **427 秒** | | | #226 の baseline 518 秒から 17.6% 短縮 |

直近 run では `security-scan` の `Post Setup .NET` が #318 で 62 秒、#319 で 227 秒だった。
`dotnet-setup` は従来 `actions/cache@v6` の post-save を全 Windows job で持っていたため、
同じ NuGet cache の保存処理が job ごとに発生し得る。まず cache の restore を共通化し、保存を
`build-and-test` へ限定して、cold cache と warm cache の双方を再計測する。

#320 の検証では CodeQL advanced setup の `dependency-caching: true` も試したが、C# の
cache key を算出できず `Skipping download of dependency cache for csharp as we cannot calculate
a hash for the cache key.` となった。依存キャッシュを実際には取得できないため、この候補は不採用として
設定を削除した。CodeQL の manual build、全 query、解析結果の品質ゲートは変更していない。

撤回後の #320 の再検証（commit `89eaf916`、run `34847348830`）は次のとおりだった。

| Run | 壁時計 | `security-scan` | `headless-e2e` | 備考 |
|---|---:|---:|---:|---|
| [#320](https://github.com/scottlz0310/squirrel-notifier/actions/runs/34847348830) | 366 秒 | 363 秒 | 206 秒 | NuGet cache exact hit、保存 step は skipped |

`security-scan` は Setup .NET 72 秒、CodeQL init 60 秒、build 125 秒、analysis 85 秒だった。
この 1 run は #226 の baseline 518 秒に対して 29.3% 短いが、#220 の「直近5回」達成判定には
使用せず、引き続き CodeQL toolchain と runner 変動を含む複数 run の観測対象とする。

## 再計測（2026-10-07 / #184）

旧baselineの5件をattempt 1のjob時刻で再取得し、560 / 586 / 518 / 514 / 498秒、
中央値518秒を再確認した。計測方法は上記と同じで、timing-reportを除く。
直近5成功PR runの観測は次のとおり。#479の初回と再レビューを別runとして含むため、
独立した5つのPRによる比較ではない。

| PR | Run | 壁時計 | security-scan | headless-e2e | distribution-e2e |
|---|---:|---:|---:|---:|---:|
| #482 | [37521000288](https://github.com/scottlz0310/squirrel-notifier/actions/runs/37521000288) | 406秒 | 403秒 | 226秒 | 246秒 |
| #481 | [37459988408](https://github.com/scottlz0310/squirrel-notifier/actions/runs/37459988408) | 387秒 | 385秒 | 214秒 | 259秒 |
| #480 | [37456344151](https://github.com/scottlz0310/squirrel-notifier/actions/runs/37456344151) | 375秒 | 373秒 | 247秒 | 318秒 |
| #479再レビュー | [37452453499](https://github.com/scottlz0310/squirrel-notifier/actions/runs/37452453499) | 376秒 | 373秒 | 307秒 | 361秒 |
| #479初回 | [37450264530](https://github.com/scottlz0310/squirrel-notifier/actions/runs/37450264530) | 401秒 | 398秒 | 255秒 | 250秒 |

中央値387秒、旧baselineとの参考差25.29%。30%短縮の目標362.6秒には届かない。
旧代表runのSDK10.0.302 / CodeQL2.26.1と、現行SDK10.0.401 / CodeQL2.27.1は異なる。
runner image revision、製品差分、依存、cache条件もそろっていないため、因果的な同条件の
短縮率とは扱わない。既存3jobの360秒予算は全5件超過、全体420秒は全5件以内、
E2E330秒はdistributionの1件が361秒で超過した。成功と時間予算の達成は区別する。

workflow ID238484315の未フィルタ一覧の直近40件に含まれたPR24件は、すべてattempt 1で
成功している。上表の5件は両E2Ejobの成功も確認した。残り19件のjob予算や全期間の
安定性まで保証するものではない。

最新runのSDKはpreinstalledだが、NuGet cache約2.84GB（圧縮後）を復元するため、
ダウンロード約14秒・展開約56秒を要していた。cacheなしでrestoreする方が速いかは、
[同一ソースの比較実験](nuget-cache-experiment.md)で検証する。通常CIの設定・解析範囲・
時間予算は、結果を確認するまで維持する。

## CodeQL の分離（2026-12-01）

組織で CodeQL の既定セットアップを一括で有効にしたところ、`codeql-action` を含む `ci.yml` が
ファイル単位で無効になり、CI 全体が止まった。有効に戻しても、既定セットアップが有効な間は
`security-scan` の解析結果が拒否された。同じコミットで比べた結果は次のとおり。

| 観点 | 詳細設定（実ビルド） | 既定セットアップ（ビルドなし） |
|---|---|---|
| 解析した `.cs` | 369 / 377（ソリューション外の 8 件が対象外） | 377 / 377 |
| 生成コード | 含む | 含まない |
| 型の解決 | ビルドのとおり | 復元が失敗し、`H.NotifyIcon.Core` の 47 型が未解決 |
| ワークフローの解析 | なし | あり |
| 定期実行 | なし | 週次 |
| C# の job の所要時間 | 334〜440 秒（8 回、Windows） | 133〜166 秒（2 回、Ubuntu） |

解析の完全性を保つため（下の「CodeQL の `build-mode: none`」）、既定セットアップは使わず、
CodeQL を `codeql.yml` に分けた。

- C# は実ビルドのまま、ソリューション外の E2E のプロジェクトもビルドする
- ワークフローの定義（`actions`）の解析と、週次の定期実行を追加する
- `CI` の壁時計は `distribution-e2e` で決まるため、分離では変わらない（短縮は #612）
- `CI` の job から `security-scan` はなくなる。以降の節の `security-scan` は、分離の前の記録である

### 移行後の確認

`main` に以前の構成（`.github/workflows/ci.yml:security-scan`）の解析の記録が残る間、PR の CodeQL の集約チェックは
「構成が見つからない」として `neutral` になり、その PR で増えたアラートを判定できない。

1. 分離をマージした後、`main` に `/language:csharp` と `/language:actions` の新しい解析が登録されたことを確認する
2. 以前の構成の記録を削除する（[古い構成の削除](https://docs.github.com/en/code-security/how-tos/manage-security-alerts/manage-code-scanning-alerts/resolve-alerts#removing-stale-configurations-and-alerts-from-a-branch)。
   記録の削除は取り消せないため、削除の前に開いているアラートがないことを確認する）
3. 次の PR で、警告が消えて差分の判定ができることを確認する
4. C# の解析が全ファイルを対象にしたこと（ログの `CodeQL scanned`）と、週次の定期実行を確認する

## 配布物の E2E の短縮（2026-12-02 / #612）

### 変更前の測定

2026-12-01 の成功した `CI` の 12 run（`46649351899`〜`46675821582`、`pull_request` と `main` への push）。
区間の時間は `distribution-e2e` のログの時刻から求めた。壁時計は run の開始から、`timing-report` を除く
最後の job の完了までである。

| 区間 | 最小 | 中央値 | 最大 |
|---|---:|---:|---:|
| 壁時計 | 414 | **518** | 610 |
| `distribution-e2e` の job | 412 | **515** | 608 |
| 　.NET の準備 | 51 | 61 | 76 |
| 　restore と publish | 51 | 69 | 96 |
| 　MSI のビルド | 41 | 54 | 66 |
| 　MajorUpgrade の定義の検証と版の読み取り | 3 | 3 | 4 |
| 　隔離した MSI の更新の検証 | 175 | **226** | 278 |
| 　MSI の導入と削除 | 7 | 9 | 13 |
| 　MSIX の署名、導入、起動、削除 | 61 | 71 | 82 |

「隔離した MSI の更新の検証」の内訳（`msi-upgrade.log`）は次のとおり。全ファイルを入れた MSI を
3 本ビルドする時間が、区間の半分を超えていた。

| 内訳 | 最小 | 中央値 | 最大 |
|---|---:|---:|---:|
| 全ファイルを入れた MSI 3 本のビルド（1 本あたり） | 32 | 44〜45 | 58 |
| ビルド 7 回の合計 | 102 | 139 | 176 |
| msiexec 17 回の合計 | 46 | 59 | 76 |
| 更新後のファイルの照合と起動の確認 6 回 | 22 | 25 | 34 |

MSI の圧縮の影響は、開発用の PC でビルドだけを 2 回ずつ測った（payload 544 ファイル、247.4 MB）。

| `DefaultCompressionLevel` | ビルド | MSI の大きさ |
|---|---:|---:|
| 指定なし | 34.3〜37.2 秒 | 80.2 MB |
| `mszip` | 22.4〜22.6 秒 | 94.3 MB |
| `low` | 27.9〜28.1 秒 | 85.2 MB |
| `none` | 6.5〜6.6 秒 | 247.0 MB |

### 対策

1. 更新の検証に使う隔離した MSI は圧縮しない（`DefaultCompressionLevel=none`）。確認するのはファイルの
   配置と更新の規則、設定とタスクの保持、起動である。公開する MSI のビルドは変えていない
2. MSIX の検証を `msix-e2e` に分けて並列に実行する。MSI を削除した環境へ MSIX を導入する確認を残すため、
   この job でも publish と MSI のビルド、導入、削除を行う。手元の実行は、`-DistributionTarget` の既定の
   `All` で、分割の前と同じ範囲を 1 つの環境で検証する

圧縮した MSI で確認するのは、`distribution-e2e` と `msix-e2e` の導入と削除になる。更新の経路は、
圧縮した MSI では確認しない。

### 変更後の測定

作業ブランチの `5f0eb94` を `workflow_dispatch` で 3 回続けて実行した
（run `46691193415`、`46692628037`、`46693976848`。すべて成功）。

| 区間 | 各回 | 中央値 | 変更前の中央値 |
|---|---|---:|---:|
| 壁時計 | 367 / 363 / 444 | **367** | 518 |
| `distribution-e2e` の job | 363 / 358 / 440 | **363** | 515 |
| 　隔離した MSI の更新の検証 | 128 / 134 / 150 | 134 | 226 |
| `msix-e2e` の job | 246 / 306 / 230 | 246 | — |
| `build-and-test` の job | 286 / 278 / 335 | 286 | 290 |

- 壁時計の中央値は 151 秒（約 29%）短くなった。予算の 420 秒は 3 回中 2 回で満たした。超えた 1 回は、
  `distribution-e2e` の .NET の準備が 100 秒（ほかの回は 53〜58 秒）だった
- 検証用の MSI 3 本のビルドは 1 本 7〜10 秒になった。msiexec 17 回の合計は 65〜76 秒（中央値 70 秒）で、
  MSI が大きくなった分、変更前の中央値より約 11 秒長い
- 配布物の 2 つの job の合計は、中央値の和で 609 秒。分割の前の 515 秒より約 94 秒多い
- `msi-upgrade.json` の観測 16 件と `msix.json` の観測 6 件は、項目が分割の前と一致し、すべて成功した
- 変更後は 3 回だけで、変更前とはイベントの種類もそろえていない。ばらつきの幅は、以後の run で確認する
- 律速は引き続き `distribution-e2e` である

## 実施した削減

| 施策 | 対象 | 根拠 |
|---|---|---|
| Chocolatey の Windows SDK install を削除 | `build-and-test` / `security-scan` | `choco install windows-sdk-10.1` は TFM が `net10.0-windows10.0.22621.0` だった時期に windows-2025 runner 対応として入れたもの。同じ PR（#47 / commit `6de81be`）内で TFM が `10.0.26100.0` へ移行した時点で役目を終えている。`windows-sdk-10.1` は 26100 を提供せず、`WindowsSdkPackageVersion` は NuGet の参照アセンブリで解決されるため、installed SDK に依存しない |
| `8.0.x` の導入を削除 | 全 Windows job | solution は `net10.0-windows10.0.26100.0` のみを対象とする。wixproj をビルドする `release.yml` は `10.0.x` だけで動作しており、ローカル開発環境も .NET 10 SDK のみで全ビルド・全テストが通る |
| NuGet global packages folder をキャッシュ | 全 Windows job | 中央パッケージ管理で全バージョンが固定されているため、`global.json` / `nuget.config` / `Directory.Packages.props` / 各 project file の hash をキーにできる |
| coverage の test 実行を 3 回 → 1 回 | `build-and-test` | coverlet の `ThresholdType` は `line,branch,method` を同時指定できる（カンマは MSBuild のプロパティ区切りと衝突するため `%2c` でエスケープする）。閾値 80% は 3 種別とも維持し、未達時にどの種別が落ちたかもエラーへ出る |
| `Code Analysis` の再ビルドを `Build solution` へ統合 | `build-and-test` | analyzer 設定（`EnableNETAnalyzers` / `AnalysisMode=All` / `EnforceCodeStyleInBuild`）は csproj 側にあり、両 step の差分は `TreatWarningsAsErrors` / `RunCodeAnalysis` の指定だけだった。両方を 1 回目のビルドへ渡して同じ検出範囲を保つ |
| `dotnet-format` グローバルツールの導入を削除 | `lint` | `dotnet-format` は .NET 5 時代の非推奨パッケージで、導入すると SDK 組み込みの `dotnet format` を隠す。lefthook の pre-commit は既に SDK 組み込み版を使っており、CI をそちらへ揃える |
| superseded run の自動 cancel | workflow | `pull_request` の後続 push で先行 run を打ち切る。`main` / `develop` への push は各コミットの検証記録を残すため打ち切らない |

## 維持した品質ゲート

高速化のために次を弱めていない。

- `global.json` の .NET SDK、`Directory.Packages.props` の依存、runner image を下げていない
- `dotnet format --verify-no-changes`、solution build、unit test、coverage 閾値（line / branch / method 各 80%）、
  Roslyn analyzer、StyleCop、Roslynator、SecurityCodeScan、CodeQL、MSI MajorUpgrade 検証をすべて実行している
- retry や `continue-on-error` を追加していない

## 変更後の実測（2026-07-26）

HEAD `43195c32` に対する `pull_request` run `30199924023` の 5 attempt。

| Attempt | 壁時計 | 備考 |
|---|---:|---|
| 1 | 392 秒 | cold cache（当該キーの初回 run） |
| 2 | 342 秒 | warm cache |
| 3 | 378 秒 | warm cache |
| 4 | 368 秒 | warm cache |
| 5 | 341 秒 | warm cache |
| **中央値** | **368 秒** | baseline 518 秒に対し **29.0% 短縮** |

warm cache のみ 4 回の中央値は 355 秒（31.5% 短縮）。cache キーは `global.json` /
`nuget.config` / `Directory.Packages.props` / project file の hash で決まるため、
cold cache になるのは依存更新 PR と version bump に限られる。

critical path は `security-scan`（warm 331〜372 秒）で、その内訳は Setup .NET 64〜77 秒、
CodeQL init 62〜78 秒、CodeQL build 96〜109 秒、CodeQL analyze 75〜97 秒。CodeQL 関連が
約 250 秒を占め、ランナー変動が ±20% あるため、#220 の目標である 30% 短縮
（363 秒以下）には届いていない。**残り約 1% の短縮は #220 で継続する。**

主要 step の変化（cold → warm）。

| Step | 変更前 | cold | warm |
|---|---:|---:|---:|
| `Install Windows SDK` | 110 秒 | 削除 | 削除 |
| `Restore for CodeQL` | 60 秒 | 71 秒 | 4〜8 秒 |
| `Install dependencies` | 57 秒 | 58 秒 | 4〜13 秒 |
| `Run dotnet format` | 108 秒 | 103 秒 | 39〜46 秒 |
| `Run tests with coverage` | 111 秒 | 41 秒 | 37 秒 |

## 検討したが採用しなかった施策

### CodeQL の `build-mode: none`

`Restore for CodeQL` / `Build for CodeQL` / WinRT generator 回避ステップを不要にし、
overlay database も有効化できるため候補に挙げたが、**不採用**とした。

同一ソースに対する manual build-mode との実測比較は次のとおり。

| 区分 | manual | none |
|---|---:|---:|
| リポジトリ内の手書き C# ソース | 144 files / 21,687 LOC | 144 files / 21,687 LOC |
| ビルド生成コード（XAML codegen、source generator 出力） | 31 files / 8,204 LOC | 0 |
| 依存パッケージ / SDK 由来 | 3 files / 77 LOC | 0 |
| CodeQL `rules_count` | 52 | 52 |
| CodeQL `results_count` | 0 | 0 |
| extractor 診断 | 0 件 | 0 件 |
| `security-scan` 壁時計 | 331〜372 秒 | 325 秒 |

不採用の理由。

1. XAML codegen と source generator が生成する 8,204 LOC、および依存パッケージ由来の
   ソースが解析対象から確実に欠落し、CodeQL の解析完全性が下がる。
2. 手書きソースの抽出範囲と LOC は完全に一致したが、dataflow の同等性は実証できない。
   両モードとも検出 0 件のため差が現れず、canary で単一 rule の発火を確認しても、
   生成コード境界を含む実コードの dataflow 同等性の証明にはならない。
3. CodeQL bundle 同梱のオプション説明自体が buildless 抽出について
   "will generally yield less accurate analysis results, and should only be used in cases
   where it is not possible to build the code" と明記している。
4. 削減幅は想定より小さい。`Build for CodeQL`（約 107 秒）が消える一方で
   `Perform CodeQL Analysis` が 75〜97 秒から 145 秒へ増え、正味の短縮は約 40〜50 秒に留まる。

品質ゲートの完全性を優先し、`build-mode` は manual のまま維持する。

#### 再測定（2026-09-23 / CodeQL 2.27.0）

`security-scan` が 392〜452 秒で CI の律速になっていたため、CodeQL 2.27.0 で取り直した
（計測用の一時 workflow、PR #413 / run `35834677195`。解析結果は code scanning へ上げていない）。
抽出範囲は CodeQL データベースの `src.zip` に入った `.cs` の**物理行数**（空行・コメントを含み、
テストプロジェクトも含む）で数えたため、上の表の LOC とは直接比べられない。

| 区分 | manual（Windows） | none（Windows） | none（ubuntu） |
|---|---:|---:|---:|
| job 全体 | 418 秒 | 298 秒 | 162 秒 |
| 内訳 | Setup .NET 98 / init 70 / build 143 / analyze 76 | init 138 / analyze 146 | init 15 / analyze 133 |
| `winui3/` 配下の手書きソース | 260 files / 40,647 行 | 260 files / 40,647 行 | 260 files / 40,647 行 |
| ビルド生成コード（`obj/` 配下） | 32 files / 8,993 行 | 0 | 0 |
| extractor の error 通知 | 0 件 | 15 件 | 19 件 |
| `rules` / `results` | 55 / 0 | 55 / 0 | 55 / 0 |

ubuntu の none は job を約 61% 短くするが、**引き続き不採用**とした。

1. 生成コード（約 9,000 行）の欠落は前回と同じ。
2. 前回は 0 件だった extractor の error 通知が 15〜19 件あり、いずれも型を解決できない
   `Compiler error` だった。`McpSubscriptionService.cs`、`MainWindow.xaml.cs`、
   `AgentExecutionSession.cs`、`App.xaml.cs` などアプリ本体の主要ファイルが含まれ、
   それらのファイルでは呼び出しとデータフローの追跡が不完全になる。
3. 両モードとも検出 0 件のため、この欠落は結果の差として現れず、見逃しに気付けない。
   #220 の受け入れ条件「CodeQL が従来どおり失敗を検出する」を満たすと言えない。

### CodeQL の `tools: toolcache`

`Initialize CodeQL`（63〜91 秒）を縮める候補として、runner の toolcache にある CodeQL を
使う指定を試したが（2026-09-23、同じ run）、**短縮の見込みが無いため不採用**とした。
判断の根拠は次の 1 点目（構成上の理由）で、実測は補助にとどまる。

- runner の toolcache の CodeQL は、CodeQL action の既定と同じ 2.27.0 だった。action は
  版が一致すれば元から toolcache を使うため、指定しても処理は変わらない
- 実測は 1 組だけ（init 79 秒、既定は 70 秒。再実行はしていない）で、この 1 組では短縮を
  確認できなかった。ばらつきの幅は測っていない。runner の toolcache の版が action の既定と
  ずれた場合は、前提が変わるので測り直す

### PR CI から CodeQL を外す

`push` / schedule のみで実行すれば critical path から約 250 秒を除去できるが、
#220 の制約「CodeQL を省略しない」に反するため検討対象外とした。

2026-09-23 には、C# に関わるファイル（`winui3/**`、`*.props`、`global.json`、`nuget.config` など）が
変わらない PR だけ省略し、main への push と週次の定期実行では常に実行する案も検討した。
C# が変わらなければ解析結果も変わらないが、制約の文言に反するため、**制約を維持して見送った**。

### CodeQL のビルド対象をアプリ本体に絞る

テストプロジェクトをビルドと解析の対象から外せば `Build for CodeQL` と解析を短縮できるが
（推定 40〜80 秒）、解析範囲を狭めることになるため、2026-09-23 に**見送った**。

## Phase 1 E2E の時間予算

#184 Phase 1 の headless E2E を required check にする際は、次を超えないこと。

| 項目 | 予算 | 現状 |
|---|---:|---|
| 既存 3 job の critical path | 360 秒 | 368 秒（未達。#220 で継続） |
| Phase 1 E2E job 単体 | 330 秒 | #221/#222/#223 の CI 実測待ち |
| E2E 追加後の PR CI 全体の壁時計 | 420 秒 | #221/#222/#223 の CI 実測待ち |

予算の根拠は baseline 中央値 518 秒の 30% 短縮（#220 の目標）で、E2E job を既存 job と
並列に置いても全体を押し上げないことを条件としている。

運用規約。

- Phase 1 を required check へ昇格させる前に、既存 3 job の critical path が 360 秒以内へ
  収まっていること。本書の作成時点では 368 秒で未達のため、#220 の残作業が先行する。

- E2E job は `needs` で既存 job の後段へ直列化しない。publish payload や MSI が必要な場合は
  E2E job 内で生成するか、artifact 経由で受け取ったうえで全体予算を実測で確認する。
- #221 の `distribution-e2e` は publish payload、MSI、setup ZIP を job 内で生成し、既存の
  headless E2E と並列に実行する。実測が完了するまで required check へ昇格させない。
- 予算超過が観測された場合、Phase 1 を required check へ昇格させない。先に本書の
  「実施した削減」と同じ手順で計測・削減し、超過要因を記録する。
- 予算を守るために target SDK / runtime / toolchain を下げたり、既存の品質ゲートを
  省略したりしない。予算側を見直すか、E2E の対象を分割する。

## 関連

- Epic: #184
- CI 壁時計最適化: #220
- 統合 E2E 設計: [`docs/windows-integration-e2e.md`](windows-integration-e2e.md)
