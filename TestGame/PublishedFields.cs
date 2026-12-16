using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.InteropServices;

namespace TestGame;

internal sealed partial class PublishedFields
{
    private const byte Coins = 1;
    private const byte DecoyA = 2;
    private const byte DecoyB = 4;
    private const byte ChangeCoins = 8;
    private const int OtherDecoy = 99;
    private readonly nint coinAddress;
    private readonly object gate = new();
    private int decoyA = 100;
    private int? frozenCoins;

    internal PublishedFields(nint coinAddress)
    {
        this.coinAddress = coinAddress;
    }

    internal void Spend(bool includeDecoy)
    {
        lock (gate)
        {
            int coins = Marshal.ReadInt32(coinAddress);
            if (frozenCoins is null && coins > 0)
            {
                Marshal.WriteInt32(coinAddress, --coins);
            }
            if (includeDecoy && decoyA > 0)
            {
                decoyA--;
            }
            Console.WriteLine($"測試欄位: 金幣 {coins} | 干擾欄位 A {decoyA} | 干擾欄位 B {OtherDecoy}");
        }
    }

    internal async Task ServeAsync(Guid instanceId, CancellationToken stopping)
    {
        try
        {
            using var pipe = new NamedPipeServerStream($"GameTrainer.TestGame.v4.{instanceId:N}", PipeDirection.InOut,
                maxNumberOfServerInstances: 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            var header = new byte[1];
            var request = new byte[2 * sizeof(int)];
            var response = new byte[3 * sizeof(int)];
            while (!stopping.IsCancellationRequested)
            {
                await pipe.WaitForConnectionAsync(stopping);
                using var exchange = CancellationTokenSource.CreateLinkedTokenSource(stopping);
                exchange.CancelAfter(TimeSpan.FromSeconds(2));
                try
                {
                    await pipe.ReadExactlyAsync(header, exchange.Token);
                    byte operation = header[0];
                    if (operation == ChangeCoins)
                    {
                        await pipe.ReadExactlyAsync(request, exchange.Token);
                        stopping.ThrowIfCancellationRequested();
                        UpdateCoins(request, response);
                        await pipe.WriteAsync(response.AsMemory(0, 1 + sizeof(int)), exchange.Token);
                    }
                    else if (operation is > 0 and <= (Coins | DecoyA | DecoyB))
                    {
                        ReadFields(operation, response);
                        await pipe.WriteAsync(response, exchange.Token);
                    }
                    else
                    {
                        continue;
                    }

                    // Keep the connection open until the reader consumes the snapshot.
                    await pipe.ReadExactlyAsync(header, exchange.Token);
                }
                catch (IOException)
                {
                    // A disconnected reader does not change TestGame's data or stop later searches.
                }
                catch (OperationCanceledException) when (exchange.IsCancellationRequested)
                {
                    // Bound the time an idle reader can hold the connection.
                }
                finally
                {
                    pipe.Disconnect();
                }
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("無法提供本機 TestGame 的搜尋欄位。");
        }
    }

    private void ReadFields(byte fields, byte[] response)
    {
        // The fixed slots are coins, decoy A, and decoy B. Unrequested slots are empty.
        Array.Clear(response);
        lock (gate)
        {
            if ((fields & Coins) != 0)
            {
                BinaryPrimitives.WriteInt32LittleEndian(response, Marshal.ReadInt32(coinAddress));
            }
            if ((fields & DecoyA) != 0)
            {
                BinaryPrimitives.WriteInt32LittleEndian(response.AsSpan(sizeof(int)), decoyA);
            }
            if ((fields & DecoyB) != 0)
            {
                BinaryPrimitives.WriteInt32LittleEndian(response.AsSpan(2 * sizeof(int)), OtherDecoy);
            }
        }
    }

    private void UpdateCoins(byte[] request, byte[] response)
    {
        int expected = BinaryPrimitives.ReadInt32LittleEndian(request);
        int desired = BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(sizeof(int)));
        lock (gate)
        {
            int actual = Marshal.ReadInt32(coinAddress);
            response[0] = 1; // The expected value no longer matches.
            if (frozenCoins is not null)
            {
                response[0] = 3;
            }
            else if (actual == expected)
            {
                Marshal.WriteInt32(coinAddress, desired);
                actual = Marshal.ReadInt32(coinAddress);
                response[0] = actual == desired ? (byte)0 : (byte)2;
                if (response[0] == 0)
                {
                    Console.WriteLine($"金幣修改並回讀: {expected} -> {actual}");
                }
            }
            BinaryPrimitives.WriteInt32LittleEndian(response.AsSpan(1), actual);
        }
    }
}
