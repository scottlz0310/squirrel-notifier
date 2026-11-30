<#
.SYNOPSIS
    E2E が、Squirrel Notifier の公開状態（review-status.json）を読みます。
.DESCRIPTION
    アプリは公開状態を一時ファイルからの置き換えで書き換え続けるため、読み取りが置き換えと
    重なると共有違反になることがあります。IOException の場合だけ期限まで読み直し、
    内容の不正などの失敗はそのまま返します（#585）。読み取り側の規則は
    docs/review-status-contract.md の「書き出しの仕様」です。
#>

function Read-ReviewStatus {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][DateTimeOffset]$Deadline,
        [int]$RetryIntervalMilliseconds = 200,
        [scriptblock]$ReadText = {
            param([string]$File)
            # アプリの置き換えを妨げないように共有して開き、読んだらすぐ閉じる
            $stream = [IO.File]::Open($File, 'Open', 'Read', 'ReadWrite, Delete')
            try { [IO.StreamReader]::new($stream, [Text.Encoding]::UTF8).ReadToEnd() }
            finally { $stream.Dispose() }
        }
    )

    while ($true) {
        try {
            $text = & $ReadText $Path
            break
        }
        catch [IO.IOException] {
            if ([DateTimeOffset]::UtcNow -ge $Deadline) {
                throw "公開状態を期限内に読めませんでした: $Path $($_.Exception.Message)"
            }
            Start-Sleep -Milliseconds $RetryIntervalMilliseconds
        }
    }

    $text | ConvertFrom-Json
}
