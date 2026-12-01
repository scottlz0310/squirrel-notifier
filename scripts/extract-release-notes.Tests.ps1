# Pester v5 tests for extract-release-notes.ps1
# 公開 release 本文の主要経路の回帰防止。版系列境界・前版選択・セクション名マップを固定する。

BeforeAll {
    $script:ScriptPath = Join-Path $PSScriptRoot 'extract-release-notes.ps1'
    $script:WorkDir = Join-Path ([System.IO.Path]::GetTempPath()) ("rn-tests-" + [guid]::NewGuid())
    New-Item -ItemType Directory -Path $script:WorkDir -Force | Out-Null

    # 合成 CHANGELOG: 版系列境界（0.1.0 の下に旧系列 3.1.0）を含む
    $changelog = @'
# Changelog

## [Unreleased]

## [0.1.3] - 2026-06-27

### Added
- 機能A を追加（#1）

### Fixed
- 不具合B を修正（#2）

## [0.1.2] - 2026-06-21

### Changed
- 変更C（#3）

## [0.1.0] - 2026-06-21

### Added
- 初回リリース（#4）

## [3.1.0] - 2025-12-15

### Added
- 旧系列のエントリ

[Unreleased]: https://example.com/compare/v0.1.3...HEAD
[0.1.3]: https://example.com/compare/v0.1.2...v0.1.3
[0.1.2]: https://example.com/compare/v0.1.1...v0.1.2
[0.1.0]: https://example.com/releases/tag/v0.1.0
[3.1.0]: https://example.com/compare/v3.0.0...v3.1.0
'@
    $script:ChangelogPath = Join-Path $script:WorkDir 'CHANGELOG.md'
    Set-Content -LiteralPath $script:ChangelogPath -Value $changelog -Encoding utf8

    $script:TemplatePath = Join-Path $script:WorkDir 'TEMPLATE.md'
    Set-Content -LiteralPath $script:TemplatePath -Value "## インストール`n{{VERSION}}" -Encoding utf8

    function Invoke-Gen([string]$Version) {
        $out = Join-Path $script:WorkDir ("out-$Version.md")
        & $script:ScriptPath -Version $Version `
            -ChangelogPath $script:ChangelogPath `
            -TemplatePath $script:TemplatePath `
            -OutPath $out | Out-Null
        return (Get-Content -LiteralPath $out -Raw)
    }
}

AfterAll {
    if ($script:WorkDir -and (Test-Path $script:WorkDir)) {
        Remove-Item -Recurse -Force $script:WorkDir
    }
}

Describe 'extract-release-notes' {
    It '前版が無い最古版 (0.1.0) は Full Changelog リンクを出さない' {
        $r = Invoke-Gen '0.1.0'
        $r | Should -Not -Match 'Full Changelog'
    }

    It '版系列境界を跨がず正しい直前版を選ぶ (0.1.3 -> 0.1.2)' {
        $r = Invoke-Gen '0.1.3'
        $r | Should -Match 'compare/v0\.1\.2\.\.\.v0\.1\.3'
        $r | Should -Not -Match 'v3\.1\.0'
    }

    It 'セクション名を日本語へマップする' {
        $r = Invoke-Gen '0.1.3'
        $r | Should -Match '### 追加'
        $r | Should -Match '### 修正'
        $r | Should -Not -Match '### Added'
    }

    It '最後のバージョン節でフッタのリンク定義を本文に取り込まない' {
        $r = Invoke-Gen '3.1.0'
        $r | Should -Not -Match '(?m)^\[3\.1\.0\]:'
        $r | Should -Not -Match '(?m)^\[Unreleased\]:'
    }

    It 'after で区切った案内は、指定より後の版だけに載せる: <Version>' -ForEach @(
        @{ Version = '0.1.0'; Included = $false }
        @{ Version = '0.1.2'; Included = $false }
        @{ Version = '0.1.3'; Included = $true }
    ) {
        $template = Join-Path $script:WorkDir 'TEMPLATE-after.md'
        Set-Content -LiteralPath $template -Value "共通`n<!-- after: 0.1.2 -->`n新しい配布物 {{VERSION}}`n<!-- /after -->`n末尾"
        $out = Join-Path $script:WorkDir "after-$Version.md"

        & $script:ScriptPath -Version $Version -ChangelogPath $script:ChangelogPath -TemplatePath $template -OutPath $out 6> $null

        $r = Get-Content -LiteralPath $out -Raw
        $r | Should -Match '共通'
        $r | Should -Match '末尾'
        $r.Contains("新しい配布物 $Version") | Should -Be $Included
        $r | Should -Not -Match '<!--'
    }

    It 'after の区切りが対応しないテンプレートを拒否する: <Case>' -ForEach @(
        @{ Case = '閉じていない'; Body = "<!-- after: 0.1.2 -->`n本文" }
        @{ Case = '開いていない'; Body = "本文`n<!-- /after -->" }
        @{ Case = '版の形式が違う'; Body = "<!-- after: v0.1 -->`n本文`n<!-- /after -->" }
    ) {
        $template = Join-Path $script:WorkDir 'TEMPLATE-broken.md'
        Set-Content -LiteralPath $template -Value $Body

        { & $script:ScriptPath -Version '0.1.3' -ChangelogPath $script:ChangelogPath -TemplatePath $template -OutPath (Join-Path $script:WorkDir 'broken.md') } |
            Should -Throw '*区切りが対応していません*'
    }

    It 'リポジトリのテンプレートは、MSIX の案内を 0.26.1 より後の版だけに載せる: <Version>' -ForEach @(
        @{ Version = '0.26.1'; Included = $false }
        @{ Version = '0.26.2'; Included = $true }
    ) {
        $changelog = Join-Path $script:WorkDir 'CHANGELOG-template.md'
        Set-Content -LiteralPath $changelog -Value "## [$Version] - 2026-01-01`n`n### Added`n- 項目"
        $out = Join-Path $script:WorkDir "template-$Version.md"

        & $script:ScriptPath -Version $Version -ChangelogPath $changelog -OutPath $out `
            -TemplatePath (Join-Path $PSScriptRoot '../.github/RELEASE_TEMPLATE.md') 6> $null

        $r = Get-Content -LiteralPath $out -Raw
        $r | Should -Match "SquirrelNotifier-Setup-$([regex]::Escape($Version))-x64\.msi"
        $r | Should -Match '前提条件'
        $r.Contains('SquirrelNotifier.appinstaller') | Should -Be $Included
        $r.Contains('SquirrelNotifier-signing.cer') | Should -Be $Included
    }

    It 'リポジトリのテンプレートは、install.ps1 の案内を 0.27.1 より後の版だけに載せる: <Version>' -ForEach @(
        @{ Version = '0.27.1'; Included = $false }
        @{ Version = '0.27.2'; Included = $true }
    ) {
        $changelog = Join-Path $script:WorkDir 'CHANGELOG-install.md'
        Set-Content -LiteralPath $changelog -Value "## [$Version] - 2026-01-01
### Added
- 項目"
        $out = Join-Path $script:WorkDir "install-$Version.md"

        & $script:ScriptPath -Version $Version -ChangelogPath $changelog -OutPath $out -TemplatePath (Join-Path $PSScriptRoot '../.github/RELEASE_TEMPLATE.md') 6> $null

        $r = Get-Content -LiteralPath $out -Raw
        $r.Contains('/releases/latest/download/install.ps1') | Should -Be $Included
        # 手動で導入する手順は、スクリプトのある版でも残す
        $r.Contains('Import-Certificate') | Should -BeTrue
    }

    It 'リポジトリのテンプレートは、uninstall.ps1 の案内を 0.28.0 より後の版だけに載せる: <Version>' -ForEach @(
        @{ Version = '0.28.0'; Included = $false }
        @{ Version = '0.28.1'; Included = $true }
    ) {
        $changelog = Join-Path $script:WorkDir 'CHANGELOG-uninstall.md'
        Set-Content -LiteralPath $changelog -Value "## [$Version] - 2026-01-01`n`n### Added`n- 項目"
        $out = Join-Path $script:WorkDir "uninstall-$Version.md"

        & $script:ScriptPath -Version $Version -ChangelogPath $changelog -OutPath $out -TemplatePath (Join-Path $PSScriptRoot '../.github/RELEASE_TEMPLATE.md') 6> $null

        $r = Get-Content -LiteralPath $out -Raw
        $r.Contains('/releases/latest/download/uninstall.ps1') | Should -Be $Included
        # 前後の版の範囲を分けても、同じ版に載る案内は残す
        $r.Contains('以前のセットアップ Zip を使っている場合') | Should -BeTrue
    }
}

