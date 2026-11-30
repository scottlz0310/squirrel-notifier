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
        # 開いている間はアプリの置き換えが失敗する（アプリは再試行する）ため、読んだらすぐ閉じる
        [scriptblock]$ReadText = { param([string]$File) [IO.File]::ReadAllText($File) }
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
