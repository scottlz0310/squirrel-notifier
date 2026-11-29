BeforeAll {
    . (Join-Path $PSScriptRoot 'Get-AppInstallerContent.ps1')
}

Describe '公開する .appinstaller の内容' {
    It '固定 URL と版付きの MSIX を、マニフェストの識別子で指す' {
        $content = Get-AppInstallerContent -Version '1.2.3' -ReleaseBaseUri 'https://github.com/owner/repo/releases/'

        [xml]$document = $content
        $root = $document.DocumentElement
        $root.NamespaceURI | Should -Be 'http://schemas.microsoft.com/appx/appinstaller/2018'
        $root.Version | Should -Be '1.2.3.0'
        $root.Uri | Should -Be 'https://github.com/owner/repo/releases/latest/download/SquirrelNotifier.appinstaller'
        [xml]$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../winui3/SquirrelNotifier.Msix/AppxManifest.xml') -Raw
        $root.MainPackage.Name | Should -Be $manifest.Package.Identity.Name
        $root.MainPackage.Publisher | Should -Be $manifest.Package.Identity.Publisher
        $root.MainPackage.ProcessorArchitecture | Should -Be 'x64'
        $root.MainPackage.Version | Should -Be '1.2.3.0'
        $root.MainPackage.Uri | Should -Be 'https://github.com/owner/repo/releases/download/v1.2.3/SquirrelNotifier-1.2.3-x64.msix'
        # 更新の適用は利用者の操作で行うため、OS の自動更新は設定しない
        $root.ChildNodes.Count | Should -Be 1
        $content | Should -Not -BeLike "*`r*"
    }

    It 'XML の特殊文字をエスケープする' {
        $manifest = Join-Path $TestDrive 'AppxManifest.xml'
        Set-Content -LiteralPath $manifest -Value '<Package><Identity Name="n" Publisher="CN=a &amp; b" ProcessorArchitecture="x64" /></Package>'

        [xml]$document = Get-AppInstallerContent -Version '1.2.3' -ReleaseBaseUri 'http://host/releases?a=1&b=2' -ManifestPath $manifest

        $document.DocumentElement.MainPackage.Publisher | Should -Be 'CN=a & b'
        $document.DocumentElement.Uri | Should -BeLike 'http://host/releases?a=1&b=2/*'
    }
}
