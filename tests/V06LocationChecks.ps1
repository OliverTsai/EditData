function Set-TestCoinPublication($fixture, [bool]$published) {
    $command = if ($published) { 'show-coins' } else { 'hide-coins' }
    $lastLine = if ($published) { 'TestGame 金幣欄位已公開。' } else { 'TestGame 金幣欄位已隱藏。' }
    $fixture.Process.StandardInput.WriteLine($command)
    $fixture.Process.StandardInput.Flush()
    $null = Read-InteractiveOutput $fixture.Process $lastLine
}

function Test-V06Relocate([Diagnostics.Process]$selector, $first) {
    $firstTarget = Send-TargetInput $selector ([string]$first.Process.Id)
    $firstLocation = Send-TargetInput $selector 'locate coins'
    $firstPreview = Send-TargetInput $selector 'set 8888'
    $firstExit = Complete-InteractiveFixture $first.Process $first.Stderr
    $second = Start-ScanGame @('--alternate-layout')
    $refreshed = Send-TargetInput $selector 'r'
    $secondTarget = Send-TargetInput $selector ([string]$second.Process.Id)
    $oldConfirmation = Send-TargetInput $selector 'confirm'
    $secondLocation = Send-TargetInput $selector 'locate coins'
    $secondPreview = Send-TargetInput $selector 'set 4321'
    $written = Send-TargetInput $selector 'confirm'
    if ($written -match '金幣修改完成') {
        $null = Read-InteractiveOutput $second.Process '金幣修改並回讀: 100 -> 4321'
    }
    $secondReadback = Send-TargetInput $selector 'locate coins'

    $instancePattern = '目前選取: PID \d+ \| 執行個體: ([0-9a-f]{32})'
    $firstInstance = [regex]::Match($firstTarget, $instancePattern)
    $secondInstance = [regex]::Match($secondTarget, $instancePattern)
    $passed = $firstInstance.Success -and $secondInstance.Success -and
        $firstInstance.Groups[1].Value -cne $secondInstance.Groups[1].Value -and
        $first.Process.Id -ne $second.Process.Id -and $first.Address -ne $second.Address -and
        $firstLocation -match '重新定位成功: coins \| 金幣 \| 值 100' -and
        $firstPreview -match '待確認金幣修改: 100 -> 8888' -and
        $firstExit.ExitCode -eq 0 -and -not $firstExit.Stderr -and
        $refreshed -match '原選取的 TestGame 已失效' -and $oldConfirmation -match '沒有待確認的金幣修改' -and
        $secondLocation -match '重新定位成功: coins \| 金幣 \| 值 100' -and
        $secondPreview -match '待確認金幣修改: 100 -> 4321' -and
        $written -match '金幣修改完成: 100 -> 4321，回讀: 4321' -and
        $secondReadback -match '重新定位成功: coins \| 金幣 \| 值 4321'
    $detail = if ($passed) {
        '重啟後 PID、執行個體識別碼、測試位址均不同。舊待確認修改失效；同一 coins 重新定位後才修改，兩端回讀 4321。'
    } else {
        "$firstTarget $firstLocation $firstPreview $refreshed $secondTarget $oldConfirmation $secondLocation $secondPreview $written $secondReadback"
    }
    [pscustomobject]@{ Passed = $passed; Detail = $detail; Game = $second }
}

function Test-V06LocationInvalid([Diagnostics.Process]$selector, $fixture) {
    $null = Send-TargetInput $selector 'set 4444'
    $unknown = Send-TargetInput $selector 'locate unknown'
    $unknownConfirm = Send-TargetInput $selector 'confirm'

    $null = Send-TargetInput $selector 'locate coins'
    $null = Send-TargetInput $selector 'set 4444'
    Set-TestCoinPublication $fixture $false
    $hiddenConfirm = Send-TargetInput $selector 'confirm'
    $hidden = Send-TargetInput $selector 'locate coins'
    $hiddenSet = Send-TargetInput $selector 'set 4444'
    $hiddenSearch = Send-TargetInput $selector 'scan 4321'

    Set-TestCoinPublication $fixture $true
    $restored = Send-TargetInput $selector 'locate coins'
    $null = Send-TargetInput $selector 'set 4444'
    Set-TestCoinPublication $fixture $false
    Set-TestCoinPublication $fixture $true
    $republishedConfirm = Send-TargetInput $selector 'confirm'
    $untouched = Send-TargetInput $selector 'locate coins'
    $null = Send-TargetInput $selector 'set 9876'
    $recoveredWrite = Send-TargetInput $selector 'confirm'
    if ($recoveredWrite -match '金幣修改完成') {
        $null = Read-InteractiveOutput $fixture.Process '金幣修改並回讀: 4321 -> 9876'
    }

    $passed = $unknown -match '重新定位失敗' -and $unknownConfirm -match '沒有待確認' -and
        $hiddenConfirm -match '重新定位失敗。金幣欄位已失效' -and $hidden -match '重新定位失敗' -and
        $hiddenSet -match '請先使用 next' -and $hiddenSearch -match '第一次搜尋 4321：0 筆符合' -and
        $restored -match '重新定位成功: coins \| 金幣 \| 值 4321' -and
        $republishedConfirm -match '重新定位失敗。金幣欄位已失效' -and
        $untouched -match '重新定位成功: coins \| 金幣 \| 值 4321' -and
        $recoveredWrite -match '金幣修改完成: 4321 -> 9876，回讀: 9876'
    $detail = if ($passed) {
        '未知識別碼、隱藏與重新公開均使舊確認失效，金幣維持 4321。重新定位並確認後，兩端回讀 9876。'
    } else {
        "$unknown $unknownConfirm $hiddenConfirm $hidden $hiddenSet $hiddenSearch $restored $republishedConfirm $untouched $recoveredWrite"
    }
    [pscustomobject]@{ Passed = $passed; Detail = $detail }
}

function Invoke-V06LocationChecks {
    $first = Start-ScanGame
    $selector = Start-TargetSelector
    try {
        $stderr = $selector.StandardError.ReadToEndAsync()
        $null = Read-TargetScreen $selector
        $relocate = Test-V06Relocate $selector $first
        $invalid = Test-V06LocationInvalid $selector $relocate.Game
        $result = Complete-InteractiveFixture $selector $stderr
        $exit = Complete-InteractiveFixture $relocate.Game.Process $relocate.Game.Stderr
        if ($exit.ExitCode -ne 0 -or $exit.Stderr) {
            throw "本輪 TestGame 結束失敗，結束碼 $($exit.ExitCode) $($exit.Stderr)"
        }
        Add-Check 'V06-POINTER-RELOCATE' '重啟後以相同識別碼重新定位' $result 0 '^$' '^$' $relocate.Passed $relocate.Detail
        Add-Check 'V06-POINTER-INVALID' '拒絕無法確認的識別碼及舊公開版本' $result 0 '^$' '^$' $invalid.Passed $invalid.Detail
    } finally {
        Close-TargetSelector $selector
    }
}
