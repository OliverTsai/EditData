function Confirm-FreezeCandidate([Diagnostics.Process]$selector, [int]$coins) {
    $null = Send-TargetInput $selector "scan $coins"
    $next = Send-TargetInput $selector "next $coins"
    if ($next -notmatch '已確認唯一候選為 TestGame 的金幣欄位') {
        throw "未確認鎖定案例的金幣欄位。$next"
    }
}

function Test-V05Stop([Diagnostics.Process]$selector, $fixture) {
    $null = Send-TargetInput $selector ([string]$fixture.Process.Id)
    $unconfirmed = Send-TargetInput $selector 'freeze 120'
    $null = Send-TargetInput $selector 'scan 100'
    $null = Send-TargetInput $selector 'next 100'
    $ambiguous = Send-TargetInput $selector 'freeze 120'
    Invoke-GameSpend $fixture 'spend' 99 100
    $narrowed = Send-TargetInput $selector 'next 99'
    $started = Send-TargetInput $selector 'freeze 120'
    $null = Read-InteractiveOutput $fixture.Process 'TestGame 金幣已鎖定: 120'
    Invoke-GameSpend $fixture 'spend' 120 100
    Invoke-GameSpend $fixture 'spend-both' 120 99
    $blockedSet = Send-TargetInput $selector 'set 800'
    $read = Send-TargetInput $selector 'scan 120'
    $stopped = Send-TargetInput $selector 'stop'
    $null = Read-InteractiveOutput $fixture.Process 'TestGame 金幣鎖定已停止。'
    $idle = Send-TargetInput $selector 'stop'
    Invoke-GameSpend $fixture 'spend' 119 99
    $after = Send-TargetInput $selector 'scan 119'

    $passed = $unconfirmed -match '請先使用 next' -and $ambiguous -match '請先使用 next' -and
        $narrowed -match '已確認唯一候選' -and $started -match '金幣鎖定已啟用: 120' -and
        $started -match '金幣鎖定: 已啟用（120）' -and $blockedSet -match '請先輸入 stop' -and
        $read -match 'coins \| 金幣 \| 值 120' -and $stopped -match '金幣鎖定已停止' -and
        $stopped -match '金幣鎖定: 未啟用' -and $idle -match '目前沒有金幣鎖定' -and
        $after -match 'coins \| 金幣 \| 值 119'
    $detail = if ($passed) { '未確認或多筆候選遭拒。鎖定 120 時金幣不變，干擾欄位 A 仍可變更，B 維持 99。停止後金幣降至 119。' } else {
        "$unconfirmed $ambiguous $narrowed $started $blockedSet $read $stopped $idle $after"
    }
    [pscustomobject]@{ Passed = $passed; Detail = $detail }
}

