<#
.SYNOPSIS
  ランブックを実行する別の作業ツリーを、決まった場所に作る（#587）。メインの作業ツリーから実行する。
.DESCRIPTION
  origin の指定ブランチの先頭を checkout し、場所・ブランチ・コミットを JSON で出す。
  メインの作業ツリーの checkout は変えない。実行後は Remove-RunbookWorktree.ps1 で削除する。
.EXAMPLE
  pwsh -File tests/e2e/agent-runbooks/tools/New-RunbookWorktree.ps1 -Branch release/vX.Y.Z
#>
param(
    [Parameter(Mandatory)][string]$Branch
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')).Path
. (Join-Path $repoRoot 'scripts\RunbookWorktree.ps1')

New-RunbookWorktree -RepositoryRoot $repoRoot -Branch $Branch | ConvertTo-Json
