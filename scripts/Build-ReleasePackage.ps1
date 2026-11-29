<#
.SYNOPSIS
    x64 の publish、MSI、未署名の MSIX を同じ手順で生成します。署名、.appinstaller、checksum は
    Complete-ReleasePackage.ps1 がそろえます。
#>
[CmdletBinding()]
param(
    [string]$Version,

    [ValidateSet('x64')]
    [string]$Platform = 'x64',

    [string]$OutputDirectory = (Join-Path (Get-Location) 'release-output'),

    # 省略すると Build-MsixPackage.ps1 が NuGet のパッケージから解決する
    [string]$MakeAppxPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Get-ReleaseAssetNames.ps1')

$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$projectPath = Join-Path $repoRoot 'winui3\SquirrelNotifier.WinUI3\SquirrelNotifier.WinUI3.csproj'
$installerProject = Join-Path $repoRoot 'winui3\SquirrelNotifier.Installer\SquirrelNotifier.Installer.wixproj'
$majorUpgradeScript = Join-Path $repoRoot 'scripts\test-msi-major-upgrade.ps1'
$outputRoot = [System.IO.Path]::GetFullPath($OutputDirectory)
$publishDirectory = Join-Path $outputRoot "publish\$Platform"
$msiDirectory = Join-Path $outputRoot "msi\$Platform"

if ([string]::IsNullOrWhiteSpace($Version)) {
    $Version = & (Join-Path $PSScriptRoot 'Get-ProjectVersion.ps1') -ProjectPath $projectPath
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') {
    throw "release version が SemVer の 3 要素形式ではありません: $Version"
}

if (-not (Get-Command wix -ErrorAction SilentlyContinue)) {
    throw 'WiX CLI が見つかりません。先に dotnet tool install --global wix --version 7.0.0 を実行してください。'
}
$wixVersion = (& wix --version 2>$null | Select-Object -First 1 | Out-String).Trim()
if ($wixVersion -notmatch '^7\.') {
    throw "WiX CLI 7.x が必要です。検出値: $wixVersion"
}

New-Item -ItemType Directory -Path $publishDirectory, $msiDirectory -Force | Out-Null

dotnet publish $projectPath `
    --configuration Release `
    --runtime "win-$Platform" `
    --self-contained true `
    --output $publishDirectory `
    /p:Platform=$Platform `
    /p:Version=$Version `
    /p:PublishSingleFile=false `
    /p:IncludeNativeLibrariesForSelfExtract=true
if ($LASTEXITCODE -ne 0) {
    throw 'release publish に失敗しました。'
}

dotnet build $installerProject `
    --configuration Release `
    /p:Platform=$Platform `
    /p:HarvestPath=$publishDirectory `
    /p:PackageVersion=$Version `
    /p:OutputPath=$msiDirectory
if ($LASTEXITCODE -ne 0) {
    throw 'MSI build に失敗しました。'
}

$msi = Get-ChildItem -LiteralPath $msiDirectory -Filter '*.msi' -File -Recurse | Sort-Object FullName | Select-Object -First 1
if ($null -eq $msi) {
    throw "MSI が見つかりません: $msiDirectory"
}
& pwsh -NoProfile -File $majorUpgradeScript -MsiPath $msi.FullName
if ($LASTEXITCODE -ne 0) {
    throw 'MSI MajorUpgrade 検証に失敗しました。'
}

$names = Get-ReleaseAssetNames -Version $Version
$msiPath = Join-Path $outputRoot $names.Msi
Copy-Item -LiteralPath $msi.FullName -Destination $msiPath -Force

$msixArguments = @{ PayloadDirectory = $publishDirectory; OutputDirectory = $outputRoot; Version = $Version }
if ($MakeAppxPath) { $msixArguments.MakeAppxPath = $MakeAppxPath }
$msixPath = & (Join-Path $PSScriptRoot 'Build-MsixPackage.ps1') @msixArguments
if ((Split-Path -Leaf $msixPath) -cne $names.Msix) {
    throw "MSIX の名前が配布物の定義と一致しません: $msixPath"
}

$manifest = [ordered]@{
    schemaVersion = 3
    version = $Version
    platform = $Platform
    publishDirectory = [System.IO.Path]::GetRelativePath($outputRoot, $publishDirectory)
    msi = $names.Msi
    msix = $names.Msix
    createdAt = [DateTimeOffset]::UtcNow.ToString('O')
}
$manifest | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $outputRoot 'release-package.json') -Encoding utf8

Write-Host "release package を生成しました: $outputRoot"
