using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace GameTrainer;

internal sealed class TestGameFields(int processId, Guid instanceId)
{
    [Flags]
    internal enum Fields : byte
    {
        Coins = 1,
        DecoyA = 2,
        DecoyB = 4,
        All = Coins | DecoyA | DecoyB,
    }

    internal enum WriteStatus : byte { Changed, Stale, ReadbackMismatch, Frozen }
    internal readonly record struct Field(Fields Key, string Id, string Name, int Value);

    internal async Task<Field[]> ReadAsync(Fields fields)
    {
        byte[] snapshot = await ExchangeAsync([(byte)fields], 3 * sizeof(int));
        var result = new List<Field>(3);
        AddField(Fields.Coins, 0, "coins", "金幣");
        AddField(Fields.DecoyA, 1, "decoy-100", "干擾欄位 A");
        AddField(Fields.DecoyB, 2, "decoy-99", "干擾欄位 B");
        return result.ToArray();

        void AddField(Fields key, int slot, string id, string name)
        {
            if ((fields & key) != 0)
            {
                result.Add(new Field(key, id, name, BinaryPrimitives.ReadInt32LittleEndian(snapshot.AsSpan(slot * sizeof(int)))));
            }
        }
    }

    internal async Task<(WriteStatus Status, int Value)> WriteCoinsAsync(int expected, int desired)
    {
        const byte ChangeCoins = 8;
        var request = new byte[1 + 2 * sizeof(int)];
        request[0] = ChangeCoins;
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(1), expected);
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(1 + sizeof(int)), desired);
        byte[] response = await ExchangeAsync(request, 1 + sizeof(int));
        return ((WriteStatus)response[0], BinaryPrimitives.ReadInt32LittleEndian(response.AsSpan(1)));
    }

    internal async Task<(WriteStatus Status, int Value, NamedPipeClientStream? Connection)> StartFreezeAsync(int expected, int desired)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        NamedPipeClientStream pipe = await ConnectAsync($"GameTrainer.TestGame.Freeze.{instanceId:N}", timeout.Token);
        bool transferConnection = false;
        try
        {
            var request = new byte[2 * sizeof(int)];
            BinaryPrimitives.WriteInt32LittleEndian(request, expected);
            BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(sizeof(int)), desired);
            await pipe.WriteAsync(request, timeout.Token);
            var response = new byte[1 + sizeof(int)];
            await pipe.ReadExactlyAsync(response, timeout.Token);
            WriteStatus status = (WriteStatus)response[0];
            int actual = BinaryPrimitives.ReadInt32LittleEndian(response.AsSpan(1));
            if (status == WriteStatus.Changed && actual == desired)
            {
                transferConnection = true;
                return (status, actual, pipe);
            }
            if (status != WriteStatus.Changed)
            {
                await pipe.WriteAsync(new byte[] { 1 }, timeout.Token);
            }
            return (status, actual, null);
        }
        finally
        {
            if (!transferConnection)
            {
                pipe.Dispose();
            }
        }
    }

    internal static async Task StopFreezeAsync(NamedPipeClientStream pipe)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await pipe.WriteAsync(new byte[] { 1 }, timeout.Token);
        var response = new byte[1];
        await pipe.ReadExactlyAsync(response, timeout.Token);
        if (response[0] != 1)
        {
            throw new IOException("TestGame 未確認停止鎖定。");
        }
        await pipe.WriteAsync(new byte[] { 1 }, timeout.Token);
    }

    private async Task<byte[]> ExchangeAsync(byte[] request, int responseLength)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        using NamedPipeClientStream pipe = await ConnectAsync($"GameTrainer.TestGame.v4.{instanceId:N}", timeout.Token);

        var response = new byte[responseLength];
        await pipe.WriteAsync(request, timeout.Token);
        await pipe.ReadExactlyAsync(response, timeout.Token);
        await pipe.WriteAsync(new byte[] { 1 }, timeout.Token);
        return response;
    }

    private async Task<NamedPipeClientStream> ConnectAsync(string name, CancellationToken cancellationToken)
    {
        var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Anonymous);
        try
        {
            await pipe.ConnectAsync(cancellationToken);
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint serverPid) || serverPid != processId)
            {
                throw new IOException("TestGame 欄位來源與選取的 PID 不符。");
            }
            return pipe;
        }
        catch
        {
            pipe.Dispose();
            throw;
        }
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverProcessId);
}
