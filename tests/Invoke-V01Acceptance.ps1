#requires -Version 7.0
[CmdletBinding()]
param([switch]$IncludeV02, [switch]$IncludeV03, [switch]$IncludeV04, [switch]$IncludeV05, [switch]$IncludeV06, [switch]$IncludeV10)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8

$caseCounts = [ordered]@{
    'V01-BUILD'       = 1
    'V01-E2E'         = 1
    'V01-ARGS'        = 2
    'V01-PID'         = 3
    'V01-ADDR-FORMAT' = 3
    'V01-ADDR-PREFIX' = 2
    'V01-PROCESS'     = 2
    'V01-READ'        = 1
    'V01-CLEANUP'     = 2
    'V01-SCOPE'       = 4
}
if ($IncludeV02 -or $IncludeV03 -or $IncludeV04 -or $IncludeV05 -or $IncludeV06 -or $IncludeV10) {
    $caseCounts['V02-COPY-COMMAND'] = 1
    $caseCounts['V02-TARGET-SELECT'] = 1
    $caseCounts['V02-TARGET-INVALID'] = 1
    . (Join-Path $PSScriptRoot 'V02TargetChecks.ps1')
}
if ($IncludeV03 -or $IncludeV04 -or $IncludeV05 -or $IncludeV06 -or $IncludeV10) {
    $caseCounts['V03-FIRST-MATCH'] = 1
    $caseCounts['V03-FIRST-EMPTY'] = 1
    . (Join-Path $PSScriptRoot 'V03FirstScanChecks.ps1')
}
if ($IncludeV04 -or $IncludeV05 -or $IncludeV06 -or $IncludeV10) {
    $caseCounts['V04-NEXT-NARROW'] = 1
    $caseCounts['V04-NEXT-AMBIGUOUS'] = 1
    . (Join-Path $PSScriptRoot 'V04NextScanChecks.ps1')
}
if ($IncludeV05 -or $IncludeV06 -or $IncludeV10) {
    $caseCounts['V05-FREEZE-STOP'] = 1
    $caseCounts['V05-FREEZE-CLEANUP'] = 1
    . (Join-Path $PSScriptRoot 'V05FreezeChecks.ps1')
}
if ($IncludeV06 -or $IncludeV10) {
    $caseCounts['V06-POINTER-RELOCATE'] = 1
    $caseCounts['V06-POINTER-INVALID'] = 1
    . (Join-Path $PSScriptRoot 'V06LocationChecks.ps1')
}
if ($IncludeV10) {
    $caseCounts['V10-GUI-SEARCH'] = 1
    $caseCounts['V10-GUI-STATE'] = 1
    $caseCounts['V10-GUI-RECOVERY'] = 1
    . (Join-Path $PSScriptRoot 'V10WinFormsChecks.ps1')
}
$results = @{}
foreach ($caseId in $caseCounts.Keys) {
    $results[$caseId] = [Collections.Generic.List[object]]::new()
}
$ownedGames = [Collections.Generic.List[Diagnostics.Process]]::new()
$cleanupErrors = [Collections.Generic.List[string]]::new()
$repoRoot = Split-Path -Parent $PSScriptRoot

function Copy-ProjectInputs([string]$source, [string]$destination) {
    [void][IO.Directory]::CreateDirectory($destination)
    foreach ($item in Get-ChildItem -LiteralPath $source -Force) {
        if ($item.PSIsContainer -and $item.Name -in @('bin', 'obj')) {
            continue
        }
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "專案輸入包含重新解析點 $($item.FullName)"
        }
        if ($item.PSIsContainer) {
            Copy-ProjectInputs $item.FullName (Join-Path $destination $item.Name)
        } else {
            Copy-Item -LiteralPath $item.FullName -Destination $destination
        }
    }
}

function Invoke-CapturedProcess([string]$executable, [string[]]$arguments, [int]$timeoutMs = 10000) {
    $start = [Diagnostics.ProcessStartInfo]::new($executable)
    $start.WorkingDirectory = $workRoot
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.StandardOutputEncoding = [Text.Encoding]::UTF8
    $start.StandardErrorEncoding = [Text.Encoding]::UTF8
    foreach ($argument in $arguments) {
        $start.ArgumentList.Add($argument)
    }
    $child = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $child.StandardOutput.ReadToEndAsync()
        $stderr = $child.StandardError.ReadToEndAsync()
        if (-not $child.WaitForExit($timeoutMs)) {
            $child.Kill($true)
            throw "執行逾時 $executable"
        }
        [pscustomobject]@{
            ExitCode = $child.ExitCode
            Stdout   = $stdout.GetAwaiter().GetResult().Trim()
            Stderr   = $stderr.GetAwaiter().GetResult().Trim()
        }
    } finally {
        $child.Dispose()
    }
}

