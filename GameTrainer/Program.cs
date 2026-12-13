using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace GameTrainer;

internal static class Program
{
    private const int NewCoinValue = 9999;
    private const int IntegerSize = sizeof(int);

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        if (!OperatingSystem.IsWindows())
        {
            return Fail("此範例只支援 Windows。");
        }

        if (args.Length != 2 || !int.TryParse(args[0], out int processId) || processId <= 0)
        {
            return Fail("用法: dotnet run --project .\\GameTrainer\\GameTrainer.csproj -- <PID> <金幣位址>");
        }

        if (!TryParseAddress(args[1], out nint coinAddress))
        {
            return Fail("金幣位址格式錯誤。請使用 TestGame 顯示的十六進位位址，例如 0x1A2B3C4D。");
        }

        using SafeProcessHandle processHandle = NativeMethods.OpenProcess(
            ProcessAccessRights.VirtualMemoryOperation |
            ProcessAccessRights.VirtualMemoryRead |
            ProcessAccessRights.VirtualMemoryWrite,
            inheritHandle: false,
            processId);

        if (processHandle.IsInvalid)
        {
            return FailWin32("無法開啟 TestGame 程序");
        }

        byte[] buffer = new byte[IntegerSize];

        if (!NativeMethods.ReadProcessMemory(
                processHandle,
                coinAddress,
                buffer,
                (nuint)buffer.Length,
                out nuint bytesRead) || bytesRead != (nuint)buffer.Length)
        {
            return FailWin32("讀取金幣失敗");
        }

        int originalValue = BitConverter.ToInt32(buffer);
        Console.WriteLine($"目前金幣: {originalValue}");

        byte[] newValueBuffer = BitConverter.GetBytes(NewCoinValue);

        if (!NativeMethods.WriteProcessMemory(
                processHandle,
                coinAddress,
                newValueBuffer,
                (nuint)newValueBuffer.Length,
                out nuint bytesWritten) || bytesWritten != (nuint)newValueBuffer.Length)
        {
            return FailWin32("寫入金幣失敗");
        }

        Array.Clear(buffer);

        if (!NativeMethods.ReadProcessMemory(
                processHandle,
                coinAddress,
                buffer,
                (nuint)buffer.Length,
                out bytesRead) || bytesRead != (nuint)buffer.Length)
        {
            return FailWin32("寫入後驗證失敗");
        }

        int verifiedValue = BitConverter.ToInt32(buffer);

        if (verifiedValue != NewCoinValue)
        {
            return Fail($"驗證失敗：預期 {NewCoinValue}，實際讀到 {verifiedValue}。");
        }

        Console.WriteLine($"修改完成: {originalValue} -> {verifiedValue}");
        return 0;
    }

    private static bool TryParseAddress(string text, out nint address)
    {
        string valueText = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? text[2..]
            : text;

        if (!ulong.TryParse(valueText, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong value) ||
            value == 0 ||
            (IntPtr.Size == sizeof(int) && value > uint.MaxValue) ||
            (IntPtr.Size == sizeof(long) && value > long.MaxValue))
        {
            address = 0;
            return false;
        }

        address = new IntPtr((long)value);
        return true;
    }

    private static int FailWin32(string message)
    {
        var error = new Win32Exception(Marshal.GetLastWin32Error());
        return Fail($"{message}（{error.NativeErrorCode}: {error.Message}）");
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }
}

[Flags]
internal enum ProcessAccessRights : uint
{
    VirtualMemoryOperation = 0x0008,
    VirtualMemoryRead = 0x0010,
    VirtualMemoryWrite = 0x0020
}

internal static class NativeMethods
{
    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern SafeProcessHandle OpenProcess(
        ProcessAccessRights desiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandle,
        int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool ReadProcessMemory(
        SafeProcessHandle process,
        nint baseAddress,
        [Out] byte[] buffer,
        nuint size,
        out nuint numberOfBytesRead);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool WriteProcessMemory(
        SafeProcessHandle process,
        nint baseAddress,
        byte[] buffer,
        nuint size,
        out nuint numberOfBytesWritten);
}
