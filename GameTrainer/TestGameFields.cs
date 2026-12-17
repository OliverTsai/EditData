using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace GameTrainer;

internal sealed class TestGameFields(int processId, Guid instanceId)
{
    private const int PublicationSize = 16;

    [Flags]
    internal enum Fields : byte
    {
        Coins = 1,
        DecoyA = 2,
        DecoyB = 4,
        All = Coins | DecoyA | DecoyB,
    }

    internal enum WriteStatus : byte { Changed, Stale, ReadbackMismatch, Frozen, Unavailable }
    internal readonly record struct Field(Fields Key, string Id, string Name, int Value);
    internal readonly record struct CoinLocation(Guid Publication, int Value);

    internal async Task<Field[]> ReadAsync(Fields fields)
    {
        byte[] snapshot = await ExchangeAsync([(byte)fields], 1 + 3 * sizeof(int));
        Fields available = fields & (Fields)snapshot[0];
        var result = new List<Field>(3);
        AddField(Fields.Coins, 0, "coins", "金幣");
        AddField(Fields.DecoyA, 1, "decoy-100", "干擾欄位 A");
        AddField(Fields.DecoyB, 2, "decoy-99", "干擾欄位 B");
        return result.ToArray();

        void AddField(Fields key, int slot, string id, string name)
        {
            if ((available & key) != 0)
            {
                result.Add(new Field(key, id, name, BinaryPrimitives.ReadInt32LittleEndian(snapshot.AsSpan(1 + slot * sizeof(int)))));
            }
        }
    }

    internal async Task<CoinLocation?> LocateAsync(string fieldId)
    {
        const byte LocateField = 9;
        int length = Encoding.UTF8.GetByteCount(fieldId);
        if (length is 0 or > 32)
        {
            return null;
        }

        var request = new byte[2 + length];
        request[0] = LocateField;
        request[1] = (byte)length;
        Encoding.UTF8.GetBytes(fieldId, request.AsSpan(2));
        byte[] response = await ExchangeAsync(request, 1 + PublicationSize + sizeof(int));
        if (response[0] != 0)
        {
            return null;
        }
        var publication = new Guid(response.AsSpan(1, PublicationSize));
        return publication == Guid.Empty ? null :
            new CoinLocation(publication, BinaryPrimitives.ReadInt32LittleEndian(response.AsSpan(1 + PublicationSize)));
    }

    internal async Task<(WriteStatus Status, int Value)> WriteCoinsAsync(int expected, int desired, Guid? publication)
    {
        const byte ChangeCoins = 8;
        const byte ChangeLocatedCoins = 10;
        int valueOffset = publication.HasValue ? 1 + PublicationSize : 1;
        var request = new byte[valueOffset + 2 * sizeof(int)];
        request[0] = ChangeCoins;
        if (publication is Guid location)
        {
            request[0] = ChangeLocatedCoins;
            location.TryWriteBytes(request.AsSpan(1, PublicationSize));
        }
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(valueOffset), expected);
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(valueOffset + sizeof(int)), desired);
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
        using NamedPipeClientStream pipe = await ConnectAsync($"GameTrainer.TestGame.v6.{instanceId:N}", timeout.Token);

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
