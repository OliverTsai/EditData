using System.Globalization;
using Microsoft.Win32.SafeHandles;

namespace GameTrainer;

internal static class TestGameTargets
{
    internal sealed record Target(int ProcessId, long CreationTime, Guid InstanceId)
    {
        public override string ToString() => $"PID {ProcessId}  ·  {InstanceId:N}";
    }
    private sealed record Selection(Target Target, TestGameScanSession Scan);

    internal static int Run(string testGamePath)
    {
        Selection? selection = null;

        try
        {
            Target[] targets = GetTargets(testGamePath);

            while (true)
            {
                Console.WriteLine("=== 本機 TestGame 目標 ===");
                if (targets.Length == 0)
                {
                    Console.WriteLine("沒有可選取的本機 TestGame。");
                }

                foreach (Target target in targets)
                {
                    Console.WriteLine($"PID: {target.ProcessId} | 執行個體: {target.InstanceId:N}");
                }

                Console.WriteLine(selection is null
                    ? "目前選取: 無"
                    : $"目前選取: PID {selection.Target.ProcessId} | 執行個體: {selection.Target.InstanceId:N}");
                Console.WriteLine("輸入 scan <Int32> 對目前選取的 TestGame 執行第一次搜尋。");
                Console.WriteLine("輸入 next <Int32> 篩選候選，set <Int32> 準備修改，confirm 確認，cancel 取消。");
                Console.WriteLine(selection?.Scan.FrozenValue is int frozen
                    ? $"金幣鎖定: 已啟用（{frozen}）。"
                    : "金幣鎖定: 未啟用。");
                Console.WriteLine("輸入 freeze <Int32> 鎖定已確認的金幣，stop 停止。");
                Console.WriteLine("輸入 locate coins 以欄位識別碼重新定位金幣。");
                Console.WriteLine("輸入 PID 選取，r 重新整理，q 離開。");

                string? input = Console.ReadLine()?.Trim();
                if (input is null || input.Equals("q", StringComparison.OrdinalIgnoreCase))
                {
                    return 0;
                }

                Target[] refreshed = GetTargets(testGamePath);
                if (selection is not null && !refreshed.Contains(selection.Target))
                {
                    selection.Scan.StopFreeze();
                    selection = null;
                    Console.WriteLine("原選取的 TestGame 已失效。");
                }

                string[] command = input.Split([' ', '\t'], 2, StringSplitOptions.RemoveEmptyEntries);
                string? verb = command.FirstOrDefault()?.ToLowerInvariant();
                if (verb is "scan" or "next" or "set" or "confirm" or "cancel" or "freeze" or "stop" or "locate")
                {
                    string value = command.Length == 2 ? command[1] : string.Empty;
                    if (selection is null)
                    {
                        Console.WriteLine("請先選取本機 TestGame，再用 scan 重新初搜。");
                    }
                    else
                    {
                        selection.Scan.Handle(verb, value);
                    }
                }
                else if (!input.Equals("r", StringComparison.OrdinalIgnoreCase))
                {
                    if (int.TryParse(input, NumberStyles.None, CultureInfo.InvariantCulture, out int processId))
                    {
                        // A reused PID must not select a different instance from the one shown.
                        Target? displayed = Array.Find(targets, target => target.ProcessId == processId);
                        if (displayed is null || !refreshed.Contains(displayed))
                        {
                            selection?.Scan.StopFreeze();
                            selection = null;
                            Console.WriteLine("無法選取該 PID。請重新整理並選擇列出的本機 TestGame。");
                        }
                        else if (displayed != selection?.Target)
                        {
                            selection?.Scan.StopFreeze();
                            selection = new Selection(displayed, CreateSession(displayed, testGamePath));
                        }
                    }
                    else
                    {
                        Console.WriteLine("請輸入清單中的 PID 或畫面上的命令。");
                    }
                }

                targets = refreshed;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("無法讀取本機 TestGame 登記。請確認建置輸出目錄可存取。");
            return 1;
        }
        finally
        {
            selection?.Scan.StopFreeze();
        }
    }

    internal static TestGameScanSession CreateSession(Target target, string testGamePath, Action<string>? report = null) =>
        new(new TestGameFields(target.ProcessId, target.InstanceId), () => IsCurrentTestGame(target, testGamePath), report);

    internal static Target[] GetTargets(string testGamePath)
    {
        string directory = Path.Combine(Path.GetDirectoryName(testGamePath)!, ".testgame-sessions");
        var targets = new List<Target>();

        try
        {
            foreach (string file in Directory.EnumerateFiles(directory, "*.session"))
            {
                string[] parts = Path.GetFileNameWithoutExtension(file).Split('-');
                if (parts.Length != 3 ||
                    !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int processId) || processId <= 0 ||
                    !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out long creationTime) || creationTime <= 0 ||
                    !Guid.TryParseExact(parts[2], "N", out Guid instanceId) || instanceId == Guid.Empty)
                {
                    continue;
                }

                var target = new Target(processId, creationTime, instanceId);
                if (IsCurrentTestGame(target, testGamePath))
                {
                    targets.Add(target);
                }
            }
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }

        return targets.GroupBy(target => target.ProcessId)
            .Where(group => group.Count() == 1)
            .Select(group => group.Single())
            .OrderBy(target => target.ProcessId)
            .ToArray();
    }

    internal static bool IsCurrentTestGame(Target target, string testGamePath)
    {
        using SafeProcessHandle handle = NativeMethods.OpenProcess(
            ProcessAccessRights.QueryLimitedInformation | ProcessAccessRights.Synchronize,
            inheritHandle: false, target.ProcessId);
        if (handle.IsInvalid ||
            NativeMethods.WaitForSingleObject(handle, 0) != Program.ProcessNotSignaled ||
            !string.Equals(NativeMethods.GetProcessImagePath(handle), testGamePath, StringComparison.Ordinal) ||
            !NativeMethods.GetProcessTimes(handle, out var creationTime, out _, out _, out _))
        {
            return false;
        }

        long actualCreationTime = ((long)creationTime.dwHighDateTime << 32) | (uint)creationTime.dwLowDateTime;
        return actualCreationTime == target.CreationTime &&
            NativeMethods.WaitForSingleObject(handle, 0) == Program.ProcessNotSignaled;
    }
}
