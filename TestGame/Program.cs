using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace TestGame;

internal static class Program
{
    private const int InitialCoins = 100;

    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;

        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };

        nint coinAddress = Marshal.AllocHGlobal(sizeof(int));
        Task? publishedFields = null;

        try
        {
            Marshal.WriteInt32(coinAddress, InitialCoins);
            Guid instanceId = Guid.NewGuid();
            using FileStream? registration = RegisterSession(instanceId);
            if (registration is not null)
            {
                publishedFields = PublishedFields.ServeAsync(instanceId, coinAddress, cancellation.Token);
            }

            Console.WriteLine("=== TestGame ===");
            Console.WriteLine($"PID: {Environment.ProcessId}");
            Console.WriteLine($"金幣位址: 0x{coinAddress:X}");
            Console.WriteLine($"金幣初始值: {InitialCoins}");
            Console.WriteLine("請保持此程式執行，並將上面的 PID 與位址交給 GameTrainer。");
            Console.WriteLine($"dotnet run --project .\\GameTrainer\\GameTrainer.csproj -- {Environment.ProcessId} 0x{coinAddress:X}");
            Console.WriteLine("按 Ctrl+C 結束。\n");

            int previousCoins = InitialCoins;

            while (!cancellation.IsCancellationRequested)
            {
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
                Marshal.FreeHGlobal(coinAddress);
            }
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
