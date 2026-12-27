using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace ZeroAura.UI.Shared.Helpers;

/// <summary>
/// Safe Windows 11 power actions that respect Modern Standby (S0ix / AoAc).
/// Calling SetSuspendState(false, ...) on Modern Standby machines often triggers hibernation or
/// full shutdown; checking GetPwrCapabilities first routes S0ix systems to Lock + SC_MONITORPOWER(2),
/// matching the native Windows 11 Start Menu Sleep path.
/// </summary>
public static class SafeSystemPower
{
    private const uint WmSysCommand = 0x0112;
    private const int ScMonitorPower = 0xF170;
    private const int MonitorOff = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerCapabilities
    {
        [MarshalAs(UnmanagedType.U1)] public bool PowerButtonPresent;
        [MarshalAs(UnmanagedType.U1)] public bool SleepButtonPresent;
        [MarshalAs(UnmanagedType.U1)] public bool LidPresent;
        [MarshalAs(UnmanagedType.U1)] public bool SystemS1;
        [MarshalAs(UnmanagedType.U1)] public bool SystemS2;
        [MarshalAs(UnmanagedType.U1)] public bool SystemS3;
        [MarshalAs(UnmanagedType.U1)] public bool SystemS4;
        [MarshalAs(UnmanagedType.U1)] public bool SystemS5;
        [MarshalAs(UnmanagedType.U1)] public bool HiberFilePresent;
        [MarshalAs(UnmanagedType.U1)] public bool FullWake;
        [MarshalAs(UnmanagedType.U1)] public bool VideoDimPresent;
        [MarshalAs(UnmanagedType.U1)] public bool ApmPresent;
        [MarshalAs(UnmanagedType.U1)] public bool UpsPresent;
        [MarshalAs(UnmanagedType.U1)] public bool ThermalControl;
        [MarshalAs(UnmanagedType.U1)] public bool ProcessorThrottle;
        public byte ProcessorMinThrottle;
        public byte ProcessorMaxThrottle;
        [MarshalAs(UnmanagedType.U1)] public bool FastSystemS4;
        [MarshalAs(UnmanagedType.U1)] public bool Hiberboot;
        [MarshalAs(UnmanagedType.U1)] public bool WakeAlarmPresent;
        [MarshalAs(UnmanagedType.U1)] public bool AoAc;
        [MarshalAs(UnmanagedType.U1)] public bool DiskSpinDown;
        public byte HiberFileType;
        [MarshalAs(UnmanagedType.U1)] public bool AoAcConnectivitySupported;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)]
        public byte[] spare3;
        [MarshalAs(UnmanagedType.U1)] public bool SystemBatteriesPresent;
        [MarshalAs(UnmanagedType.U1)] public bool BatteriesAreShortTerm;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 12 * 3)]
        public byte[] BatteryScale;
        public uint AcOnLineWake;
        public uint SoftLidWake;
        public uint RtcWake;
        public uint MinDeviceWakeState;
        public uint DefaultLowLatencyWake;
    }

    [DllImport("powrprof.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPwrCapabilities(out SystemPowerCapabilities lpspc);

    [DllImport("powrprof.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetSuspendState(
        [MarshalAs(UnmanagedType.Bool)] bool hibernate,
        [MarshalAs(UnmanagedType.Bool)] bool forceCritical,
        [MarshalAs(UnmanagedType.Bool)] bool disableWakeEvent);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LockWorkStation();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SendNotifyMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    public static bool ShouldUseModernStandbySleep(bool aoAc, bool systemS3) => aoAc || !systemS3;

    public static void Sleep()
    {
        try
        {
            bool useModernStandby = true;
            if (GetPwrCapabilities(out var caps))
            {
                useModernStandby = ShouldUseModernStandbySleep(caps.AoAc, caps.SystemS3);
            }

            if (useModernStandby)
            {
                // Exact Windows 11 Modern Standby (S0ix) path: lock session, then power off displays.
                try { LockWorkStation(); } catch { }
                SendNotifyMessageW(new IntPtr(0xFFFF), WmSysCommand, new IntPtr(ScMonitorPower), new IntPtr(MonitorOff));
            }
            else
            {
                SetSuspendState(hibernate: false, forceCritical: false, disableWakeEvent: false);
            }
        }
        catch { }
    }

    public static void Lock()
    {
        try { LockWorkStation(); } catch { }
    }

    public static void Restart() => RunShutdown("/r /t 0");

    public static void ShutDown() => RunShutdown("/s /t 0");

    private static void RunShutdown(string args)
    {
        try
        {
            string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "shutdown.exe");
            Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true });
        }
        catch { }
    }
}
