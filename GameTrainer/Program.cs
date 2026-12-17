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
    private const string TestGameExecutable = "TestGame.exe";
    private const uint ProcessSignaled = 0;
    internal const uint ProcessNotSignaled = 0x00000102;

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        if (!OperatingSystem.IsWindows())
        {
            return Fail("此範例只支援 Windows。");
        }

        if (args is ["--targets"])
        {
            string? testGamePath = GetExpectedTestGamePath();
            return testGamePath is null
                ? Fail("無法確認本專案的 TestGame 路徑。請從方案建置輸出執行兩個程式。")
                : TestGameTargets.Run(testGamePath);
        }

        if (args.Length != 2 || !int.TryParse(args[0], out int processId) || processId <= 0)
        {
            return Fail("用法: dotnet run --project .\\GameTrainer\\GameTrainer.csproj -- <PID> <金幣位址>");
        }

        if (!TryParseAddress(args[1], out nint coinAddress))
        {
            return Fail("金幣位址格式錯誤。請使用 TestGame 顯示的十六進位位址，例如 0x1A2B3C4D。");
        }

        string? expectedImagePath = GetExpectedTestGamePath();

        if (expectedImagePath is null)
        {
            return Fail("無法確認本專案的 TestGame 路徑。請從方案建置輸出執行兩個程式。");
        }

        using SafeProcessHandle processHandle = NativeMethods.OpenProcess(
            ProcessAccessRights.VirtualMemoryOperation |
            ProcessAccessRights.VirtualMemoryRead |
            ProcessAccessRights.VirtualMemoryWrite |
            ProcessAccessRights.QueryLimitedInformation |
            ProcessAccessRights.Synchronize,
            inheritHandle: false,
            processId);

        if (processHandle.IsInvalid)
        {
            return FailWin32("無法開啟 TestGame 程序");
        }

        uint processState = NativeMethods.WaitForSingleObject(processHandle, 0);

        if (processState == ProcessSignaled)
        {
            return FailExitedProcess();
        }

        if (processState != ProcessNotSignaled)
        {
            return FailWin32("無法確認目標程序是否仍在執行");
        }

        // Check the same handle used for memory access so the PID cannot change targets afterward.
        string? imagePath = NativeMethods.GetProcessImagePath(processHandle);
        if (imagePath is null)
        {
            return FailProcessOperation(processHandle, "無法確認目標程序的執行檔路徑");
        }

        if (!string.Equals(imagePath, expectedImagePath, StringComparison.Ordinal))
        {
            return Fail("目標不是本專案的 TestGame。請使用對應建置輸出中的 TestGame.exe 所顯示的 PID。");
        }

        byte[] buffer = new byte[IntegerSize];

        if (!NativeMethods.ReadProcessMemory(
                processHandle,
                coinAddress,
                buffer,
                (nuint)buffer.Length,
                out nuint bytesRead) || bytesRead != (nuint)buffer.Length)
        {
            return FailProcessOperation(processHandle, "讀取金幣失敗");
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

    internal static string? GetExpectedTestGamePath(string projectName = "GameTrainer", string? testGameFramework = null)
    {
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        DirectoryInfo? parent = output.Parent;
        DirectoryInfo? bin = parent?.Parent;

        if (parent is null || bin is null || bin.Name != "bin")
        {
            return null;
        }

        // The SDK's isolated artifacts layout puts both project outputs under the same bin directory.
        if (parent.Name == projectName)
        {
            return Path.Combine(bin.FullName, "TestGame", output.Name, TestGameExecutable);
        }

        // Default SDK layout: GameTrainer/bin/<configuration>/<framework>.
        DirectoryInfo? trainerProject = bin.Parent;

        if (trainerProject?.Name != projectName || trainerProject.Parent is not DirectoryInfo solution)
        {
            return null;
        }

        return Path.Combine(solution.FullName, "TestGame", "bin", parent.Name, testGameFramework ?? output.Name, TestGameExecutable);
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

    private static int FailProcessOperation(SafeProcessHandle processHandle, string message)
    {
        // The process may have exited since the initial check. Save the original error before probing again.
        int errorCode = Marshal.GetLastWin32Error();
        return NativeMethods.WaitForSingleObject(processHandle, 0) == ProcessSignaled
            ? FailExitedProcess()
            : FailWin32(message, errorCode);
    }

    private static int FailExitedProcess()
    {
        return Fail("目標程序已結束。請重新啟動本專案的 TestGame，並使用新顯示的 PID 與金幣位址。");
    }

    private static int FailWin32(string message, int? errorCode = null)
    {
        var error = new Win32Exception(errorCode ?? Marshal.GetLastWin32Error());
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
    VirtualMemoryWrite = 0x0020,
    QueryLimitedInformation = 0x1000,
    Synchronize = 0x00100000
}

internal static class NativeMethods
{
    internal static string? GetProcessImagePath(SafeProcessHandle process)
    {
        const uint Win32PathFormat = 0;
        const int ImagePathCapacity = 32768;
        var path = new StringBuilder(ImagePathCapacity);
        uint length = (uint)path.Capacity;
        return QueryFullProcessImageName(process, Win32PathFormat, path, ref length) ? path.ToString() : null;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern SafeProcessHandle OpenProcess(
        ProcessAccessRights desiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandle,
        int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern uint WaitForSingleObject(SafeProcessHandle handle, uint milliseconds);

    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(
        SafeProcessHandle process,
        uint flags,
        [Out] StringBuilder executablePath,
        ref uint pathLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetProcessTimes(
        SafeProcessHandle process,
        out System.Runtime.InteropServices.ComTypes.FILETIME creationTime,
        out System.Runtime.InteropServices.ComTypes.FILETIME exitTime,
        out System.Runtime.InteropServices.ComTypes.FILETIME kernelTime,
        out System.Runtime.InteropServices.ComTypes.FILETIME userTime);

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
