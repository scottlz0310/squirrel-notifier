<#
.SYNOPSIS
  New-RunbookWorktree.ps1 が作った作業ツリーと、その git の登録を削除する（#587）。メインの作業ツリーから実行する。
.DESCRIPTION
  コミットしていないファイルがある場合は削除せずに失敗する。ビルド出力などの無視されるファイルは一緒に消える。
  コミットはブランチに残る。削除の途中で失敗すると、登録されていないフォルダが残ることがある。
  そのフォルダはこのスクリプトでは削除しないため、内容を確認して手作業で削除する。
.EXAMPLE
  pwsh -File tests/e2e/agent-runbooks/tools/Remove-RunbookWorktree.ps1
#>
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')).Path
. (Join-Path $repoRoot 'scripts\RunbookWorktree.ps1')

Remove-RunbookWorktree -RepositoryRoot $repoRoot
