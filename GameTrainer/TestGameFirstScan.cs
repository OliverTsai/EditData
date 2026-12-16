using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace GameTrainer;

internal static class TestGameFirstScan
{
    internal readonly record struct Field(string Id, string Name, int Value);

    internal static async Task<Field[]> FindAsync(int processId, Guid instanceId, int value)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        using var pipe = new NamedPipeClientStream(".", $"GameTrainer.TestGame.{instanceId:N}", PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Anonymous);
        await pipe.ConnectAsync(timeout.Token);
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint serverPid) || serverPid != processId)
        {
            throw new IOException("TestGame 欄位來源與選取的 PID 不符。");
        }

        var snapshot = new byte[3 * sizeof(int)];
        await pipe.ReadExactlyAsync(snapshot, timeout.Token);
        await pipe.WriteAsync(new byte[] { 1 }, timeout.Token);

        Field[] fields =
        [
            new("coins", "金幣", BinaryPrimitives.ReadInt32LittleEndian(snapshot)),
            new("decoy-100", "干擾欄位 A", BinaryPrimitives.ReadInt32LittleEndian(snapshot.AsSpan(sizeof(int)))),
            new("decoy-99", "干擾欄位 B", BinaryPrimitives.ReadInt32LittleEndian(snapshot.AsSpan(2 * sizeof(int)))),
        ];
        return fields.Where(field => field.Value == value).ToArray();
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverProcessId);
}
