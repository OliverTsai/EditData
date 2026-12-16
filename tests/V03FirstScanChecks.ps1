function Invoke-V03FirstScanChecks {
    $game = Start-LocalTestGame $testGameExe 'v03-first-scan'
    $gamePid = $game.Process.Id
    $selector = Start-TargetSelector
    try {
        $stderr = $selector.StandardError.ReadToEndAsync()
        $null = Read-TargetScreen $selector
        $unselected = Send-TargetInput $selector 'scan 100'
        $selected = Send-TargetInput $selector "$gamePid"
        $firstScreen = Send-TargetInput $selector 'scan 100'
        $empty = Send-TargetInput $selector 'scan 42'
        $blank = Send-TargetInput $selector 'scan '
        $tooLarge = Send-TargetInput $selector 'scan 2147483648'
        $tooSmall = Send-TargetInput $selector 'scan -2147483649'
        $minimum = Send-TargetInput $selector 'scan -2147483648'
        $repeated = Send-TargetInput $selector 'scan 100'
        $other = Send-TargetInput $selector 'scan 99'
        $gameLog = Get-Content -Raw -Encoding utf8 -LiteralPath $game.StdoutPath
        $coinWasUnchanged = $gameLog -notmatch '偵測到金幣變更'
        $rows = '(?m)^  [^|\r\n]+ \| .+ \| 值 -?\d+\r?$'
        $matchesPassed = $selected -match "目前選取: PID $gamePid " -and
            $firstScreen -match '第一次搜尋 100：2 筆符合。' -and
            $firstScreen -match '(?m)^  coins \| 金幣 \| 值 100\r?$' -and
            $firstScreen -match '(?m)^  decoy-100 \| 干擾欄位 A \| 值 100\r?$' -and
            [regex]::Matches($firstScreen, $rows).Count -eq 2 -and
            $other -match '第一次搜尋 99：1 筆符合。' -and
            $other -match '(?m)^  decoy-99 \| 干擾欄位 B \| 值 99\r?$' -and
            $coinWasUnchanged

        Stop-LocalTestGameWithCtrlC $game.Process
        $exited = Send-TargetInput $selector 'scan 100'
        $expectedError = '搜尋值無效。請輸入 Int32'
        $emptyPassed = $empty -match '第一次搜尋 42：0 筆符合。' -and
            $minimum -match '第一次搜尋 -2147483648：0 筆符合。' -and
            $blank -match $expectedError -and $tooLarge -match $expectedError -and $tooSmall -match $expectedError -and
            $unselected -match '請先選取本機 TestGame' -and $exited -match '原選取的 TestGame 已失效' -and
            $exited -match '請先選取本機 TestGame' -and $exited -match '目前選取: 無' -and $game.Process.ExitCode -eq 0 -and
            (@($empty, $blank, $tooLarge, $tooSmall, $minimum, $unselected, $exited) -join [Environment]::NewLine) -notmatch $rows -and
            $firstScreen -ceq $repeated -and $coinWasUnchanged

        $result = Complete-InteractiveFixture $selector $stderr
        $matchDetail = if ($matchesPassed) { '100 恰好符合金幣與干擾欄位 A。99 只符合干擾欄位 B，金幣未變更。' } else { "$selected $firstScreen $other" }
        $emptyDetail = if ($emptyPassed) { '零筆、空白、Int32 邊界、未選取及退出後搜尋均符合預期，未顯示舊候選。' } else {
            "$empty $blank $tooLarge $tooSmall $minimum $unselected $exited $repeated"
        }
        Add-Check 'V03-FIRST-MATCH' '比對本機 TestGame 的 Int32 欄位' $result 0 '^$' '^$' $matchesPassed $matchDetail
        Add-Check 'V03-FIRST-EMPTY' '驗證零筆、無效輸入與失效選取' $result 0 '^$' '^$' $emptyPassed $emptyDetail
    } finally {
        Close-TargetSelector $selector
    }
}