function Read-GameOutput([string]$path, [string]$pattern) {
    $deadline = [DateTime]::UtcNow.AddSeconds(5)
    do {
        $log = [string](Get-Content -Raw -Encoding utf8 -LiteralPath $path)
        if ($log -match $pattern) {
            break
        }
        Start-Sleep -Milliseconds 50
    } while ([DateTime]::UtcNow -lt $deadline)
    $log
}

function Start-LocalTestGame([string]$executable, [string]$label) {
    $stdoutPath = Join-Path $workRoot "$label.stdout.txt"
    $stderrPath = Join-Path $workRoot "$label.stderr.txt"
    $settings = @{
        FilePath               = $executable
        WorkingDirectory       = $workRoot
        WindowStyle            = 'Hidden'
        RedirectStandardOutput = $stdoutPath
        RedirectStandardError  = $stderrPath
        PassThru               = $true
    }
    $game = Start-Process @settings
    $ownedGames.Add($game)
    $handle = $game.SafeHandle
    $log = Read-GameOutput $stdoutPath '金幣初始值: 100'
    $reportedPid = [regex]::Match($log, '(?m)^PID:[ \t]+([0-9]+)')
    $address = [regex]::Match($log, '(?m)^金幣位址:[ \t]+(0x[0-9A-F]+)')
    if ($game.HasExited -or $handle.IsInvalid -or -not $reportedPid.Success -or
        [int]$reportedPid.Groups[1].Value -ne $game.Id -or -not $address.Success -or
        $log -notmatch '金幣初始值: 100') {
        throw "自建 TestGame 啟動或識別失敗 $label"
    }
    [pscustomobject]@{ Process = $game; Address = $address.Groups[1].Value; StdoutPath = $stdoutPath }
}

function Stop-LocalTestGameWithCtrlC([Diagnostics.Process]$game) {
    if (-not $ownedGames.Contains($game) -or $game.HasExited) {
        throw '只有本次啟動且仍執行的 TestGame 可接收 Ctrl+C。'
    }

    # Use a separate helper so Ctrl+C never reaches the regression runner.
    $helper = '$targetProcessId = ' + $game.Id + [Environment]::NewLine + @'
$ErrorActionPreference = 'Stop'
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class FixtureConsole
{
    [DllImport("kernel32.dll")] public static extern bool FreeConsole();
    [DllImport("kernel32.dll")] public static extern bool AttachConsole(uint processId);
    [DllImport("kernel32.dll")] public static extern uint GetConsoleProcessList([Out] uint[] processIds, uint count);
    [DllImport("kernel32.dll")] public static extern bool SetConsoleCtrlHandler(IntPtr handler, bool add);
    [DllImport("kernel32.dll")] public static extern bool GenerateConsoleCtrlEvent(uint eventType, uint processGroup);
}
"@
[void][FixtureConsole]::FreeConsole()
if (-not [FixtureConsole]::AttachConsole($targetProcessId)) { exit 2 }
try {
    $consolePids = [uint[]]::new(4)
    $count = [FixtureConsole]::GetConsoleProcessList($consolePids, $consolePids.Length)
    if ($count -ne 2 -or $targetProcessId -notin $consolePids -or $PID -notin $consolePids) { exit 3 }
    if (-not [FixtureConsole]::SetConsoleCtrlHandler([IntPtr]::Zero, $true)) { exit 4 }
    if (-not [FixtureConsole]::GenerateConsoleCtrlEvent(0, 0)) { exit 5 }
} finally {
    [void][FixtureConsole]::FreeConsole()
}
'@
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($helper))
    $signal = Invoke-CapturedProcess (Join-Path $PSHOME 'pwsh.exe') @('-NoProfile', '-NonInteractive', '-EncodedCommand', $encoded)
    if ($signal.ExitCode -ne 0) {
        throw "私有主控台 Ctrl+C 傳送失敗，結束碼 $($signal.ExitCode) $($signal.Stderr)"
    }
    if (-not $game.WaitForExit(5000)) {
        throw 'TestGame 未在 Ctrl+C 後結束。'
    }
}

