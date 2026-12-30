using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ZeroAura.UI.Shared.Controls;

public sealed partial class AuraFloatingDockWindow
{
    [DllImport("advapi32.dll")]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll")]
    private static extern bool GetTokenInformation(IntPtr token, int infoClass, out int info, int length, out int returned);

    /// <summary>True for a process that runs as administrator, or one too protected to ask.</summary>
    public static bool IsElevatedProcess(uint processId)
    {
        IntPtr process = OpenProcess(0x1000 /* query limited */, false, processId);
        if (process == IntPtr.Zero) return true;
        IntPtr token = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(process, 0x0008 /* query */, out token)) return true;
            return GetTokenInformation(token, 20 /* TokenElevation */, out int elevated, sizeof(int), out _) && elevated != 0;
        }
        finally
        {
            if (token != IntPtr.Zero) CloseHandle(token);
            CloseHandle(process);
        }
    }

    /// <summary>Windows drops a close request sent to an administrator app by one that is not.</summary>
    private static bool RefusesClose(IntPtr hwnd)
    {
        using var self = Process.GetCurrentProcess();
        GetWindowThreadProcessId(hwnd, out uint processId);
        return !IsElevatedProcess((uint)self.Id) && IsElevatedProcess(processId);
    }
}
