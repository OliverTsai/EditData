function Start-GameWindow {
    $child = Start-InteractiveFixture $guiExe
    $stderr = $child.StandardError.ReadToEndAsync()
    try {
        $deadline = [DateTime]::UtcNow.AddSeconds(8)
        do {
            $child.Refresh()
            if ($child.HasExited) { throw "WinForms 提前退出，結束碼 $($child.ExitCode)。" }
            if ($child.MainWindowHandle -ne 0) {
                $root = [Windows.Automation.AutomationElement]::FromHandle($child.MainWindowHandle)
                if ($root.Current.ProcessId -eq $child.Id -and $root.Current.Name -eq 'GameTrainer — 本機 TestGame') {
                    return [pscustomobject]@{ Process = $child; Root = $root; Stderr = $stderr }
                }
            }
            Start-Sleep -Milliseconds 50
        } while ([DateTime]::UtcNow -lt $deadline)
        throw '未找到本輪啟動的 GameTrainer WinForms 視窗。'
    } catch {
        Close-TargetSelector $child
        throw
    }
}

function Get-GameControl($window, [string]$name, $controlType = $null) {
    $condition = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, $name)
    if ($null -ne $controlType) {
        $typeCondition = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty, $controlType)
        $condition = [Windows.Automation.AndCondition]::new($condition, $typeCondition)
    }
    $control = $window.Root.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
    if ($null -eq $control) { throw "找不到視窗控制項 '$name'。" }
    $control
}

function Get-GamePattern($control, $pattern) {
    $result = $null
    if (-not $control.TryGetCurrentPattern($pattern, [ref]$result)) {
        $available = @($control.GetSupportedPatterns() | ForEach-Object ProgrammaticName) -join ', '
        throw "控制項 '$($control.Current.Name)' 不支援 $($pattern.ProgrammaticName)。可用模式: $available"
    }
    $result
}

