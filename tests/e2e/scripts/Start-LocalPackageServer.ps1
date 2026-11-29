<#
.SYNOPSIS
    loopback で .appinstaller と MSIX を配信する E2E 用の HTTP サーバー。

.DESCRIPTION
    App Installer はパッケージを分割して取得するため、HEAD と byte range に応える。
    URL のパスをそのまま Root の下のファイルへ対応させ、Root の外は返さない。
    呼び出し元が停止するまで動き続ける。
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Root,
    [Parameter(Mandatory)][int]$Port,
    [Parameter(Mandatory)][string]$LogPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$rootPath = [System.IO.Path]::GetFullPath($Root).TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
$listener = [System.Net.HttpListener]::new()
$listener.Prefixes.Add("http://localhost:$Port/")
$listener.Start()

while ($listener.IsListening) {
    $context = $listener.GetContext()
    try {
        $request = $context.Request
        $response = $context.Response
        $range = $request.Headers['Range']
        $path = [System.IO.Path]::GetFullPath((Join-Path $rootPath ([uri]::UnescapeDataString($request.Url.AbsolutePath).TrimStart('/'))))
        if (-not $path.StartsWith($rootPath, [System.StringComparison]::OrdinalIgnoreCase) -or -not (Test-Path -LiteralPath $path -PathType Leaf)) {
            $response.StatusCode = 404
        }
        else {
            $stream = [System.IO.File]::OpenRead($path)
            try {
                $response.ContentType = 'application/octet-stream'
                $response.AddHeader('Accept-Ranges', 'bytes')
                $start = [long]0
                $end = $stream.Length - 1
                if ($range -match '^bytes=(\d+)-(\d*)$') {
                    $start = [long]$Matches[1]
                    if ($Matches[2]) { $end = [Math]::Min([long]$Matches[2], $end) }
                    $response.StatusCode = 206
                    $response.AddHeader('Content-Range', "bytes $start-$end/$($stream.Length)")
                }
                $remaining = $end - $start + 1
                $response.ContentLength64 = $remaining
                if ($request.HttpMethod -ne 'HEAD') {
                    $stream.Position = $start
                    $buffer = [byte[]]::new(1MB)
                    while ($remaining -gt 0) {
                        $read = $stream.Read($buffer, 0, [int][Math]::Min($remaining, $buffer.Length))
                        if ($read -le 0) { break }
                        $response.OutputStream.Write($buffer, 0, $read)
                        $remaining -= $read
                    }
                }
            }
            finally { $stream.Dispose() }
        }
        Add-Content -LiteralPath $LogPath -Value "$($request.HttpMethod) $($request.Url.AbsolutePath) range=$range -> $($response.StatusCode)"
        $response.Close()
    }
    catch {
        # 取得側が接続を切ることがある。記録して次の要求を待つ。
        Add-Content -LiteralPath $LogPath -Value "error $($_.Exception.Message)"
        $context.Response.Abort()
    }
}