Describe 'RELEASE_TEMPLATE.md' {
    BeforeAll {
        $root = Join-Path $PSScriptRoot '..'
        $script:Template = Get-Content -LiteralPath (Join-Path $root '.github/RELEASE_TEMPLATE.md') -Raw
        $script:Project = [xml](Get-Content -LiteralPath (Join-Path $root 'winui3/SquirrelNotifier.WinUI3/SquirrelNotifier.WinUI3.csproj') -Raw)
        $script:MainWindow = Get-Content -LiteralPath (Join-Path $root 'winui3/SquirrelNotifier.WinUI3/MainWindow.xaml') -Raw
    }

    It '手で更新が必要な版を直書きしない: <Case>' -ForEach @(
        @{ Case = '.NET の版'; Pattern = '\.NET \d' }
        @{ Case = '外部ツールの最低版'; Pattern = 'v\d+\.\d+\.\d+\s*以降' }
        @{ Case = 'Node.js の版'; Pattern = 'Node\S*\s*>=\s*\d' }
    ) {
        $script:Template | Should -Not -Match $Pattern
    }

    It 'OS の最低版が csproj の SupportedOSPlatformVersion と一致する' {
        $declared = [version]([string]$script:Project.Project.PropertyGroup.SupportedOSPlatformVersion).Trim()

        $script:Template.Contains("($($declared.ToString(3))) 以降") | Should -BeTrue
    }

    It '設定項目の名前が画面と一致する' {
        $script:MainWindow.Contains('Text="Command Path:"') | Should -BeTrue
        $script:Template.Contains('「Command Path」') | Should -BeTrue
        $script:Template.Contains('Subscriber Command Path') | Should -BeFalse
    }
}
