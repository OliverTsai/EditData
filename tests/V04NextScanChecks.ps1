function Start-ScanGame([string[]]$arguments = @()) {
    $game = Start-InteractiveFixture $testGameExe $arguments
    $ownedGames.Add($game)
    $stderr = $game.StandardError.ReadToEndAsync()
    $banner = Read-InteractiveOutput $game '按 Ctrl+C 結束。'
    $address = [regex]::Match($banner, '(?m)^金幣位址: (0x[0-9A-F]+)\r?$')
    if ($banner -notmatch "(?m)^PID: $($game.Id)\r?$" -or $banner -notmatch '金幣初始值: 100' -or -not $address.Success) {
        throw "無法確認本次 TestGame 的 PID、金幣初始值或測試位址。$banner"
    }
    [pscustomobject]@{ Process = $game; Stderr = $stderr; Address = $address.Groups[1].Value }
}

function Invoke-GameSpend($fixture, [string]$command, [int]$coins, [int]$decoyA) {
    $fixture.Process.StandardInput.WriteLine($command)
    $fixture.Process.StandardInput.Flush()
    $null = Read-InteractiveOutput $fixture.Process "測試欄位: 金幣 $coins | 干擾欄位 A $decoyA | 干擾欄位 B 99"
}

function Test-V04Narrow([Diagnostics.Process]$selector, $fixture) {
    $null = Send-TargetInput $selector ([string]$fixture.Process.Id)
    $first = Send-TargetInput $selector 'scan 100'
    Invoke-GameSpend $fixture 'spend' 99 100
    $narrowed = Send-TargetInput $selector 'next 99'
    $preview = Send-TargetInput $selector 'set 9999'
    $cancel = Send-TargetInput $selector 'cancel'
    $cancelled = Send-TargetInput $selector 'confirm'
    $still99 = Send-TargetInput $selector 'next 99'
    $null = Send-TargetInput $selector 'set 9999'
    $written = Send-TargetInput $selector 'confirm'
    if ($written -match '金幣修改完成') {
        $null = Read-InteractiveOutput $fixture.Process '金幣修改並回讀: 99 -> 9999'
    }
    $readback = Send-TargetInput $selector 'scan 9999'
    $decoy = Send-TargetInput $selector 'scan 99'
    $decoyOnly = Send-TargetInput $selector 'next 99'
    $decoySet = Send-TargetInput $selector 'set 7777'
    $decoyConfirm = Send-TargetInput $selector 'confirm'

    $passed = $first -match '第一次搜尋 100：2 筆符合' -and $first -match 'decoy-100 \| 干擾欄位 A \| 值 100' -and
        $narrowed -match '下一次搜尋 99：1 筆符合' -and $narrowed -match 'coins \| 金幣 \| 值 99' -and
        $narrowed -match '已確認唯一候選' -and $narrowed -notmatch 'decoy-99' -and
        $preview -match '待確認金幣修改: 99 -> 9999' -and $cancel -match '已取消待確認的修改' -and
        $cancelled -match '沒有待確認的金幣修改' -and $still99 -match 'coins \| 金幣 \| 值 99' -and
        $written -match '金幣修改完成: 99 -> 9999，回讀: 9999' -and $readback -match 'coins \| 金幣 \| 值 9999' -and
        $decoy -match '第一次搜尋 99：1 筆符合' -and $decoy -match 'decoy-99 \| 干擾欄位 B \| 值 99' -and
        $decoyOnly -match '唯一候選不是 TestGame 的金幣欄位' -and $decoySet -match '請先使用 next' -and
        $decoyConfirm -match '沒有待確認'
    $detail = if ($passed) { '初搜 100 得兩筆。金幣變為 99 後只保留 coins。取消不改值，確認後兩端回讀 9999。只剩干擾欄位也不允許修改。' } else {
        "$first $narrowed $preview $cancel $cancelled $still99 $written $readback $decoy $decoyOnly $decoySet $decoyConfirm"
    }
    [pscustomobject]@{ Passed = $passed; Detail = $detail }
}

