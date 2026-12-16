function Read-InteractiveOutput([Diagnostics.Process]$child, [string]$lastLine) {
    $lines = [Collections.Generic.List[string]]::new()
    $deadline = [DateTime]::UtcNow.AddSeconds(5)
    do {
        $read = $child.StandardOutput.ReadLineAsync()
        $remaining = [Math]::Max(1, ($deadline - [DateTime]::UtcNow).TotalMilliseconds)
        if (-not $read.Wait([int]$remaining)) {
            break
        }
        $line = $read.GetAwaiter().GetResult()
        if ($null -eq $line) {
            break
        }
        if ($line -ceq $lastLine) {
            return ($lines -join [Environment]::NewLine)
        }
        $lines.Add($line)
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "未收到預期主控台訊息 '$lastLine'。$($lines -join ' ')"
}

function Read-TargetScreen([Diagnostics.Process]$selector) {
    Read-InteractiveOutput $selector '輸入 PID 選取，r 重新整理，q 離開。'
}

function Send-TargetInput([Diagnostics.Process]$selector, [string]$inputLine) {
    $selector.StandardInput.WriteLine($inputLine)
    $selector.StandardInput.Flush()
    Read-TargetScreen $selector
}

function Start-InteractiveFixture([string]$executable, [string[]]$arguments = @()) {
    $start = [Diagnostics.ProcessStartInfo]::new($executable)
    $start.WorkingDirectory = $workRoot
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.StandardOutputEncoding = [Text.Encoding]::UTF8
    $start.StandardErrorEncoding = [Text.Encoding]::UTF8
    foreach ($argument in $arguments) {
        $start.ArgumentList.Add($argument)
    }
    [Diagnostics.Process]::Start($start)
}

function Start-TargetSelector {
    Start-InteractiveFixture $trainerExe @('--targets')
}

function Complete-InteractiveFixture([Diagnostics.Process]$child, $stderr) {
    $child.StandardInput.WriteLine('q')
    $child.StandardInput.Close()
    if (-not $child.WaitForExit(5000)) {
        throw '測試程序未在 q 後結束。'
    }
    [pscustomobject]@{
        ExitCode = $child.ExitCode
        Stdout   = ''
        Stderr   = $stderr.GetAwaiter().GetResult().Trim()
    }
}

function Close-TargetSelector([Diagnostics.Process]$selector) {
    try {
        if (-not $selector.HasExited) {
            $selector.Kill()
            [void]$selector.WaitForExit(5000)
        }
    } finally {
        $selector.Dispose()
    }
}

function Invoke-V02TargetChecks {
    $firstGame = Start-LocalTestGame $testGameExe 'v02-first'
    $secondGame = Start-LocalTestGame $testGameExe 'v02-second'
    $copy = Copy-AppOutput $testGameExe 'v02-wrong-location'
    $wrongGame = Start-LocalTestGame $copy 'v02-wrong'
    $firstPid = $firstGame.Process.Id
    $secondPid = $secondGame.Process.Id
    $wrongPid = $wrongGame.Process.Id

    $selector = Start-TargetSelector
    try {
        $stderr = $selector.StandardError.ReadToEndAsync()
        $initial = Read-TargetScreen $selector
        $listed = Send-TargetInput $selector 'r'
        $firstListing = [regex]::Match($listed, "(?m)^PID: $firstPid \| 執行個體: ([a-f0-9]{32})\r?$")
        $secondListing = [regex]::Match($listed, "(?m)^PID: $secondPid \| 執行個體: ([a-f0-9]{32})\r?$")
        $selectedSecond = Send-TargetInput $selector "$secondPid"
        $selectedFirst = Send-TargetInput $selector "$firstPid"
        Start-Sleep -Milliseconds 250
        $noWrite = foreach ($fixture in @($firstGame, $secondGame, $wrongGame)) {
            (Get-Content -Raw -Encoding utf8 -LiteralPath $fixture.StdoutPath) -notmatch '偵測到金幣變更'
        }
        $selectionPassed = $initial -match '目前選取: 無' -and $firstListing.Success -and $secondListing.Success -and
            $firstListing.Groups[1].Value -cne $secondListing.Groups[1].Value -and
            $selectedSecond.Contains("目前選取: PID $secondPid | 執行個體: $($secondListing.Groups[1].Value)") -and
            $selectedFirst.Contains("目前選取: PID $firstPid | 執行個體: $($firstListing.Groups[1].Value)") -and
            $noWrite -notcontains $false

        $rejectedCopy = Send-TargetInput $selector "$wrongPid"
        $reselected = Send-TargetInput $selector "$secondPid"
        Stop-LocalTestGameWithCtrlC $secondGame.Process
        $afterExit = Send-TargetInput $selector 'r'
        $rejectedOld = Send-TargetInput $selector "$secondPid"
        $invalidPassed = $listed -notmatch "(?m)^PID: $wrongPid " -and
            $rejectedCopy -match '無法選取該 PID' -and $rejectedCopy -match '目前選取: 無' -and
            $reselected -match "目前選取: PID $secondPid " -and $secondGame.Process.ExitCode -eq 0 -and
            $afterExit -match '原選取的 TestGame 已失效' -and $afterExit -match '目前選取: 無' -and
            $afterExit -notmatch "(?m)^PID: $secondPid " -and $afterExit -match "(?m)^PID: $firstPid " -and
            $rejectedOld -match '無法選取該 PID'

        $selectionResult = Complete-InteractiveFixture $selector $stderr
        $selectionDetail = if ($selectionPassed) { '兩個登記可區分，選取及切換未改值。' } else { $listed + ' ' + $selectedSecond + ' ' + $selectedFirst }
        $invalidDetail = if ($invalidPassed) { '異路徑複本與舊 PID 均遭拒，刷新清除已退出的選取。' } else { $rejectedCopy + ' ' + $afterExit + ' ' + $rejectedOld }
        Add-Check 'V02-TARGET-SELECT' '列出兩個自建目標並切換選取' $selectionResult 0 '^$' '^$' $selectionPassed $selectionDetail
        Add-Check 'V02-TARGET-INVALID' '拒絕異路徑及已退出目標' $selectionResult 0 '^$' '^$' $invalidPassed $invalidDetail
    } finally {
        Close-TargetSelector $selector
    }

    $banner = Read-GameOutput $firstGame.StdoutPath '(?m)^按 Ctrl\+C 結束。'
    $commands = @($banner -split '\r?\n' | Where-Object { $_ -cmatch '^dotnet run ' })
    $expected = 'dotnet run --project .\GameTrainer\GameTrainer.csproj -- {0} {1}' -f $firstPid, $firstGame.Address
    if ($commands.Count -eq 1 -and $commands[0] -ceq $expected -and -not $firstGame.Process.HasExited) {
        # Only execute the exact command for the TestGame instance owned by this test.
        $command = '[Console]::OutputEncoding = [Text.Encoding]::UTF8; ' + $commands[0]
        $run = Invoke-CapturedProcess (Join-Path $PSHOME 'pwsh.exe') @('-NoProfile', '-NonInteractive', '-Command', $command) 30000
        $change = Read-GameOutput $firstGame.StdoutPath '偵測到金幣變更: 100 -> 9999'
        $gameChanged = $change -match '偵測到金幣變更: 100 -> 9999'
        Add-Check 'V02-COPY-COMMAND' '執行 TestGame 印出的原樣命令' $run 0 '(?s)^目前金幣: 100\s+修改完成: 100 -> 9999$' '^$' $gameChanged '依當次 PID 與位址驗證。'
    } else {
        $noCommand = [pscustomobject]@{ ExitCode = $null; Stdout = ''; Stderr = '測試命令與當次 TestGame 不符，未執行。' }
        Add-Check 'V02-COPY-COMMAND' '執行 TestGame 印出的原樣命令' $noCommand 0
    }

    Stop-LocalTestGameWithCtrlC $firstGame.Process
    Stop-LocalTestGameWithCtrlC $wrongGame.Process
}
