<#
.SYNOPSIS
    実デスクトップ E2E ランブックで使う、メインとは別の git の作業ツリーを扱います。
.DESCRIPTION
    ランブックは利用者の作業中のチェックアウトを切り替えないために、別の作業ツリーを使えます。
    作り残すと、リポジトリの一括更新が別のリポジトリとして扱い、容量も残るため、場所を 1 つに決めて、
    作成と削除をこのスクリプトの関数で行います（#587）。規則は tests/e2e/agent-runbooks/README.md です。
#>

# ビルド出力の相対パスが長いため、一時フォルダの直下の短い名前にする
function Get-RunbookWorktreePath {
    Join-Path ([IO.Path]::GetTempPath()) 'snrb-worktree'
}

function Invoke-RunbookGit {
    param(
        [Parameter(Mandatory)][string]$Directory,
        [Parameter(Mandatory)][string[]]$Arguments
    )

    $output = & git -C $Directory @Arguments 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw "git $($Arguments -join ' ') に失敗しました（exit $LASTEXITCODE）:`n$($output -join "`n")"
    }
    $output | Where-Object { $_ -is [string] }
}

# 戻り値は、その作業ツリーの git ディレクトリと、リポジトリで共有する git ディレクトリ
function Get-RunbookGitDirectory {
    param([Parameter(Mandatory)][string]$Directory)

    Invoke-RunbookGit $Directory @('rev-parse', '--path-format=absolute', '--git-dir', '--git-common-dir')
}

function Assert-RunbookWorktreeLocation {
    param(
        [Parameter(Mandatory)][string]$RepositoryRoot,
        [string]$WorktreePath = (Get-RunbookWorktreePath)
    )

    $gitDirectory, $commonDirectory = Get-RunbookGitDirectory $RepositoryRoot
    if ($gitDirectory -eq $commonDirectory) { return }
    if ((Test-Path -LiteralPath $WorktreePath) -and
        @(Get-RunbookGitDirectory $WorktreePath)[0] -eq $gitDirectory) {
        return
    }
    throw "この作業ツリーではランブックを実行できません: $RepositoryRoot`n" +
    "メインの作業ツリーか、New-RunbookWorktree.ps1 が作る $WorktreePath で実行してください。"
}

function New-RunbookWorktree {
    param(
        [Parameter(Mandatory)][string]$RepositoryRoot,
        [Parameter(Mandatory)][string]$Branch,
        [string]$Path = (Get-RunbookWorktreePath)
    )

    if (Test-Path -LiteralPath $Path) {
        throw "$Path が残っています。前回の実行の後始末（Remove-RunbookWorktree.ps1）を先に実行してください。"
    }
    $commonDirectory = @(Get-RunbookGitDirectory $RepositoryRoot)[1]
    Invoke-RunbookGit $RepositoryRoot @('fetch', '--quiet', 'origin', $Branch) | Out-Null

    # 結果のコミットが作業ツリーの削除で失われないよう、detached HEAD ではなくブランチを checkout する
    & git -C $RepositoryRoot show-ref --verify --quiet "refs/heads/$Branch"
    if ($LASTEXITCODE -ne 0) {
        Invoke-RunbookGit $RepositoryRoot @('worktree', 'add', '--quiet', '--track', '-b', $Branch, $Path, "origin/$Branch") |
            Out-Null
    }
    else {
        $ahead = Invoke-RunbookGit $RepositoryRoot @('rev-list', '--count', "origin/$Branch..refs/heads/$Branch")
        if ($ahead -ne '0') {
            throw "ローカルの $Branch に origin に無いコミットがあります（$ahead 件）。テスト対象が PR の先頭と食い違うため、扱いを利用者に確認してください。"
        }
        Invoke-RunbookGit $RepositoryRoot @('worktree', 'add', '--quiet', $Path, $Branch) | Out-Null
    }
    # 削除に失敗して実体だけが残ったときに、このスクリプトが作ったものと判断するための記録
    Set-Content -LiteralPath "$Path.owner" -Value $commonDirectory
    # ローカルブランチが古い場合に、origin の先頭まで進める
    Invoke-RunbookGit $Path @('merge', '--quiet', '--ff-only', "origin/$Branch") | Out-Null

    [pscustomobject]@{
        path   = $Path
        branch = $Branch
        commit = Invoke-RunbookGit $Path @('rev-parse', 'HEAD')
    }
}

# .git の指す先が実在すれば、何らかのリポジトリに登録された作業ツリー（または通常のリポジトリ）
function Test-RunbookWorktreeLinked {
    param([Parameter(Mandatory)][string]$Path)

    $link = Join-Path $Path '.git'
    if (Test-Path -LiteralPath $link -PathType Container) { return $true }
    if (-not (Test-Path -LiteralPath $link -PathType Leaf)) { return $false }
    $target = ((Get-Content -LiteralPath $link -Raw) -replace '^gitdir:\s*').Trim()
    Test-Path -LiteralPath ([IO.Path]::GetFullPath($target, $Path))
}

function Remove-RunbookWorktree {
    param(
        [Parameter(Mandatory)][string]$RepositoryRoot,
        [string]$Path = (Get-RunbookWorktreePath)
    )

    $commonDirectory = @(Get-RunbookGitDirectory $RepositoryRoot)[1]
    $marker = "$Path.owner"
    if (Test-Path -LiteralPath $Path) {
        if (Test-RunbookWorktreeLinked $Path) {
            # コミットしていないファイルがあれば git が拒否する
            Invoke-RunbookGit $RepositoryRoot @('worktree', 'remove', $Path) | Out-Null
        }
        else {
            # git は削除の途中で失敗すると、登録だけを消して実体を残す
            if (-not (Test-Path -LiteralPath $marker) -or
                (Get-Content -LiteralPath $marker -Raw).Trim() -ne $commonDirectory) {
                throw "$Path は作業ツリーとして登録されておらず、このリポジトリで作成した記録がありません。内容を確認してから扱ってください。"
            }
            Remove-Item -LiteralPath $Path -Recurse -Force
        }
    }
    # 実体が先に消されると登録だけが残る。ほかの登録に触れないよう、prune は使わない
    $leaf = Split-Path $Path -Leaf
    $registered = Invoke-RunbookGit $RepositoryRoot @('worktree', 'list', '--porcelain') |
        Where-Object { $_ -like 'worktree *' -and (Split-Path $_.Substring('worktree '.Length) -Leaf) -eq $leaf }
    if ($registered) {
        Invoke-RunbookGit $RepositoryRoot @('worktree', 'remove', $Path) | Out-Null
    }
    if (Test-Path -LiteralPath $marker) {
        Remove-Item -LiteralPath $marker
    }
}
