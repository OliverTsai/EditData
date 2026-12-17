using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace TestGame;

internal static class Program
{
    private const int InitialCoins = 100;

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };

        // The test can choose a different aligned slot on restart to prove relocation.
        const int SlotAlignment = sizeof(long);
        nint storage = Marshal.AllocHGlobal(2 * SlotAlignment);
        nint alignedSlot = (storage + SlotAlignment - 1) & ~(nint)(SlotAlignment - 1);
        nint coinAddress = alignedSlot + (args is ["--alternate-layout"] ? sizeof(int) : 0);
        Task? publishedFields = null;

        try
        {
            Marshal.WriteInt32(coinAddress, InitialCoins);
            var fields = new PublishedFields(coinAddress);
            Guid instanceId = Guid.NewGuid();
            using FileStream? registration = RegisterSession(instanceId);
            if (registration is not null)
            {
                publishedFields = Task.WhenAll(
                    fields.ServeAsync(instanceId, cancellation.Token),
                    fields.ServeFreezeAsync(instanceId, cancellation.Token));
            }

            Console.WriteLine("=== TestGame ===");
            Console.WriteLine($"PID: {Environment.ProcessId}");
            Console.WriteLine($"金幣位址: 0x{coinAddress:X}");
            Console.WriteLine($"金幣初始值: {InitialCoins}");
            Console.WriteLine("請保持此程式執行，並將上面的 PID 與位址交給 GameTrainer。");
            Console.WriteLine($"dotnet run --project .\\GameTrainer\\GameTrainer.csproj -- {Environment.ProcessId} 0x{coinAddress:X}");
            Console.WriteLine("輸入 spend 花一枚金幣，spend-both 同時降低干擾欄位 A，q 離開。");
            Console.WriteLine("輸入 hide-coins 隱藏金幣測試欄位，show-coins 恢復公開。");
            Console.WriteLine("按 Ctrl+C 結束。\n");

            var commands = new ConcurrentQueue<string>();
            _ = Task.Run(() => ReadCommands(commands));
            int previousCoins = InitialCoins;

            while (!cancellation.IsCancellationRequested)
            {
                if (commands.TryDequeue(out string? command))
                {
                    switch (command)
                    {
                        case "q":
                            return 0;
                        case "spend":
                        case "spend-both":
                            fields.Spend(includeDecoy: command == "spend-both");
                            break;
                        case "hide-coins":
                        case "show-coins":
                            fields.SetCoinsPublished(command == "show-coins");
                            break;
                        case "":
                            break;
                        default:
                            Console.WriteLine("請輸入 spend、spend-both、hide-coins、show-coins 或 q。");
                            break;
                    }
                }

                int currentCoins = Marshal.ReadInt32(coinAddress);

                if (currentCoins != previousCoins)
                {
                    Console.WriteLine($"偵測到金幣變更: {previousCoins} -> {currentCoins}");
                    previousCoins = currentCoins;
                }

                Thread.Sleep(100);
            }

            return 0;
        }
        finally
        {
            try
            {
                cancellation.Cancel();
                publishedFields?.GetAwaiter().GetResult();
            }
            finally
            {
                Marshal.FreeHGlobal(storage);
            }
        }
    }

    private static void ReadCommands(ConcurrentQueue<string> commands)
    {
        try
        {
            while (Console.ReadLine() is string input)
            {
                string command = input.Trim().ToLowerInvariant();
                commands.Enqueue(command);
                if (command == "q")
                {
                    break;
                }
            }
        }
        catch (IOException)
        {
            // The game still supports Ctrl+C when console input is unavailable.
        }
    }

    private static FileStream? RegisterSession(Guid instanceId)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            using Process process = Process.GetCurrentProcess();
            long creationTime = process.StartTime.ToFileTimeUtc();
            string directory = Path.Combine(AppContext.BaseDirectory, ".testgame-sessions");
            Directory.CreateDirectory(directory);
            string fileName = FormattableString.Invariant($"{process.Id}-{creationTime}-{instanceId:N}.session");

            // The registration belongs to this invocation and is removed when the handle closes.
            return new FileStream(Path.Combine(directory, fileName), FileMode.CreateNew,
                FileAccess.Write, FileShare.Read, bufferSize: 1, FileOptions.DeleteOnClose);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException
            or System.ComponentModel.Win32Exception)
        {
            Console.Error.WriteLine("無法登記本機 TestGame。仍可使用手動 PID 與位址模式。");
            return null;
        }
    }
}