function Copy-AppOutput([string]$executable, [string]$label) {
    $destination = Join-Path $workRoot $label
    [void][IO.Directory]::CreateDirectory($destination)
    Get-ChildItem -LiteralPath (Split-Path -Parent $executable) -File |
        Copy-Item -Destination $destination
    Join-Path $destination ([IO.Path]::GetFileName($executable))
}

function Invoke-Trainer([string[]]$arguments, [string]$executable = $trainerExe) {
    try {
        Invoke-CapturedProcess $executable $arguments
    } catch {
        [pscustomobject]@{ ExitCode = $null; Stdout = ''; Stderr = $_.Exception.Message }
    }
}

function Add-Check($caseId, $label, $run, $expected, $stdoutPattern = '^$', $stderrPattern = '^$', $observed = $true, $detail = '') {
    $results[$caseId].Add([pscustomobject]@{
        Label    = $label
        Expected = $expected
        Actual   = $run.ExitCode
        Passed   = ($null -ne $run.ExitCode -and $run.ExitCode -eq $expected -and
                    $run.Stdout -match $stdoutPattern -and $run.Stderr -match $stderrPattern -and $observed)
        Output   = (@($run.Stdout, $run.Stderr, $detail) -join ' ').Trim()
    })
}

$workRoot = $null
$runError = ''
try {
    if (-not $IsWindows) {
        throw '此驗收須在 Windows 執行。'
    }

    $tempParent = (Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName
    $separator = [IO.Path]::DirectorySeparatorChar
    $repoPrefix = [IO.Path]::TrimEndingDirectorySeparator($repoRoot) + $separator
    $tempPrefix = [IO.Path]::TrimEndingDirectorySeparator($tempParent) + $separator
    if ($tempPrefix.StartsWith($repoPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw '請將系統暫存目錄設在儲存庫外。'
    }
    $workName = 'GameTrainer-V01-' + [guid]::NewGuid().ToString('N')
    $workRoot = (New-Item -ItemType Directory -Path (Join-Path $tempParent $workName)).FullName
    $dotnet = Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue |
        Select-Object -First 1 -ExpandProperty Source
    if (-not $dotnet) {
        throw '找不到 dotnet。請安裝 .NET SDK 10，並確認 dotnet 在 PATH 中。'
    }
    Copy-Item -LiteralPath (Join-Path $repoRoot 'GameTrainer.sln') -Destination $workRoot
    foreach ($project in @('GameTrainer', 'TestGame', 'GameTrainer.WinForms')) {
        Copy-ProjectInputs (Join-Path $repoRoot $project) (Join-Path $workRoot $project)
    }

    $build = Invoke-CapturedProcess $dotnet @('build', '.\GameTrainer.sln') 60000
    $trainerExe = Join-Path $workRoot 'GameTrainer\bin\Debug\net10.0\GameTrainer.exe'
    $testGameExe = Join-Path $workRoot 'TestGame\bin\Debug\net10.0\TestGame.exe'
    $guiExe = Join-Path $workRoot 'GameTrainer.WinForms\bin\Debug\net10.0-windows\GameTrainer.WinForms.exe'
    $hasOutputs = (Test-Path -LiteralPath $trainerExe -PathType Leaf) -and
                  (Test-Path -LiteralPath $testGameExe -PathType Leaf) -and
                  (Test-Path -LiteralPath $guiExe -PathType Leaf)
    Add-Check 'V01-BUILD' '暫存工作樹的預設方案建置' $build 0 '(?s).*' '(?s).*' $hasOutputs
    if (-not $results['V01-BUILD'][0].Passed) {
        throw '建置未產生本輪方案的執行檔，無法進行執行驗收。'
    }

    $game = Start-LocalTestGame $testGameExe 'approved'
    $gamePid = [string]$game.Process.Id
    $gameArgs = @($gamePid, $game.Address)

    Add-Check 'V01-ARGS' '不帶引數' (Invoke-Trainer @()) 1 '^$' '^用法:'
    Add-Check 'V01-ARGS' '只帶 PID' (Invoke-Trainer @($gamePid)) 1 '^$' '^用法:'
    foreach ($invalidPid in @('0', '-1', 'abc')) {
        Add-Check 'V01-PID' "PID $invalidPid" (Invoke-Trainer @($invalidPid, $game.Address)) 1 '^$' '^用法:'
    }
    foreach ($invalidAddress in @('', 'xyz', '0x0')) {
        Add-Check 'V01-ADDR-FORMAT' "位址 '$invalidAddress'" (Invoke-Trainer @($gamePid, $invalidAddress)) 1 '^$' '^金幣位址格式錯誤'
    }

    $missingPid = [int]::MaxValue
    if (Get-Process -Id $missingPid -ErrorAction SilentlyContinue) {
        $noResult = [pscustomobject]@{ ExitCode = $null; Stdout = ''; Stderr = '該 PID 存在，未傳給修改器。' }
        Add-Check 'V01-PROCESS' '不存在的 PID' $noResult 1
    } else {
        Add-Check 'V01-PROCESS' '不存在的 PID' (Invoke-Trainer @([string]$missingPid, $game.Address)) 1 '^$' '^無法開啟 TestGame 程序（[0-9]+: .+）$'
    }

    $badRead = Invoke-Trainer @($gamePid, '0x1')
    Add-Check 'V01-READ' '執行中的 TestGame 與不可讀位址' $badRead 1 '^$' '^讀取金幣失敗（[0-9]+: .+）$' (-not $game.Process.HasExited)

    $normal = Invoke-Trainer $gameArgs
    $changePattern = '偵測到金幣變更: 100 -> 9999'
    $gameLog = Read-GameOutput $game.StdoutPath $changePattern
    $change = [regex]::Match($gameLog, $changePattern)
    $detail = if ($change.Success) { $change.Value } else { 'TestGame 未回報預期的金幣變更。' }
    $normalOutput = '(?s)^目前金幣: 100\s+修改完成: 100 -> 9999$'
    Add-Check 'V01-E2E' '本專案 TestGame 正常讀寫' $normal 0 $normalOutput '^$' $change.Success $detail
    Add-Check 'V01-ADDR-PREFIX' '使用 0x 前綴' $normal 0 $normalOutput
    Add-Check 'V01-ADDR-PREFIX' '同一位址省略 0x' (Invoke-Trainer @($gamePid, $game.Address.Substring(2))) 0 '(?s)^目前金幣: 9999\s+修改完成: 9999 -> 9999$'
    Add-Check 'V01-SCOPE' '允許對應建置的 TestGame' $normal 0 $normalOutput '^$' $change.Success $detail

    $otherExe = Copy-AppOutput $testGameExe 'different-testgame-path'
    $otherGame = Start-LocalTestGame $otherExe 'different-path'
    $wrongTarget = Invoke-Trainer @([string]$otherGame.Process.Id, $otherGame.Address)
    Start-Sleep -Milliseconds 350
    $unchanged = (Get-Content -Raw -Encoding utf8 -LiteralPath $otherGame.StdoutPath) -notmatch '偵測到金幣變更'
    $detail = if ($unchanged) { '複本未回報任何金幣變更。' } else { '複本意外回報金幣變更。' }
    Add-Check 'V01-SCOPE' '拒絕同名但不同路徑' $wrongTarget 1 '^$' '^目標不是本專案的 TestGame' $unchanged $detail
    $wrongTargetUnreadable = Invoke-Trainer @([string]$otherGame.Process.Id, '0x1')
    Add-Check 'V01-SCOPE' '路徑不符的拒絕優先於位址讀取錯誤' $wrongTargetUnreadable 1 '^$' '^目標不是本專案的 TestGame'

    $otherTrainer = Copy-AppOutput $trainerExe 'unknown-trainer-layout'
    Add-Check 'V01-SCOPE' '無法確認預期輸出路徑時拒絕' (Invoke-Trainer $gameArgs $otherTrainer) 1 '^$' '^無法確認本專案的 TestGame 路徑'

    Stop-LocalTestGameWithCtrlC $otherGame.Process

    # Keep the owned Process handle until both stale-input checks have completed.
    Stop-LocalTestGameWithCtrlC $game.Process
    $testGameExit = [pscustomobject]@{ ExitCode = $game.Process.ExitCode; Stdout = ''; Stderr = '' }
    Add-Check 'V01-CLEANUP' 'Ctrl+C 正常結束' $testGameExit 0
    $stale = Invoke-Trainer $gameArgs
    Add-Check 'V01-PROCESS' '已退出的 TestGame，保留原程序控制代碼' $stale 1 '^$' '^目標程序已結束'
    Add-Check 'V01-CLEANUP' '舊 PID 和位址遭拒' $stale 1 '^$' '^目標程序已結束'

    if ($IncludeV02 -or $IncludeV03 -or $IncludeV04 -or $IncludeV05 -or $IncludeV06 -or $IncludeV10) {
        Invoke-V02TargetChecks
    }
    if ($IncludeV03 -or $IncludeV04 -or $IncludeV05 -or $IncludeV06 -or $IncludeV10) {
        Invoke-V03FirstScanChecks
    }
    if ($IncludeV04 -or $IncludeV05 -or $IncludeV06 -or $IncludeV10) {
        Invoke-V04NextScanChecks
    }
    if ($IncludeV05 -or $IncludeV06 -or $IncludeV10) {
        Invoke-V05FreezeChecks
    }
    if ($IncludeV06 -or $IncludeV10) {
        Invoke-V06LocationChecks
    }
    if ($IncludeV10) {
        Invoke-V10WinFormsChecks
    }
} catch {
    $runError = $_.Exception.Message
    if ($results['V01-BUILD'].Count -eq 0) {
        $failed = [pscustomobject]@{ ExitCode = $null; Stdout = ''; Stderr = $runError }
        Add-Check 'V01-BUILD' '準備或啟動建置' $failed 0
    }
} finally {
    foreach ($gameProcess in $ownedGames) {
        try {
            if (-not $gameProcess.HasExited) {
                $gameProcess.Kill()
                if (-not $gameProcess.WaitForExit(5000)) {
                    throw '本次啟動的 TestGame 未結束。'
                }
            }
        } catch {
            $cleanupErrors.Add($_.Exception.Message)
        } finally {
            $gameProcess.Dispose()
        }
    }

    if ($workRoot) {
        try {
            $directory = Get-Item -LiteralPath $workRoot
            if ($directory.Parent.FullName -ne [IO.Path]::TrimEndingDirectorySeparator($tempParent) -or
                $directory.Name -ne $workName -or ($directory.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                throw '暫存工作樹位置驗證失敗，保留檔案供檢查。'
            }
            Remove-Item -LiteralPath $directory.FullName -Recurse -Force
        } catch {
            $cleanupErrors.Add($_.Exception.Message)
        }
    }
}

$passCount = 0
foreach ($caseId in $caseCounts.Keys) {
    $caseResults = $results[$caseId]
    $casePassed = $caseResults.Count -eq $caseCounts[$caseId] -and $caseResults.Passed -notcontains $false
    if ($casePassed) {
        $passCount++
    }
    $status = if ($casePassed) { '通過' } elseif ($caseResults.Count -eq 0) { '受阻' } else { '失敗' }
    Write-Output "$caseId $status"
    foreach ($check in $caseResults) {
        $checkStatus = if ($check.Passed) { '通過' } else { '失敗' }
        $actual = if ($null -eq $check.Actual) { '未取得' } else { $check.Actual }
        $output = $check.Output -replace '\s+', ' '
        Write-Output "  $($check.Label) | $checkStatus | 結束碼 $actual（預期 $($check.Expected)）| $output"
    }
    if ($caseResults.Count -lt $caseCounts[$caseId]) {
        Write-Output '  部分或全部子案例未執行。'
    }
}

if ($runError) {
    Write-Output "執行中止 $runError"
}
foreach ($problem in $cleanupErrors) {
    Write-Output "清理失敗 $problem"
}
$suiteLabel = if ($IncludeV10) {
    'v0.1 至 v1.0 驗收結果'
} elseif ($IncludeV06) {
    'v0.1 至 v0.6 驗收結果'
} elseif ($IncludeV05) {
    'v0.1 至 v0.5 驗收結果'
} elseif ($IncludeV04) {
    'v0.1 至 v0.4 驗收結果'
} elseif ($IncludeV03) {
    'v0.1 至 v0.3 驗收結果'
} elseif ($IncludeV02) {
    'v0.1 / v0.2 驗收結果'
} else {
    'v0.1 回歸結果'
}
Write-Output "$suiteLabel $passCount/$($caseCounts.Count) 通過"
if ($passCount -ne $caseCounts.Count -or $runError -or $cleanupErrors.Count) {
    exit 1
}
exit 0
