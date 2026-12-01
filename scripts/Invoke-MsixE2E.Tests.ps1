BeforeAll {
    # Windows だけにあるコマンドと、管理者の判定は、試験で差し替える。
    function Get-AppxPackage { param($Name) }
    function Add-AppxPackage { param($AppInstallerFile) }
    function Remove-AppxPackage { param($Package) }
    function Test-Administrator { }
    function New-SignedMsixRelease { param($Version, $ProductVersion, $ReleaseBaseUri, $CertificatePath) }
    function Invoke-ReleaseScriptOneLiner { param($Shell, $Uri) }
    function Invoke-ReleaseScriptFile { param($Shell, $Uri, $Path) }
    function Test-CertificateTrusted { param($Thumbprint) }
    function Get-AppInstallerRequestCount { }
    function Remove-TrustedPeopleCertificate { param($Certificate) }
    function Assert-InstalledPayload { param($PayloadDirectory, $InstallDirectory) }
    function Get-AppInstallerUri { }
    function Start-PackagedApplication { param($AppUserModelId) }
    function Wait-Until { param($Probe, $Seconds, $Failure) }
    . (Join-Path $PSScriptRoot 'MsixTestFixtures.ps1')
    $script:Version = & (Join-Path $PSScriptRoot 'Get-ProjectVersion.ps1') -ProjectPath (Join-Path $PSScriptRoot '..' 'winui3' 'SquirrelNotifier.WinUI3' 'SquirrelNotifier.WinUI3.csproj')
    $script:ScriptPath = Join-Path $PSScriptRoot '..' 'tests' 'e2e' 'scripts' 'Invoke-MsixE2E.ps1'
    $script:SavedLocalAppData = $env:LOCALAPPDATA
}

AfterAll {
    $env:LOCALAPPDATA = $script:SavedLocalAppData
    Remove-Variable -Scope Global -Name MsixE2ETest -ErrorAction SilentlyContinue
}

