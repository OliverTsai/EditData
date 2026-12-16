using System.Globalization;
using Microsoft.Win32.SafeHandles;

namespace GameTrainer;

internal static class TestGameTargets
{
    private sealed record Target(int ProcessId, long CreationTime, Guid InstanceId);

    internal static int Run(string testGamePath)
    {
        string directory = Path.Combine(Path.GetDirectoryName(testGamePath)!, ".testgame-sessions");
        Target? selected = null;

        try
        {
            Target[] targets = GetTargets(directory, testGamePath);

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

                Console.WriteLine(selected is null
                    ? "目前選取: 無"
                    : $"目前選取: PID {selected.ProcessId} | 執行個體: {selected.InstanceId:N}");
                Console.WriteLine("輸入 PID 選取，r 重新整理，q 離開。");

                string? input = Console.ReadLine()?.Trim();
                if (input is null || input.Equals("q", StringComparison.OrdinalIgnoreCase))
                {
                    return 0;
                }

                Target[] refreshed = GetTargets(directory, testGamePath);
                if (selected is not null && !refreshed.Contains(selected))
                {
                    selected = null;
                    Console.WriteLine("原選取的 TestGame 已失效。");
                }

                if (!input.Equals("r", StringComparison.OrdinalIgnoreCase))
                {
                    if (int.TryParse(input, NumberStyles.None, CultureInfo.InvariantCulture, out int processId))
                    {
                        // A reused PID must not select a different instance from the one shown.
                        Target? displayed = Array.Find(targets, target => target.ProcessId == processId);
                        selected = displayed is not null && refreshed.Contains(displayed) ? displayed : null;
                        if (selected is null)
                        {
                            Console.WriteLine("無法選取該 PID。請重新整理並選擇列出的本機 TestGame。");
                        }
                    }
                    else
                    {
                        Console.WriteLine("請輸入清單中的 PID、r 或 q。");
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
    }

    private static Target[] GetTargets(string directory, string testGamePath)
    {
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

    private static bool IsCurrentTestGame(Target target, string testGamePath)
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