function Test-V05Cleanup([Diagnostics.Process]$selector, $first, $second) {
    Confirm-FreezeCandidate $selector 119
    $started = Send-TargetInput $selector 'freeze 130'
    $null = Read-InteractiveOutput $first.Process 'TestGame 金幣已鎖定: 130'
    $repeated = Send-TargetInput $selector 'freeze 140'
    Invoke-GameSpend $first 'spend' 130 99
    $switched = Send-TargetInput $selector ([string]$second.Process.Id)
    $null = Read-InteractiveOutput $first.Process 'TestGame 金幣鎖定已停止。'
    Invoke-GameSpend $first 'spend' 129 99
    $null = Send-TargetInput $selector 'scan 100'
    Invoke-GameSpend $second 'spend' 99 100
    $secondCoins = Send-TargetInput $selector 'next 99'
    $secondStarted = Send-TargetInput $selector 'freeze 145'
    $null = Read-InteractiveOutput $second.Process 'TestGame 金幣已鎖定: 145'
    $secondExit = Complete-InteractiveFixture $second.Process $second.Stderr
    $lost = Send-TargetInput $selector 'r'
    $watch = Send-TargetInput $selector ([string]$first.Process.Id)
    Confirm-FreezeCandidate $selector 129
    $beforeQuit = Send-TargetInput $selector 'freeze 150'
    $null = Read-InteractiveOutput $first.Process 'TestGame 金幣已鎖定: 150'

    $passed = $started -match '金幣鎖定已啟用: 130' -and
        $repeated -match '金幣已鎖定為 130' -and $repeated -match '金幣鎖定: 已啟用（130）' -and
        $repeated -notmatch '金幣鎖定已啟用' -and
        $switched -match "目前選取: PID $($second.Process.Id) " -and $switched -match '金幣鎖定已停止' -and
        $switched -match '金幣鎖定: 未啟用' -and $secondCoins -match '已確認唯一候選' -and
        $secondStarted -match '金幣鎖定已啟用: 145' -and
        $secondExit.ExitCode -eq 0 -and -not $secondExit.Stderr -and
        $lost -match '原選取的 TestGame 已失效' -and $lost -match '目前選取: 無' -and
        $lost -match '金幣鎖定: 未啟用' -and $watch -match '金幣鎖定: 未啟用' -and
        $beforeQuit -match '金幣鎖定已啟用: 150'
    $detail = if ($passed) { '重複啟動保留 130。切換解除舊目標且新目標未鎖定，TestGame 退出後刷新清除選取。' } else {
        "$started $repeated $switched $secondCoins $secondStarted $lost $watch $beforeQuit"
    }
    [pscustomobject]@{ Passed = $passed; Detail = $detail }
}

function Test-V05ConnectionLoss($fixture) {
    $owner = Start-TargetSelector
    try {
        $null = Read-TargetScreen $owner
        $null = Send-TargetInput $owner ([string]$fixture.Process.Id)
        Confirm-FreezeCandidate $owner 149
        $started = Send-TargetInput $owner 'freeze 155'
        $null = Read-InteractiveOutput $fixture.Process 'TestGame 金幣已鎖定: 155'
        $owner.Kill()
        if (-not $owner.WaitForExit(5000)) {
            throw '本輪 GameTrainer 未在斷線測試中結束。'
        }
        $null = Read-InteractiveOutput $fixture.Process 'TestGame 金幣鎖定已停止。'
        Invoke-GameSpend $fixture 'spend' 154 99
        [pscustomobject]@{ Passed = ($started -match '金幣鎖定已啟用: 155'); ExitCode = $owner.ExitCode }
    } finally {
        Close-TargetSelector $owner
    }
}

function Invoke-V05FreezeChecks {
    $first = Start-ScanGame
    $second = Start-ScanGame
    $selector = Start-TargetSelector
    try {
        $stderr = $selector.StandardError.ReadToEndAsync()
        $null = Read-TargetScreen $selector
        $stop = Test-V05Stop $selector $first
        $cleanup = Test-V05Cleanup $selector $first $second
        $result = Complete-InteractiveFixture $selector $stderr
        $null = Read-InteractiveOutput $first.Process 'TestGame 金幣鎖定已停止。'
        Invoke-GameSpend $first 'spend' 149 99
        $lostOwner = Test-V05ConnectionLoss $first
        $exit = Complete-InteractiveFixture $first.Process $first.Stderr
        if ($exit.ExitCode -ne 0 -or $exit.Stderr) {
            throw "本輪 TestGame 結束失敗，結束碼 $($exit.ExitCode) $($exit.Stderr)"
        }
        Add-Check 'V05-FREEZE-STOP' '鎖定已確認的金幣並停止' $result 0 '^$' '^$' $stop.Passed $stop.Detail
        $detail = "$($cleanup.Detail) GameTrainer 正常退出及強制斷線後皆解除鎖定，強制退出碼 $($lostOwner.ExitCode)。"
        Add-Check 'V05-FREEZE-CLEANUP' '重複啟動、目標切換、程式退出與斷線' $result 0 '^$' '^$' ($cleanup.Passed -and $lostOwner.Passed) $detail
    } finally {
        Close-TargetSelector $selector
    }
}
