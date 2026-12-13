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

        try
        {
            Marshal.WriteInt32(coinAddress, InitialCoins);

            Console.WriteLine("=== TestGame ===");
            Console.WriteLine($"PID: {Environment.ProcessId}");
            Console.WriteLine($"金幣位址: 0x{coinAddress:X}");
            Console.WriteLine($"金幣初始值: {InitialCoins}");
            Console.WriteLine("請保持此程式執行，並將上面的 PID 與位址交給 GameTrainer。");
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
            Marshal.FreeHGlobal(coinAddress);
        }
    }
}
