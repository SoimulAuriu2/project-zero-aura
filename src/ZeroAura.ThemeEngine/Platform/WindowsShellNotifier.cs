using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;
using ZeroAura.ThemeEngine.Abstractions;
using ZeroAura.ThemeEngine.Services;

namespace ZeroAura.ThemeEngine.Platform;

public sealed class WindowsShellNotifier : IShellNotifier
{
    private const int SpiSetDeskWallpaper = 20;
    private const int SpiSetCursors = 0x0057;
    private const int SpifUpdateIniFile = 0x01;
    private const int SpifSendWinIniChange = 0x02;
    private const uint WmSettingChange = 0x001A;
    private const uint SmtoAbortIfHung = 0x0002;
    private const int ShcneAssocChanged = 0x08000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct RtlOsVersionInfo
    {
        public int OsVersionInfoSize;
        public int MajorVersion;
        public int MinorVersion;
        public int BuildNumber;
        public int PlatformId;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string CsdVersion;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoW(int uAction, int uParam, string lpvParam, int fuWinIni);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoW(int uAction, int uParam, IntPtr lpvParam, int fuWinIni);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeoutW(
        IntPtr hWnd, uint msg, UIntPtr wParam, string lParam, uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public int rcLeft;
        public int rcTop;
        public int rcRight;
        public int rcBottom;
        public IntPtr lParam;
    }

    [DllImport("shell32.dll")]
    private static extern UIntPtr SHAppBarMessage(uint dwMessage, ref AppBarData pData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowExW(IntPtr hwndParent, IntPtr hwndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, [MarshalAs(UnmanagedType.Bool)] bool bRedraw);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SendNotifyMessageW(IntPtr hWnd, uint msg, UIntPtr wParam, string lParam);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFolderCustomSettings
    {
        public uint Size, Mask;
        public IntPtr ViewId, Template;
        public uint TemplateLength;
        public IntPtr TemplateVersion, InfoTip;
        public uint InfoTipLength;
        public IntPtr ClassId;
        public uint Flags;
        [MarshalAs(UnmanagedType.LPWStr)] public string IconFile;
        public uint IconFileLength;
        public int IconIndex;
        public IntPtr Logo;
        public uint LogoLength;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetSetFolderCustomSettings(ref ShFolderCustomSettings settings, string path, uint readWrite);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PathMakeSystemFolderW(string pszPath);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteFileW(string lpFileName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DuplicateTokenEx(
        IntPtr hExistingToken, uint dwDesiredAccess, IntPtr lpTokenAttributes,
        int impersonationLevel, int tokenType, out IntPtr phNewToken);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessWithTokenW(
        IntPtr hToken, int dwLogonFlags, string? lpApplicationName, string lpCommandLine,
        int dwCreationFlags, IntPtr lpEnvironment, string? lpCurrentDirectory,
        ref StartupInfo lpStartupInfo, out ProcessInformation lpProcessInformation);

    [DllImport("ntdll.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int RtlGetVersion(ref RtlOsVersionInfo versionInfo);

    public bool SetDesktopWallpaper(string imagePath)
    {
        try
        {
            return SystemParametersInfoW(SpiSetDeskWallpaper, 0, imagePath, SpifUpdateIniFile | SpifSendWinIniChange);
        }
        catch
        {
            return false;
        }
    }

    public void BroadcastSettingChange(string area)
    {
        try
        {
            SendMessageTimeoutW(new IntPtr(0xFFFF), WmSettingChange, UIntPtr.Zero, area, SmtoAbortIfHung, 2000, out _);
        }
        catch
        {
            // Non-fatal broadcast
        }
    }

    public void DeleteZoneIdentifier(string filePath)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(filePath))
            {
                DeleteFileW(filePath + ":Zone.Identifier");
            }
        }
        catch
        {
            // Non-fatal ADS cleanup
        }
    }

    public void RefreshCursors()
    {
        try
        {
            SystemParametersInfoW(SpiSetCursors, 0, IntPtr.Zero, SpifSendWinIniChange);
        }
        catch
        {
            // Non-fatal cursor refresh
        }
    }

    private const string AutoHideBeforeValue = "TaskbarAutoHideBefore";

    /// <summary>
    /// True turns auto-hide on and remembers the user's own setting. False puts that setting back, and
    /// changes nothing when ZERO AURA never turned auto-hide on.
    /// </summary>
    public void SetTaskbarAutoHide(bool autoHide) => ApplyAutoHide(autoHide);

    /// <summary>What to set (null = leave the taskbar alone) and what to keep remembered.</summary>
    public static (bool? Set, bool? Remember) DecideAutoHide(bool turnOn, bool? remembered, bool isOnNow) =>
        turnOn ? (true, remembered ?? isOnNow) : (remembered, null);

    private static void ApplyAutoHide(bool turnOn)
    {
        try
        {
            const uint AbmGetState = 0x00000004;
            const uint AbmSetState = 0x0000000A;
            const int AbsAutoHide = 0x00000001;
            const int AbsAlwaysOnTop = 0x00000002;
            var abd = new AppBarData
            {
                cbSize = Marshal.SizeOf<AppBarData>(),
                hWnd = FindWindowW("Shell_TrayWnd", null)
            };
            if (abd.hWnd == IntPtr.Zero) return; // Explorer is restarting: no state to read or set.

            // In the registry, so the user's setting survives a crash while the dock is open.
            using var key = Registry.CurrentUser.CreateSubKey(ProjectZeroSyncService.HarmonyRegKey, writable: true);
            bool isOnNow = (SHAppBarMessage(AbmGetState, ref abd).ToUInt32() & AbsAutoHide) != 0;
            var (set, remember) = DecideAutoHide(turnOn, key?.GetValue(AutoHideBeforeValue) is int v ? v != 0 : null, isOnNow);
            if (remember.HasValue) key?.SetValue(AutoHideBeforeValue, remember.Value ? 1 : 0, RegistryValueKind.DWord);
            if (set.HasValue)
            {
                abd.lParam = new IntPtr(set.Value ? (AbsAutoHide | AbsAlwaysOnTop) : AbsAlwaysOnTop);
                SHAppBarMessage(AbmSetState, ref abd);
            }
            if (!remember.HasValue) key?.DeleteValue(AutoHideBeforeValue, throwOnMissingValue: false);
        }
        catch
        {
            // Non-fatal appbar state toggle
        }
    }

    private static void ClipWindowToEmptyRegion(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        IntPtr rgn = CreateRectRgn(0, 0, 0, 0);
        if (rgn == IntPtr.Zero) return;
        // On success the OS takes ownership of the region handle; delete only on failure.
        if (SetWindowRgn(hwnd, rgn, true) == 0)
        {
            DeleteObject(rgn);
        }
    }

    private static volatile bool s_hidByThisProcess;

    /// <summary>
    /// Exit-time restore. Does nothing in a process that never hid the taskbar (second instance, elevated
    /// icon helper), because the main app's dock may still be replacing it.
    /// </summary>
    public static void RestoreNativeTaskbarIfHidden()
    {
        if (s_hidByThisProcess) RestoreNativeTaskbarStatic();
    }

    public void SetNativeTaskbarVisible(bool visible)
    {
        if (visible)
        {
            RestoreNativeTaskbarStatic();
            return;
        }

        s_hidByThisProcess = true;
        try
        {
            const int SwHide = 0;
            const int SwShowNoActivate = 4;

            // Release reserved 48px work area FIRST so maximized apps and desktop icons reclaim the full screen.
            SetTaskbarAutoHide(true);

            IntPtr primary = FindWindowW("Shell_TrayWnd", null);
            if (primary != IntPtr.Zero)
            {
                // Keep Shell_TrayWnd clipped to a 0x0 region and alive (SW_SHOWNOACTIVATE) so Win+B wakes
                // the real Windows 11 tray overflow flyout with ZERO white taskbar flash.
                ClipWindowToEmptyRegion(primary);
                ShowWindow(primary, SwShowNoActivate);
            }

            IntPtr sec = IntPtr.Zero;
            while ((sec = FindWindowExW(IntPtr.Zero, sec, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
            {
                ClipWindowToEmptyRegion(sec);
                ShowWindow(sec, SwHide);
            }
        }
        catch
        {
            // Non-fatal visibility toggle
        }
    }

    /// <summary>
    /// Allocation-minimal, exception-safe restoration of the native Windows taskbar(s).
    /// Always clears any 0x0 clip region FIRST before restoring the user's auto-hide setting and visibility.
    /// </summary>
    public static void RestoreNativeTaskbarStatic()
    {
        try
        {
            const int SwShowNoActivate = 4;
            const int SwShow = 5;
            const uint SwpNoSize = 0x0001;
            const uint SwpNoMove = 0x0002;
            const uint SwpNoActivate = 0x0010;
            const uint SwpShowWindow = 0x0040;
            IntPtr hwndTopmost = new(-1);

            IntPtr primary = FindWindowW("Shell_TrayWnd", null);
            if (primary != IntPtr.Zero)
            {
                SetWindowRgn(primary, IntPtr.Zero, true);
            }

            ApplyAutoHide(false);

            if (primary != IntPtr.Zero)
            {
                ShowWindow(primary, SwShowNoActivate);
                ShowWindow(primary, SwShow);
                SetWindowPos(primary, hwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow | SwpNoActivate);
            }

            IntPtr sec = IntPtr.Zero;
            while ((sec = FindWindowExW(IntPtr.Zero, sec, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
            {
                SetWindowRgn(sec, IntPtr.Zero, true);
                ShowWindow(sec, SwShowNoActivate);
                ShowWindow(sec, SwShow);
                SetWindowPos(sec, hwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow | SwpNoActivate);
            }

            SendNotifyMessageW(new IntPtr(0xFFFF), WmSettingChange, UIntPtr.Zero, "TraySettings");
        }
        catch
        {
            // Never throw from taskbar recovery path
        }
    }

    public void NotifyShellIconsChanged() => NotifyShellIconsChanged(rebuildCache: false, restartExplorer: false);

    public void NotifyShellIconsChanged(bool rebuildCache, bool restartExplorer)
    {
        const string winlogonKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon";
        int? restoreAutoRestart = null;
        IntPtr explorerToken = IntPtr.Zero;
        string windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string ie4 = Path.Combine(windowsDir, "System32", "ie4uinit.exe");

        try
        {
            if (restartExplorer)
            {
                explorerToken = TryCaptureExplorerPrimaryToken();
                if (IsProcessElevated())
                {
                    try
                    {
                        using var wl = Registry.LocalMachine.OpenSubKey(winlogonKey, true);
                        if (wl != null)
                        {
                            // 0 can only be left over from an interrupted run; the Windows default is 1.
                            restoreAutoRestart = wl.GetValue("AutoRestartShell") is int v && v != 0 ? v : 1;
                            wl.SetValue("AutoRestartShell", 0, RegistryValueKind.DWord);
                        }
                    }
                    catch { }
                }

                RunHidden(Path.Combine(windowsDir, "System32", "taskkill.exe"), "/f /im explorer.exe", 5000);
                for (int i = 0; i < 20; i++)
                {
                    var procs = Process.GetProcessesByName("explorer");
                    int count = procs.Length;
                    foreach (var p in procs) { try { p.Dispose(); } catch { } }
                    if (count == 0) break;
                    Thread.Sleep(120);
                }
            }

            if (rebuildCache)
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string db = Path.Combine(local, "IconCache.db");
                if (File.Exists(db)) { try { File.SetAttributes(db, FileAttributes.Normal); File.Delete(db); } catch { } }

                string expDir = Path.Combine(local, @"Microsoft\Windows\Explorer");
                if (Directory.Exists(expDir))
                {
                    foreach (string pat in new[] { "iconcache*.db", "thumbcache*.db" })
                    {
                        foreach (string f in Directory.GetFiles(expDir, pat))
                        {
                            try { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); } catch { }
                        }
                    }
                }

                if (File.Exists(ie4))
                {
                    RunHidden(ie4, "-ClearIconCache", 7000);
                }
            }

            SHChangeNotify(ShcneAssocChanged, 0, IntPtr.Zero, IntPtr.Zero);
            if (File.Exists(ie4))
            {
                RunHidden(ie4, "-show", 6000);
            }

            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (string folder in new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Path.Combine(profile, "Downloads"),
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
                Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), Environment.GetFolderPath(Environment.SpecialFolder.Favorites)
            })
            {
                if (Directory.Exists(folder)) RefreshFolderIcon(folder);
            }
        }
        catch
        {
            // Non-fatal icon refresh
        }
        finally
        {
            if (restartExplorer)
            {
                if (restoreAutoRestart.HasValue)
                {
                    try
                    {
                        using var wl = Registry.LocalMachine.OpenSubKey(winlogonKey, true);
                        wl?.SetValue("AutoRestartShell", restoreAutoRestart.Value, RegistryValueKind.DWord);
                    }
                    catch { }
                }

                try
                {
                    var procs = Process.GetProcessesByName("explorer");
                    int count = procs.Length;
                    foreach (var p in procs) { try { p.Dispose(); } catch { } }
                    if (count == 0)
                    {
                        RelaunchExplorerNonElevated(windowsDir, explorerToken);
                    }
                }
                catch { }
            }

            if (explorerToken != IntPtr.Zero) CloseHandle(explorerToken);
        }
    }

    /// <summary>
    /// Explorer keeps a folder's desktop.ini icon in memory. Setting the same icon through the shell makes it read the
    /// icon again; the file is then put back exactly as it was.
    /// </summary>
    public static void RefreshFolderIcon(string folderPath)
    {
        try
        {
            string ini = Path.Combine(folderPath, "desktop.ini");
            if (!File.Exists(ini)) return;
            byte[] before = File.ReadAllBytes(ini);
            string? icon = File.ReadAllLines(ini).Select(l => l.Trim())
                .FirstOrDefault(l => l.StartsWith("IconResource=", StringComparison.OrdinalIgnoreCase))?.Substring("IconResource=".Length);
            int comma = icon?.LastIndexOf(',') ?? -1;
            if (comma <= 0 || !int.TryParse(icon!.Substring(comma + 1), out int index)) return;

            var settings = new ShFolderCustomSettings { Mask = 0x10, IconFile = icon.Substring(0, comma), IconIndex = index };
            settings.Size = (uint)Marshal.SizeOf(settings);
            SHGetSetFolderCustomSettings(ref settings, folderPath, 2);

            if (File.ReadAllBytes(ini).SequenceEqual(before)) return;
            using var stream = new FileStream(ini, FileMode.Open, FileAccess.Write); // Create fails on hidden files
            stream.Write(before, 0, before.Length);
            stream.SetLength(before.Length);
        }
        catch
        {
            // Non-fatal: the icon updates at the next sign-in
        }
    }

    public void MakeSystemFolder(string folderPath)
    {
        try
        {
            PathMakeSystemFolderW(folderPath);
        }
        catch
        {
            // Non-fatal
        }
    }

    public bool IsProcessElevated()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(id);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public int GetWindowsBuildNumber()
    {
        try
        {
            var info = new RtlOsVersionInfo { OsVersionInfoSize = Marshal.SizeOf<RtlOsVersionInfo>() };
            if (RtlGetVersion(ref info) == 0)
            {
                return info.BuildNumber;
            }
        }
        catch
        {
            // Fall back
        }
        return Environment.OSVersion.Version.Build;
    }

    public string GetWindowsEdition()
    {
        try
        {
            object? val = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "EditionID", "Unknown");
            return val as string ?? "Unknown";
        }
        catch
        {
            return "Unknown";
        }
    }

    public bool IsScheduledTaskPresent(string taskName)
    {
        try
        {
            string schtasks = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "schtasks.exe");
            if (!File.Exists(schtasks))
            {
                return false;
            }

            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = schtasks,
                Arguments = $"/query /tn \"{taskName}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
            if (p == null) return false;
            if (!p.WaitForExit(4000))
            {
                try { p.Kill(); } catch { }
                return false;
            }
            return p.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static IntPtr TryCaptureExplorerPrimaryToken()
    {
        const uint ProcessQueryLimitedInfo = 0x1000;
        const uint TokenDuplicate = 0x0002;
        const uint TokenQuery = 0x0008;
        const uint TokenAssignPrimary = 0x0001;
        const uint MaximumAllowed = 0x02000000;

        IntPtr hProc = IntPtr.Zero;
        IntPtr hTok = IntPtr.Zero;
        IntPtr hDup = IntPtr.Zero;
        Process[] procs = Array.Empty<Process>();
        try
        {
            procs = Process.GetProcessesByName("explorer");
            if (procs.Length == 0) return IntPtr.Zero;
            hProc = OpenProcess(ProcessQueryLimitedInfo, false, procs[0].Id);
            if (hProc == IntPtr.Zero) return IntPtr.Zero;
            if (!OpenProcessToken(hProc, TokenDuplicate | TokenQuery | TokenAssignPrimary, out hTok)) return IntPtr.Zero;
            if (!DuplicateTokenEx(hTok, MaximumAllowed, IntPtr.Zero, 2, 1, out hDup)) return IntPtr.Zero;
            IntPtr ret = hDup;
            hDup = IntPtr.Zero;
            return ret;
        }
        catch
        {
            return IntPtr.Zero;
        }
        finally
        {
            foreach (var p in procs) { try { p.Dispose(); } catch { } }
            if (hDup != IntPtr.Zero) CloseHandle(hDup);
            if (hTok != IntPtr.Zero) CloseHandle(hTok);
            if (hProc != IntPtr.Zero) CloseHandle(hProc);
        }
    }

    private static void RelaunchExplorerNonElevated(string windowsDir, IntPtr explorerToken)
    {
        string explorerPath = Path.Combine(windowsDir, "explorer.exe");
        if (explorerToken != IntPtr.Zero)
        {
            var si = new StartupInfo { cb = Marshal.SizeOf(typeof(StartupInfo)), lpDesktop = @"winsta0\default" };
            if (CreateProcessWithTokenW(explorerToken, 0, explorerPath, $"\"{explorerPath}\"", 0, IntPtr.Zero, windowsDir, ref si, out ProcessInformation pi))
            {
                if (pi.hThread != IntPtr.Zero) CloseHandle(pi.hThread);
                if (pi.hProcess != IntPtr.Zero) CloseHandle(pi.hProcess);
                return;
            }
        }

        try
        {
            using var _ = Process.Start(new ProcessStartInfo(explorerPath) { UseShellExecute = true });
        }
        catch { }
    }

    private static void RunHidden(string exe, string args, int timeoutMs)
    {
        try
        {
            if (!File.Exists(exe)) return;
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
            p?.WaitForExit(timeoutMs);
        }
        catch { }
    }
}