function Wait-GameText($window, [string]$name, [string]$pattern) {
    $control = Get-GameControl $window $name
    $value = Get-GamePattern $control ([Windows.Automation.ValuePattern]::Pattern)
    $deadline = [DateTime]::UtcNow.AddSeconds(6)
    do {
        $actual = $value.Current.Value
        if ($actual -match $pattern) { return }
        Start-Sleep -Milliseconds 45
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "視窗的 '$name' 預期 '$pattern'，實際 '$actual'。"
}

function Wait-GameEnabled($window, [string]$name, [bool]$expected, $controlType = $null) {
    $control = Get-GameControl $window $name $controlType
    $deadline = [DateTime]::UtcNow.AddSeconds(6)
    do {
        if ($control.Current.IsEnabled -eq $expected) { return }
        Start-Sleep -Milliseconds 45
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "視窗的 '$name' 啟用狀態應為 $expected。"
}

function Invoke-GameButton($window, [string]$name) {
    Wait-GameEnabled $window $name $true
    $control = Get-GameControl $window $name
    (Get-GamePattern $control ([Windows.Automation.InvokePattern]::Pattern)).Invoke()
}

function Set-GameText($window, [string]$name, [string]$value) {
    $edit = [Windows.Automation.ControlType]::Edit
    Wait-GameEnabled $window $name $true $edit
    $control = Get-GameControl $window $name $edit
    (Get-GamePattern $control ([Windows.Automation.ValuePattern]::Pattern)).SetValue($value)
}

function Select-GameTarget($window, $fixture) {
    $targetList = Get-GameControl $window '本機目標清單'
    $targetPid = $fixture.Process.Id
    $deadline = [DateTime]::UtcNow.AddSeconds(6)
    do {
        $items = $targetList.FindAll([Windows.Automation.TreeScope]::Children, [Windows.Automation.Condition]::TrueCondition)
        foreach ($item in $items) {
            if ($item.Current.Name -match "^PID $targetPid ") {
                (Get-GamePattern $item ([Windows.Automation.SelectionItemPattern]::Pattern)).Select()
                Wait-GameText $window '目前選取' "^目前選取 PID $targetPid$"
                return
            }
        }
        Start-Sleep -Milliseconds 45
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "WinForms 未列出本機 TestGame PID $targetPid。"
}

function Assert-GameRows($window, [string[]]$expected) {
    $list = Get-GameControl $window '候選清單'
    $children = $list.FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.Condition]::TrueCondition)
    $actual = @($children | ForEach-Object { $_.Current.Name } | Where-Object { $_ })
    $rowIds = @([regex]::Matches(($actual -join ' '), '(?<![\w-])(coins|decoy-100|decoy-99)(?![\w-])') |
        ForEach-Object Value | Sort-Object -Unique)
    if (Compare-Object -ReferenceObject $expected -DifferenceObject $rowIds) {
        throw "候選列應為 $($expected -join ', ')，實際: $($actual -join ' | ')"
    }
}

function Complete-GameWindow($window) {
    if (-not $window.Process.CloseMainWindow() -or -not $window.Process.WaitForExit(6000)) {
        throw '本輪 WinForms 缺少正常關閉的結束碼。'
    }
    [pscustomobject]@{
        ExitCode = $window.Process.ExitCode
        Stdout = ''
        Stderr = $window.Stderr.GetAwaiter().GetResult().Trim()
    }
}

function Test-V10Search($window, $game) {
    Select-GameTarget $window $game
    Set-GameText $window '搜尋值' '100'
    Invoke-GameButton $window '初次搜尋'
    Wait-GameText $window '候選筆數' '^候選 2 筆$'
    Assert-GameRows $window @('coins', 'decoy-100')
    Wait-GameEnabled $window '預覽修改' $false
    Invoke-GameSpend $game 'spend' 99 100
    Set-GameText $window '搜尋值' '99'
    Invoke-GameButton $window '再次搜尋'
    Wait-GameText $window '候選筆數' '^候選 1 筆$'
    Assert-GameRows $window @('coins')
    Wait-GameText $window '已確認金幣' '^已確認金幣 99$'
    Set-GameText $window '修改值' '4321'
    Invoke-GameButton $window '預覽修改'
    Wait-GameText $window '修改預覽' '99 → 4321'
    Wait-GameText $window '回讀結果' '^回讀 —$'
    Invoke-GameButton $window '確認修改'
    Wait-GameText $window '回讀結果' '^回讀 4321$'
    $null = Read-InteractiveOutput $game.Process '金幣修改並回讀: 99 -> 4321'
}

function Test-V10State($window, $first, $second) {
    Select-GameTarget $window $second
    Set-GameText $window '搜尋值' '100'
    Invoke-GameButton $window '初次搜尋'
    Wait-GameText $window '候選筆數' '^候選 2 筆$'
    Invoke-GameButton $window '再次搜尋'
    Wait-GameText $window '操作狀態' '候選仍有多筆'
    Wait-GameEnabled $window '預覽修改' $false
    Set-GameText $window '搜尋值' '42'
    Invoke-GameButton $window '再次搜尋'
    Wait-GameText $window '候選筆數' '^候選 0 筆$'
    Wait-GameEnabled $window '再次搜尋' $false
    Wait-GameEnabled $window '預覽修改' $false
    Invoke-GameButton $window '清除搜尋'
    Wait-GameText $window '操作狀態' '已清除搜尋'
    Set-GameText $window '搜尋值' '100'
    Invoke-GameButton $window '初次搜尋'
    Wait-GameText $window '候選筆數' '^候選 2 筆$'
    Invoke-GameSpend $second 'spend' 99 100
    Set-GameText $window '搜尋值' '99'
    Invoke-GameButton $window '再次搜尋'
    Wait-GameText $window '已確認金幣' '^已確認金幣 99$'
    Set-GameText $window '修改值' '5555'
    Invoke-GameButton $window '預覽修改'
    Wait-GameText $window '修改預覽' '99 → 5555'
    Invoke-GameButton $window '取消修改'
    Wait-GameText $window '修改預覽' '^無待確認修改$'
    Wait-GameEnabled $window '確認修改' $false
    Invoke-GameButton $window '重新定位金幣'
    Wait-GameText $window '已確認金幣' '^已確認金幣 99$'
    Invoke-GameButton $window '預覽修改'
    Wait-GameText $window '修改預覽' '99 → 5555'
    Select-GameTarget $window $first
    Wait-GameText $window '候選筆數' '^候選 0 筆$'
    Wait-GameText $window '修改預覽' '^無待確認修改$'
    Wait-GameEnabled $window '確認修改' $false
    Select-GameTarget $window $second
    Invoke-GameButton $window '重新定位金幣'
    Wait-GameText $window '已確認金幣' '^已確認金幣 99$'
    Invoke-GameButton $window '預覽修改'
    Wait-GameText $window '修改預覽' '99 → 5555'
    $result = Complete-InteractiveFixture $second.Process $second.Stderr
    if ($result.ExitCode -ne 0 -or $result.Stderr) { throw '狀態案例的 TestGame 未正常退出。' }
    Wait-GameText $window '操作狀態' '已失效'
    Wait-GameText $window '目前選取' '^目前未選取目標$'
    Wait-GameText $window '修改預覽' '^無待確認修改$'
    Wait-GameEnabled $window '確認修改' $false
    Wait-GameEnabled $window '重新整理' $true
}

function Test-V10Freeze($window, $first) {
    Select-GameTarget $window $first
    Set-GameText $window '搜尋值' '4321'
    Invoke-GameButton $window '初次搜尋'
    Wait-GameText $window '候選筆數' '^候選 1 筆$'
    Invoke-GameButton $window '再次搜尋'
    Wait-GameText $window '已確認金幣' '^已確認金幣 4321$'
    Set-GameText $window '鎖定值' '120'
    Invoke-GameButton $window '鎖定金幣'
    Wait-GameText $window '鎖定狀態' '^已鎖定 120$'
    Invoke-GameSpend $first 'spend' 120 100
    Invoke-GameButton $window '停止鎖定'
    Wait-GameText $window '鎖定狀態' '^未鎖定$'
    Invoke-GameSpend $first 'spend' 119 100

    Set-GameText $window '搜尋值' '119'
    Invoke-GameButton $window '初次搜尋'
    Wait-GameText $window '操作狀態' '第一次搜尋 119'
    Invoke-GameButton $window '再次搜尋'
    Wait-GameText $window '已確認金幣' '^已確認金幣 119$'
    Set-GameText $window '鎖定值' '130'
    Invoke-GameButton $window '鎖定金幣'
    Wait-GameText $window '鎖定狀態' '^已鎖定 130$'
    $result = Complete-GameWindow $window
    Invoke-GameSpend $first 'spend' 129 100
    $gameExit = Complete-InteractiveFixture $first.Process $first.Stderr
    if ($gameExit.ExitCode -ne 0 -or $gameExit.Stderr) { throw '鎖定案例的 TestGame 未正常退出。' }
    $result
}

function Invoke-V10WinFormsChecks {
    Add-Type -AssemblyName UIAutomationTypes
    Add-Type -AssemblyName UIAutomationClient
    $first = Start-ScanGame
    $second = Start-ScanGame
    $window = Start-GameWindow
    try {
        Wait-GameText $window '操作狀態' '從左側清單選取'
        Test-V10Search $window $first
        Test-V10State $window $first $second
        $result = Test-V10Freeze $window $first
        Add-Check 'V10-GUI-SEARCH' '在 WinForms 搜尋、修改及回讀' $result 0 '^$' '^$' $true '實際視窗初搜 100 得兩筆，TestGame 花費後次搜 99 只顯示 coins，確認後兩端回讀 4321。'
        Add-Check 'V10-GUI-STATE' '驗收候選、取消、切換與目標退出' $result 0 '^$' '^$' $true '多筆及零筆停用預覽。清除後可重搜，取消、切換與退出均清除待確認修改。'
    } finally {
        Close-TargetSelector $window.Process
    }

    $newGame = Start-ScanGame @('--alternate-layout')
    $newWindow = Start-GameWindow
    try {
        Wait-GameText $newWindow '操作狀態' '從左側清單選取'
        Select-GameTarget $newWindow $newGame
        Wait-GameText $newWindow '鎖定狀態' '^未鎖定$'
        Wait-GameText $newWindow '修改預覽' '^無待確認修改$'
        Invoke-GameButton $newWindow '重新定位金幣'
        Wait-GameText $newWindow '已確認金幣' '^已確認金幣 100$'
        Set-GameText $newWindow '修改值' '9876'
        Invoke-GameButton $newWindow '預覽修改'
        Wait-GameText $newWindow '修改預覽' '100 → 9876'
        Invoke-GameButton $newWindow '確認修改'
        Wait-GameText $newWindow '回讀結果' '^回讀 9876$'
        $null = Read-InteractiveOutput $newGame.Process '金幣修改並回讀: 100 -> 9876'
        $newResult = Complete-GameWindow $newWindow
        $exit = Complete-InteractiveFixture $newGame.Process $newGame.Stderr
        if ($exit.ExitCode -ne 0 -or $exit.Stderr) { throw '重新定位案例的 TestGame 未正常退出。' }
        $recovered = $result.ExitCode -eq 0 -and -not $result.Stderr -and $first.Address -ne $newGame.Address
        Add-Check 'V10-GUI-RECOVERY' '從 WinForms 停止鎖定並重啟重新定位' $newResult 0 '^$' '^$' $recovered '鎖定 120，按停止後可降為 119。鎖定 130 後關閉視窗仍可降為 129。重啟後測試位址不同，重新定位並確認後兩端回讀 9876。'
    } finally {
        Close-TargetSelector $newWindow.Process
    }
}
