BeforeAll {
    $script:ScriptPath = Join-Path $PSScriptRoot 'Manage-DraftReleaseAssets.ps1'
    . (Join-Path $PSScriptRoot 'Get-MsiPayloadProductVersion.ps1')
    . (Join-Path $PSScriptRoot 'Assert-ReleaseMsix.ps1')
    function pwsh { param([Parameter(ValueFromRemainingArguments)][string[]]$Arguments) }
    function gh { param([Parameter(ValueFromRemainingArguments)][string[]]$Arguments) }
    function Invoke-Assets([string]$Action = 'Attach') {
        & $script:ScriptPath -Action $Action -Repository 'owner/repo' -Version '1.2.3' -TargetSha ('a' * 40) -Directory $script:Directory -NotesPath $script:NotesPath
    }
}
AfterAll {
    Remove-Variable -Scope Global -Name DraftAssetsTestRelease, DraftAssetsTestFailure, DraftAssetsTestMsiExit, DraftAssetsTestMsiVersion -ErrorAction SilentlyContinue
}
Describe 'draft の添付と再取得' {
    BeforeEach {
        $script:Directory = Join-Path $TestDrive ('assets ' + [guid]::NewGuid())
        $script:NotesPath = Join-Path $TestDrive 'notes.md'
        Set-Content $script:NotesPath '日本語ノート'
        $global:DraftAssetsTestRelease = @{ isDraft = $true; tagName = 'v1.2.3'; targetCommitish = 'a' * 40; body = '日本語ノート' }
        $global:DraftAssetsTestFailure = ''
        Mock gh {
            $global:LASTEXITCODE = if ($Arguments[1] -eq $global:DraftAssetsTestFailure) { 1 } else { 0 }
            if ($Arguments[1] -eq 'view') { $global:DraftAssetsTestRelease | ConvertTo-Json }
        }
        New-Item -ItemType Directory -Path $script:Directory | Out-Null
        $lines = foreach ($name in @('SquirrelNotifier-Setup-1.2.3-x64.msi', 'SquirrelNotifier-1.2.3-x64.msix', 'SquirrelNotifier.appinstaller', 'SquirrelNotifier-signing.cer', 'install.ps1', 'uninstall.ps1')) {
            Set-Content (Join-Path $script:Directory $name) "$name fixture"
            "$((Get-FileHash -LiteralPath (Join-Path $script:Directory $name)).Hash)  $name"
        }
        $lines | Set-Content (Join-Path $script:Directory 'checksums-x64.txt')
        Mock Assert-ReleaseMsix { }
    }
    It '公開済みと異なるタグと異なる SHA は更新しない: <Field>' -ForEach @(
        @{ Field = 'isDraft'; Value = $false }
        @{ Field = 'tagName'; Value = 'v1.2.4' }
        @{ Field = 'targetCommitish'; Value = 'b' * 40 }
    ) {
        $global:DraftAssetsTestRelease[$Field] = $Value
        { Invoke-Assets } | Should -Throw '*固定 SHA の draft*'
        Should -Invoke gh -Times 1 -Exactly
    }
    It 'draft 取得の失敗を伝える' {
        $global:DraftAssetsTestFailure = 'view'
        { Invoke-Assets } | Should -Throw '*取得できません*'
    }
    It 'ノートが合成原稿と異なればダウンロードしない' {
        $global:DraftAssetsTestRelease.body = '異なるノート'
        { Invoke-Assets Verify } | Should -Throw '*合成結果と一致しません*'
        Should -Invoke gh -Times 1 -Exactly
    }
    It 'ダウンロードの失敗を伝える' {
        $global:DraftAssetsTestFailure = 'download'
        { Invoke-Assets Verify } | Should -Throw '*成果物を取得できません*'
        Should -Invoke gh -Times 2 -Exactly
    }
    It '再取得した MSI の中の版が対象 SHA と一致すれば成功する' {
        Mock pwsh { $global:LASTEXITCODE = 0 }
        Mock Get-MsiPayloadProductVersion { '1.2.3+' + ('a' * 40) }
        { Invoke-Assets Verify } | Should -Not -Throw
        # 表示 1 回と、添付ファイルごとの取得
        Should -Invoke gh -Times (1 + @((Get-ReleaseAssetNames -Version '1.2.3').Values).Count) -Exactly
        Should -Invoke Assert-ReleaseMsix -Times 1 -Exactly -ParameterFilter {
            $ProductVersion -ceq ('1.2.3+' + ('a' * 40)) -and $ReleaseBaseUri -ceq 'https://github.com/owner/repo/releases'
        }
        Should -Invoke Get-MsiPayloadProductVersion -Times 1 -Exactly -ParameterFilter { $MsiPath -like '*SquirrelNotifier-Setup-1.2.3-x64.msi' }
    }
    It '再取得した MSI の検証の失敗を伝える: <Case>' -ForEach @(
        @{ Case = 'upgrade'; ExitCode = 1; Version = '1.2.3+' + ('a' * 40); Message = '*draft の MSI 検証に失敗*' }
        @{ Case = 'other-sha'; ExitCode = 0; Version = '1.2.3+' + ('b' * 40); Message = '*対象 SHA と一致しません*' }
        @{ Case = 'no-sha'; ExitCode = 0; Version = '1.2.3'; Message = '*対象 SHA と一致しません*' }
    ) {
        $global:DraftAssetsTestMsiExit = $ExitCode
        $global:DraftAssetsTestMsiVersion = $Version
        Mock pwsh { $global:LASTEXITCODE = $global:DraftAssetsTestMsiExit }
        Mock Get-MsiPayloadProductVersion { $global:DraftAssetsTestMsiVersion }
        { Invoke-Assets Verify } | Should -Throw $Message
    }
    It 'MSIX の検証の失敗を伝える' {
        Mock pwsh { $global:LASTEXITCODE = 0 }
        Mock Get-MsiPayloadProductVersion { '1.2.3+' + ('a' * 40) }
        Mock Assert-ReleaseMsix { throw 'MSIX の署名者が公開証明書と一致しません' }
        { Invoke-Assets Verify } | Should -Throw '*署名者が公開証明書と一致しません*'
    }
    It '成果物が無ければアップロードしない' {
        $script:Directory = Join-Path $TestDrive 'missing-assets'
        { Invoke-Assets } | Should -Throw
        Should -Invoke gh -Times 1 -Exactly
    }
    It '固定 SHA の draft に成果物と日本語ノートを添付する' {
        { Invoke-Assets } | Should -Not -Throw
        Should -Invoke gh -Times 1 -Exactly -ParameterFilter { $Arguments[1] -eq 'upload' -and $Arguments -contains '--clobber' }
        Should -Invoke gh -Times 1 -Exactly -ParameterFilter { $Arguments[1] -eq 'edit' -and $Arguments -contains '--notes-file' }
    }
    It '添付とノート更新の CLI 失敗を伝える: <Operation>' -ForEach @(
        @{ Operation = 'upload'; Error = '*成果物添付に失敗*'; Calls = 2 }
        @{ Operation = 'edit'; Error = '*日本語ノート更新に失敗*'; Calls = 3 }
    ) {
        $global:DraftAssetsTestFailure = $Operation
        { Invoke-Assets } | Should -Throw $Error
        Should -Invoke gh -Times $Calls -Exactly
    }
}
