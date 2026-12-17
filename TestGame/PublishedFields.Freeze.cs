using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.InteropServices;

namespace TestGame;

internal sealed partial class PublishedFields
{
    internal async Task ServeFreezeAsync(Guid instanceId, CancellationToken stopping)
    {
        try
        {
            using var pipe = new NamedPipeServerStream($"GameTrainer.TestGame.Freeze.{instanceId:N}", PipeDirection.InOut,
                maxNumberOfServerInstances: 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            var request = new byte[2 * sizeof(int)];
            var response = new byte[1 + sizeof(int)];
            var signal = new byte[1];
            while (!stopping.IsCancellationRequested)
            {
                await pipe.WaitForConnectionAsync(stopping);
                bool ownsFreeze = false;
                try
                {
                    using var startup = CancellationTokenSource.CreateLinkedTokenSource(stopping);
                    startup.CancelAfter(TimeSpan.FromSeconds(2));
                    await pipe.ReadExactlyAsync(request, startup.Token);
                    startup.Token.ThrowIfCancellationRequested();
                    ownsFreeze = TryFreezeCoins(request, response);
                    if (ownsFreeze)
                    {
                        Console.WriteLine($"TestGame 金幣已鎖定: {BinaryPrimitives.ReadInt32LittleEndian(response.AsSpan(1))}");
                    }
                    await pipe.WriteAsync(response, startup.Token);
                    if (!ownsFreeze)
                    {
                        await pipe.ReadExactlyAsync(signal, startup.Token);
                        continue;
                    }

                    // Keep the freeze active only while its owning connection is open.
                    await pipe.ReadExactlyAsync(signal, stopping);
                    ReleaseFreeze();
                    ownsFreeze = false;

                    using var shutdown = CancellationTokenSource.CreateLinkedTokenSource(stopping);
                    shutdown.CancelAfter(TimeSpan.FromSeconds(2));
                    await pipe.WriteAsync(new byte[] { 1 }, shutdown.Token);
                    await pipe.ReadExactlyAsync(signal, shutdown.Token);
                }
                catch (Exception error) when (error is IOException or OperationCanceledException)
                {
                    // Losing the connection is also a release.
                }
                finally
                {
                    if (ownsFreeze)
                    {
                        ReleaseFreeze();
                    }
                    pipe.Disconnect();
                }
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("無法提供本機 TestGame 的金幣鎖定。");
        }
    }

    private bool TryFreezeCoins(byte[] request, byte[] response)
    {
        int expected = BinaryPrimitives.ReadInt32LittleEndian(request);
        int desired = BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(sizeof(int)));
        lock (gate)
        {
            if (coinPublication is null)
            {
                response[0] = 4;
                BinaryPrimitives.WriteInt32LittleEndian(response.AsSpan(1), 0);
                return false;
            }

            int actual = Marshal.ReadInt32(coinAddress);
            response[0] = 1;
            if (actual == expected)
            {
                Marshal.WriteInt32(coinAddress, desired);
                actual = Marshal.ReadInt32(coinAddress);
                response[0] = actual == desired ? (byte)0 : (byte)2;
                if (response[0] == 0)
                {
                    frozenCoins = desired;
                }
            }
            BinaryPrimitives.WriteInt32LittleEndian(response.AsSpan(1), actual);
            return response[0] == 0;
        }
    }

    private void ReleaseFreeze()
    {
        lock (gate)
        {
            frozenCoins = null;
            Console.WriteLine("TestGame 金幣鎖定已停止。");
        }
    }
}
