# Pester v5 tests for RunbookWorktree.ps1
# ランブック用の作業ツリーが、決まった場所に作られ、残さず削除でき、削除で作業を失わないことを固定する（#587）。

BeforeAll {
    . (Join-Path $PSScriptRoot 'RunbookWorktree.ps1')

    function Invoke-TestGit([string]$Directory) {
        $output = & git -C $Directory -c user.name=test -c user.email=test@example.invalid @args 2>&1
        if ($LASTEXITCODE -ne 0) { throw "git $($args -join ' '): $($output -join "`n")" }
        $output | Where-Object { $_ -is [string] }
    }

    function Add-TestCommit([string]$Directory, [string]$File) {
        Set-Content -LiteralPath (Join-Path $Directory $File) -Value $File
        Invoke-TestGit $Directory add $File | Out-Null
        Invoke-TestGit $Directory commit -qm $File | Out-Null
        Invoke-TestGit $Directory rev-parse HEAD
    }

    function Get-Registration([string]$Directory) {
        @(Invoke-TestGit $Directory worktree list --porcelain | Where-Object { $_ -like 'worktree *' })
    }
}

Describe RunbookWorktree {
    BeforeEach {
        $root = Join-Path $TestDrive ([guid]::NewGuid().ToString('N').Substring(0, 8))
        $script:Origin = Join-Path $root 'origin'
        $script:Repo = Join-Path $root 'repo'
        $script:Tree = Join-Path $root 'snrb-worktree'
        New-Item -ItemType Directory -Path $script:Origin | Out-Null
        Invoke-TestGit $script:Origin init -q -b main | Out-Null
        Set-Content -LiteralPath (Join-Path $script:Origin '.gitignore') -Value 'bin/'
        Invoke-TestGit $script:Origin add .gitignore | Out-Null
        Add-TestCommit $script:Origin 'base.txt' | Out-Null
        git clone -q $script:Origin $script:Repo
        Invoke-TestGit $script:Origin switch -q -c release/v9.9.9 | Out-Null
        $script:ReleaseHead = Add-TestCommit $script:Origin 'release.txt'
    }

    Context 'New-RunbookWorktree' {
        It 'origin のブランチの先頭を指定の場所に展開し、メインの作業ツリーは変えない' {
            $before = Invoke-TestGit $script:Repo rev-parse --abbrev-ref HEAD

            $result = New-RunbookWorktree -RepositoryRoot $script:Repo -Branch release/v9.9.9 -Path $script:Tree

            $result.commit | Should -Be $script:ReleaseHead
            $result.path | Should -Be $script:Tree
            Invoke-TestGit $script:Tree rev-parse --abbrev-ref HEAD | Should -Be 'release/v9.9.9'
            Invoke-TestGit $script:Repo rev-parse --abbrev-ref HEAD | Should -Be $before
        }

        It '古いローカルブランチは、origin の先頭まで進める' {
            Invoke-TestGit $script:Repo fetch -q origin | Out-Null
            Invoke-TestGit $script:Repo branch release/v9.9.9 origin/release/v9.9.9 | Out-Null
            $newHead = Add-TestCommit $script:Origin 'more.txt'

            (New-RunbookWorktree -RepositoryRoot $script:Repo -Branch release/v9.9.9 -Path $script:Tree).commit |
                Should -Be $newHead
        }

        It 'ローカルブランチに origin に無いコミットがある場合は、作らずに失敗する' {
            New-RunbookWorktree -RepositoryRoot $script:Repo -Branch release/v9.9.9 -Path $script:Tree | Out-Null
            Add-TestCommit $script:Tree 'local.txt' | Out-Null
            Remove-RunbookWorktree -RepositoryRoot $script:Repo -Path $script:Tree

            { New-RunbookWorktree -RepositoryRoot $script:Repo -Branch release/v9.9.9 -Path $script:Tree } |
                Should -Throw '*origin に無いコミット*'
            Test-Path -LiteralPath $script:Tree | Should -BeFalse
        }

        It '前回の作業ツリーが残っている場合は、後始末を案内して失敗する' {
            New-RunbookWorktree -RepositoryRoot $script:Repo -Branch release/v9.9.9 -Path $script:Tree | Out-Null

            { New-RunbookWorktree -RepositoryRoot $script:Repo -Branch release/v9.9.9 -Path $script:Tree } |
                Should -Throw '*Remove-RunbookWorktree.ps1*'
        }

        It 'origin に無いブランチは失敗する' {
            { New-RunbookWorktree -RepositoryRoot $script:Repo -Branch release/v0.0.0 -Path $script:Tree } |
                Should -Throw '*git fetch*'
            Test-Path -LiteralPath $script:Tree | Should -BeFalse
        }
    }

    Context 'Remove-RunbookWorktree' {
        BeforeEach {
            New-RunbookWorktree -RepositoryRoot $script:Repo -Branch release/v9.9.9 -Path $script:Tree | Out-Null
        }

        It '実体、登録、作成の記録を残さず、コミットはブランチに残す' {
            $committed = Add-TestCommit $script:Tree 'result.json'
            New-Item -ItemType Directory -Path (Join-Path $script:Tree 'bin') | Out-Null
            Set-Content -LiteralPath (Join-Path $script:Tree 'bin' 'app.dll') -Value 'build output'

            Remove-RunbookWorktree -RepositoryRoot $script:Repo -Path $script:Tree

            Test-Path -LiteralPath $script:Tree | Should -BeFalse
            Test-Path -LiteralPath "$script:Tree.owner" | Should -BeFalse
            Get-Registration $script:Repo | Should -HaveCount 1
            Invoke-TestGit $script:Repo rev-parse release/v9.9.9 | Should -Be $committed
        }

        It 'コミットしていないファイルがある場合は削除しない: <Case>' -ForEach @(
            @{ Case = '追跡していないファイル'; File = 'result.json' }
            @{ Case = '追跡しているファイルの変更'; File = 'release.txt' }
        ) {
            Set-Content -LiteralPath (Join-Path $script:Tree $File) -Value 'not committed'

            { Remove-RunbookWorktree -RepositoryRoot $script:Repo -Path $script:Tree } |
                Should -Throw '*git worktree remove*'

            Get-Content -LiteralPath (Join-Path $script:Tree $File) | Should -Be 'not committed'
            Get-Registration $script:Repo | Should -HaveCount 2
        }

        It '削除の途中で失敗して実体だけが残った場合は、再実行で削除する' {
            # git は削除に失敗しても登録を消すため、その状態を作る
            Remove-Item -LiteralPath (Join-Path $script:Repo '.git' 'worktrees' 'snrb-worktree') -Recurse -Force

            Remove-RunbookWorktree -RepositoryRoot $script:Repo -Path $script:Tree

            Test-Path -LiteralPath $script:Tree | Should -BeFalse
            Test-Path -LiteralPath "$script:Tree.owner" | Should -BeFalse
        }

        It '作成の記録が無い、登録されていないフォルダは削除しない: <Case>' -ForEach @(
            @{ Case = '記録が無い'; Owner = $null }
            @{ Case = '別のリポジトリの記録'; Owner = 'C:/other/.git' }
        ) {
            Remove-Item -LiteralPath (Join-Path $script:Repo '.git' 'worktrees' 'snrb-worktree') -Recurse -Force
            if ($Owner) { Set-Content -LiteralPath "$script:Tree.owner" -Value $Owner }
            else { Remove-Item -LiteralPath "$script:Tree.owner" }

            { Remove-RunbookWorktree -RepositoryRoot $script:Repo -Path $script:Tree } |
                Should -Throw '*作成した記録がありません*'

            Test-Path -LiteralPath (Join-Path $script:Tree 'release.txt') | Should -BeTrue
        }

        It '実体が先に消された場合は、登録を削除し、ほかの登録は残す' {
            $other = "$script:Tree-other"
            Invoke-TestGit $script:Repo worktree add -q --detach $other | Out-Null
            Remove-Item -LiteralPath $other -Recurse -Force
            Remove-Item -LiteralPath $script:Tree -Recurse -Force

            Remove-RunbookWorktree -RepositoryRoot $script:Repo -Path $script:Tree

            # prune と違い、ほかの実体の無い登録は消さない
            Get-Registration $script:Repo | Should -HaveCount 2
        }

        It '削除するものが無い場合は何もしない' {
            Remove-RunbookWorktree -RepositoryRoot $script:Repo -Path $script:Tree

            { Remove-RunbookWorktree -RepositoryRoot $script:Repo -Path $script:Tree } | Should -Not -Throw
        }
    }

    Context 'Assert-RunbookWorktreeLocation' {
        It 'メインの作業ツリーは認める' {
            { Assert-RunbookWorktreeLocation -RepositoryRoot $script:Repo -WorktreePath $script:Tree } | Should -Not -Throw
        }

        It '決まった場所の作業ツリーは認める' {
            New-RunbookWorktree -RepositoryRoot $script:Repo -Branch release/v9.9.9 -Path $script:Tree | Out-Null

            { Assert-RunbookWorktreeLocation -RepositoryRoot $script:Tree -WorktreePath $script:Tree } | Should -Not -Throw
        }

        It 'ほかの場所の作業ツリーは拒否する: <Case>' -ForEach @(
            @{ Case = '決まった場所が無い'; CreateExpected = $false }
            @{ Case = '決まった場所が別にある'; CreateExpected = $true }
        ) {
            if ($CreateExpected) {
                New-RunbookWorktree -RepositoryRoot $script:Repo -Branch release/v9.9.9 -Path $script:Tree | Out-Null
            }
            $other = "$script:Repo-other"
            Invoke-TestGit $script:Repo worktree add -q --detach $other | Out-Null

            { Assert-RunbookWorktreeLocation -RepositoryRoot $other -WorktreePath $script:Tree } |
                Should -Throw '*New-RunbookWorktree.ps1*'
        }
    }

    Context 'ランブックのツール' {
        BeforeAll {
            $script:Tools = Join-Path $PSScriptRoot '..' 'tests' 'e2e' 'agent-runbooks' 'tools'
        }

        It '<Script> は <Function> を呼ぶ' -ForEach @(
            @{ Script = 'Start-RunbookEnvironment.ps1'; Function = 'Assert-RunbookWorktreeLocation' }
            @{ Script = 'New-RunbookWorktree.ps1'; Function = 'New-RunbookWorktree' }
            @{ Script = 'Remove-RunbookWorktree.ps1'; Function = 'Remove-RunbookWorktree' }
        ) {
            Get-Content -LiteralPath (Join-Path $script:Tools $Script) -Raw |
                Should -Match "(?m)^\s*$Function -RepositoryRoot"
        }

        It '決まった場所は一時フォルダの直下にする' {
            Split-Path (Get-RunbookWorktreePath) -Parent |
                Should -Be ([IO.Path]::GetTempPath().TrimEnd([IO.Path]::DirectorySeparatorChar))
        }
    }
}