function Test-V04Ambiguous([Diagnostics.Process]$selector, $fixture, $other) {
    $null = Send-TargetInput $selector ([string]$fixture.Process.Id)
    $noFirst = Send-TargetInput $selector 'next 99'
    $null = Send-TargetInput $selector 'scan 100'
    $empty = Send-TargetInput $selector 'next 42'
    $emptySet = Send-TargetInput $selector 'set 7777'
    $emptyConfirm = Send-TargetInput $selector 'confirm'
    $null = Send-TargetInput $selector 'scan 100'
    Invoke-GameSpend $fixture 'spend-both' 99 99
    $ambiguous = Send-TargetInput $selector 'next 99'
    $ambiguousSet = Send-TargetInput $selector 'set 7777'
    $ambiguousConfirm = Send-TargetInput $selector 'confirm'
    Invoke-GameSpend $fixture 'spend' 98 99
    $narrowedAgain = Send-TargetInput $selector 'next 98'
    $preview = Send-TargetInput $selector 'set 7777'
    Invoke-GameSpend $fixture 'spend' 97 99
    $stale = Send-TargetInput $selector 'confirm'
    $still97 = Send-TargetInput $selector 'scan 97'
    $null = Send-TargetInput $selector 'next 97'
    $null = Send-TargetInput $selector 'set 7777'
    $null = Send-TargetInput $selector ([string]$other.Process.Id)
    $switchConfirm = Send-TargetInput $selector 'confirm'
    $switchNext = Send-TargetInput $selector 'next 97'
    $otherCoins = Send-TargetInput $selector 'scan 9999'
    $null = Send-TargetInput $selector ([string]$fixture.Process.Id)
    $backNext = Send-TargetInput $selector 'next 97'
    $backCoins = Send-TargetInput $selector 'scan 97'
    $null = Send-TargetInput $selector 'next 97'
    $exitPreview = Send-TargetInput $selector 'set 7777'
    $gameExit = Complete-InteractiveFixture $fixture.Process $fixture.Stderr
    $exitConfirm = Send-TargetInput $selector 'confirm'

    $passed = $noFirst -match '請先使用 scan 重新初搜' -and $empty -match '下一次搜尋 42：0 筆符合' -and
        $emptySet -match '請先使用 next' -and $emptyConfirm -match '沒有待確認' -and
        $ambiguous -match '下一次搜尋 99：2 筆符合' -and $ambiguous -match '候選仍有多筆' -and
        $ambiguous -match 'coins \| 金幣 \| 值 99' -and $ambiguous -match 'decoy-100 \| 干擾欄位 A \| 值 99' -and
        $ambiguous -notmatch 'decoy-99' -and $ambiguousSet -match '請先使用 next' -and $ambiguousConfirm -match '沒有待確認' -and
        $narrowedAgain -match '下一次搜尋 98：1 筆符合' -and $preview -match '待確認金幣修改: 98 -> 7777' -and
        $stale -match '金幣已變為 97' -and $still97 -match 'coins \| 金幣 \| 值 97' -and
        $switchConfirm -match '沒有待確認' -and $switchNext -match '請先使用 scan 重新初搜' -and
        $backNext -match '請先使用 scan 重新初搜' -and $otherCoins -match 'coins \| 金幣 \| 值 9999' -and
        $backCoins -match 'coins \| 金幣 \| 值 97' -and $exitPreview -match '待確認金幣修改: 97 -> 7777' -and
        $gameExit.ExitCode -eq 0 -and -not $gameExit.Stderr -and $exitConfirm -match '原選取的 TestGame 已失效' -and
        $exitConfirm -match '請先選取本機 TestGame'
    $detail = if ($passed) { '未初搜、零筆、多筆、確認前變值、切換及退出均擋下修改。再次篩選按上一輪候選進行。' } else {
        "$noFirst $empty $emptySet $emptyConfirm $ambiguous $ambiguousSet $ambiguousConfirm $narrowedAgain $preview $stale $still97 $switchConfirm $switchNext $otherCoins $backNext $backCoins $exitPreview $exitConfirm"
    }
    [pscustomobject]@{ Passed = $passed; Detail = $detail }
}

function Invoke-V04NextScanChecks {
    $first = Start-ScanGame
    $second = Start-ScanGame
    $selector = Start-TargetSelector
    try {
        $stderr = $selector.StandardError.ReadToEndAsync()
        $null = Read-TargetScreen $selector
        $narrow = Test-V04Narrow $selector $first
        $ambiguous = Test-V04Ambiguous $selector $second $first
        $result = Complete-InteractiveFixture $selector $stderr
        $exit = Complete-InteractiveFixture $first.Process $first.Stderr
        if ($exit.ExitCode -ne 0 -or $exit.Stderr) {
            throw "本輪 TestGame 正常結束失敗，結束碼 $($exit.ExitCode) $($exit.Stderr)"
        }
        Add-Check 'V04-NEXT-NARROW' '只從上一輪候選篩選，再確認修改和回讀' $result 0 '^$' '^$' $narrow.Passed $narrow.Detail
        Add-Check 'V04-NEXT-AMBIGUOUS' '拒絕不明確或失效的修改' $result 0 '^$' '^$' $ambiguous.Passed $ambiguous.Detail
    } finally {
        Close-TargetSelector $selector
    }
}
