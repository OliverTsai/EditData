using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.InteropServices;

namespace TestGame;

internal static class PublishedFields
{
    internal static async Task ServeAsync(Guid instanceId, nint coinAddress, CancellationToken stopping)
    {
        try
        {
            using var pipe = new NamedPipeServerStream($"GameTrainer.TestGame.{instanceId:N}", PipeDirection.InOut,
                maxNumberOfServerInstances: 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            var fields = new byte[3 * sizeof(int)];
            var receipt = new byte[1];
            while (!stopping.IsCancellationRequested)
            {
                await pipe.WaitForConnectionAsync(stopping);
                using var exchange = CancellationTokenSource.CreateLinkedTokenSource(stopping);
                exchange.CancelAfter(TimeSpan.FromSeconds(2));
                try
                {
                    // The snapshot contains coins, a matching fixture, and a nonmatching fixture, in that order.
                    BinaryPrimitives.WriteInt32LittleEndian(fields, Marshal.ReadInt32(coinAddress));
                    BinaryPrimitives.WriteInt32LittleEndian(fields.AsSpan(sizeof(int)), 100);
                    BinaryPrimitives.WriteInt32LittleEndian(fields.AsSpan(2 * sizeof(int)), 99);
                    await pipe.WriteAsync(fields, exchange.Token);

                    // Keep the connection open until the reader consumes the snapshot.
                    await pipe.ReadExactlyAsync(receipt, exchange.Token);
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
}