Describe 'MSIX の E2E の後始末' {
    BeforeEach {
        $root = Join-Path $TestDrive ('msix e2e ' + [guid]::NewGuid())
        $env:LOCALAPPDATA = Join-Path $root 'LocalAppData'
        $script:Data = Join-Path $env:LOCALAPPDATA 'SquirrelNotifier'
        $publish = Join-Path $root 'publish'
        New-Item -ItemType Directory -Path (Join-Path $env:LOCALAPPDATA 'Packages'), $publish | Out-Null
        # 実行ファイルの形式ではないため、MSIX の生成で失敗する（導入より前の失敗）。
        Set-Content -LiteralPath (Join-Path $publish 'SquirrelNotifier.WinUI3.exe') -Value 'not a PE file'
        $msi = Join-Path $root 'installer.msi'
        Set-Content -LiteralPath $msi -Value 'msi'
        $script:Artifacts = Join-Path $root 'artifacts'
        $script:Arguments = @{ PublishDirectory = $publish; MsiPath = $msi; RunRoot = (Join-Path $root 'run'); ArtifactsDirectory = $script:Artifacts }
        $global:MsixE2ETest = @{ Data = $script:Data; OtherInstalled = $false }
        Mock Test-Administrator { $true }
        Mock Get-AppxPackage { if ($global:MsixE2ETest.OtherInstalled) { [pscustomobject]@{ PackageFullName = 'other' } } }
        Mock Add-AppxPackage { }
        Mock Invoke-ReleaseScriptOneLiner { }
        Mock Remove-AppxPackage { }
        Mock Get-Process { }
        Mock Stop-Process { }
    }

    It '開始の確認の後にほかで作られたデータとパッケージを残す' {
        # 開始の確認と生成の間に、利用者がアプリを導入して起動した状況。
        Mock Copy-Item {
            New-Item -ItemType Directory -Path $global:MsixE2ETest.Data | Out-Null
            Set-Content -LiteralPath (Join-Path $global:MsixE2ETest.Data 'settings.json') -Value 'user settings'
            $global:MsixE2ETest.OtherInstalled = $true
        }
        $arguments = $script:Arguments

        & $script:ScriptPath @arguments 6> $null

        $LASTEXITCODE | Should -Be 1
        $result = Get-Content -LiteralPath (Join-Path $script:Artifacts 'msix.json') -Raw | ConvertFrom-Json
        $result.success | Should -BeFalse
        $result.failure | Should -BeLike '*PE 形式の実行ファイルではありません*'
        $result.cleanupErrors | Should -BeNullOrEmpty
        Get-Content -LiteralPath (Join-Path $script:Data 'settings.json') | Should -Be 'user settings'
        Should -Invoke Remove-AppxPackage -Times 0 -Exactly
        Should -Invoke Stop-Process -Times 0 -Exactly
    }

    It '既存の環境では開始せず、何も変えない: <Case>' -ForEach @(
        @{ Case = 'data'; Message = '*開始できません*' }
        @{ Case = 'package'; Message = '*開始できません*' }
        @{ Case = 'not-admin'; Message = '*管理者権限が必要です*' }
    ) {
        switch ($Case) {
            'data' { New-Item -ItemType Directory -Path $script:Data | Out-Null; Set-Content -LiteralPath (Join-Path $script:Data 'settings.json') -Value 'user settings' }
            'package' { $global:MsixE2ETest.OtherInstalled = $true }
            'not-admin' { Mock Test-Administrator { $false } }
        }
        $arguments = $script:Arguments

        & $script:ScriptPath @arguments 6> $null

        $LASTEXITCODE | Should -Be 1
        (Get-Content -LiteralPath (Join-Path $script:Artifacts 'msix.json') -Raw | ConvertFrom-Json).failure | Should -BeLike $Message
        if ($Case -eq 'data') { Get-Content -LiteralPath (Join-Path $script:Data 'settings.json') | Should -Be 'user settings' }
        Should -Invoke Invoke-ReleaseScriptOneLiner -Times 0 -Exactly
        Should -Invoke Add-AppxPackage -Times 0 -Exactly
        Should -Invoke Remove-AppxPackage -Times 0 -Exactly
        Should -Invoke Stop-Process -Times 0 -Exactly
    }

    Context '導入まで進む場合' {
        BeforeEach {
            $global:MsixE2ETest.Version = $script:Version
            $global:MsixE2ETest.Installed = $false
            $global:MsixE2ETest.Reinstalled = $false
            $global:MsixE2ETest.InstallLocation = Join-Path $TestDrive 'WindowsApps'
            $process = [pscustomobject]@{ HasExited = $false; ExitCode = 0; Path = (Join-Path $global:MsixE2ETest.InstallLocation 'app.exe') }
            # 起動直後の確認（2 秒）では動き続け、削除の後の待機では終了する。
            $process | Add-Member -MemberType ScriptMethod -Name WaitForExit -Value { param($milliseconds) $milliseconds -ne 2000 }
            $process | Add-Member -MemberType ScriptMethod -Name Kill -Value { param($tree) }
            $global:MsixE2ETest.Process = $process

            Mock New-SignedMsixRelease { New-TestSigningCertificate -CertificatePath $CertificatePath | Out-Null }
            Mock Remove-TrustedPeopleCertificate { }
            Mock Start-Process {
                $server = [pscustomobject]@{ HasExited = $false; ExitCode = 0 }
                $server | Add-Member -MemberType ScriptMethod -Name Kill -Value { param($tree) }
                $server | Add-Member -MemberType ScriptMethod -Name WaitForExit -Value { param($milliseconds) $true }
                $server
            }
            Mock Wait-Until { if (-not (& $Probe)) { throw $Failure } }
            Mock Invoke-WebRequest { [pscustomobject]@{ StatusCode = 200 } }
            $global:MsixE2ETest.Trusted = $false
            $global:MsixE2ETest.UninstallRemovesTrust = $true
            Mock Invoke-ReleaseScriptOneLiner {
                $state = $global:MsixE2ETest
                if ($Uri -like '*/uninstall.ps1') {
                    $state.Installed = $state.Reinstalled
                    if ($state.UninstallRemovesTrust) { $state.Trusted = $false }
                }
                else {
                    $state.Installed = $true
                    $state.Trusted = $true
                    $state.Uri = $Uri -replace 'install\.ps1$', 'SquirrelNotifier.appinstaller'
                }
            }
            # ダウンロードして実行するのは、導入済みでの再実行（install）と、最後の削除（uninstall）
            Mock Invoke-ReleaseScriptFile {
                if ($Uri -like '*/uninstall.ps1') {
                    $global:MsixE2ETest.Installed = $false
                    $global:MsixE2ETest.Trusted = $false
                }
            }
            Mock Test-CertificateTrusted { $global:MsixE2ETest.Trusted }
            Mock Get-AppInstallerRequestCount { 1 }
            Mock Get-AppxPackage {
                $state = $global:MsixE2ETest
                if ($state.Installed) {
                    [pscustomobject]@{ PackageFullName = 'package_full_name'; PackageFamilyName = 'package_family'; Version = "$($state.Version).0"; Status = 'Ok'; InstallLocation = $state.InstallLocation }
                }
            }
            Mock Remove-AppxPackage { $global:MsixE2ETest.Installed = $global:MsixE2ETest.Reinstalled }
            Mock Assert-InstalledPayload { 3 }
            Mock Get-AppInstallerUri { $global:MsixE2ETest.Uri }
            Mock Start-PackagedApplication {
                @{ schemaVersion = 1; updatedAt = [DateTimeOffset]::UtcNow.ToString('O') } | ConvertTo-Json |
                    Set-Content -LiteralPath (Join-Path $global:MsixE2ETest.Data 'review-status.json')
                123
            }
            Mock Get-Process { $global:MsixE2ETest.Process } -ParameterFilter { $Id -eq 123 }
        }

        It '成功した場合は、試験が作ったパッケージとデータを残さない' {
            $arguments = $script:Arguments

            & $script:ScriptPath @arguments 6> $null

            $result = Get-Content -LiteralPath (Join-Path $script:Artifacts 'msix.json') -Raw | ConvertFrom-Json
            $result.failure | Should -BeNullOrEmpty
            $result.cleanupErrors | Should -BeNullOrEmpty
            $LASTEXITCODE | Should -Be 0
            $result.observations.phase | Should -Be @('sign-and-verify', 'install', 'install-script-rerun', 'launch', 'uninstall', 'reinstall')
            Test-Path -LiteralPath $script:Data | Should -BeFalse
            # 削除は uninstall.ps1 が行うため、後始末は削除しない
            Should -Invoke Remove-AppxPackage -Times 0 -Exactly
            Should -Invoke Remove-TrustedPeopleCertificate -Times 1 -Exactly
        }

        It '導入のスクリプトが導入の後に失敗した場合も、パッケージと信頼登録を残さない' {
            Mock Invoke-ReleaseScriptOneLiner { $global:MsixE2ETest.Installed = $true; throw 'install.ps1 の実行に失敗しました' }
            $arguments = $script:Arguments

            & $script:ScriptPath @arguments 6> $null

            $LASTEXITCODE | Should -Be 1
            Should -Invoke Remove-AppxPackage -Times 1 -Exactly -ParameterFilter { $Package -ceq 'package_full_name' }
            Should -Invoke Remove-TrustedPeopleCertificate -Times 1 -Exactly
        }

        It '導入済みの環境でスクリプトが導入をやり直した場合は失敗する' {
            $global:MsixE2ETest.Requests = 0
            Mock Get-AppInstallerRequestCount { $global:MsixE2ETest.Requests++; $global:MsixE2ETest.Requests }
            $arguments = $script:Arguments

            & $script:ScriptPath @arguments 6> $null

            $LASTEXITCODE | Should -Be 1
            (Get-Content -LiteralPath (Join-Path $script:Artifacts 'msix.json') -Raw | ConvertFrom-Json).failure |
                Should -BeLike '*導入をやり直しました*'
        }

        It 'アンインストールの後もパッケージが残る場合は失敗し、後始末で削除する' {
            $global:MsixE2ETest.Reinstalled = $true
            $arguments = $script:Arguments

            & $script:ScriptPath @arguments 6> $null

            $LASTEXITCODE | Should -Be 1
            (Get-Content -LiteralPath (Join-Path $script:Artifacts 'msix.json') -Raw | ConvertFrom-Json).failure |
                Should -BeLike '*パッケージとパッケージ別フォルダの削除*'
            Should -Invoke Remove-AppxPackage -Times 1 -Exactly -ParameterFilter { $Package -ceq 'package_full_name' }
        }

        It 'アンインストールの後も信頼登録が残る場合は失敗し、後始末で解除する' {
            $global:MsixE2ETest.UninstallRemovesTrust = $false
            $arguments = $script:Arguments

            & $script:ScriptPath @arguments 6> $null

            $LASTEXITCODE | Should -Be 1
            (Get-Content -LiteralPath (Join-Path $script:Artifacts 'msix.json') -Raw | ConvertFrom-Json).failure |
                Should -BeLike '*信頼登録が残っています*'
            Should -Invoke Remove-TrustedPeopleCertificate -Times 1 -Exactly
        }
    }
}
