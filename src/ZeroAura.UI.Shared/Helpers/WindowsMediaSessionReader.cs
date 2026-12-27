using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace ZeroAura.UI.Shared.Helpers;

public sealed class MediaSessionSnapshot
{
    public bool HasSession { get; set; }
    public bool IsPlaying { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Artist { get; set; } = string.Empty;
    public string SourceApp { get; set; } = string.Empty;
}

/// <summary>
/// Pure combase.dll WinRT COM vtable interop for Windows 11 Global System Media Transport Controls (SMTC).
/// Works with Spotify (even minimized), browsers (YouTube, YouTube Music, Twitch), Apple Music, VLC, etc.
/// Zero external NuGet packages; fully compatible with both net472 and net10.0-windows.
/// </summary>
public static class WindowsMediaSessionReader
{
    private const string RuntimeClassName = "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager";
    private const int RoInitMultithreaded = 1;
    private const int AsyncStatusStarted = 0;
    private const int AsyncStatusCompleted = 1;
    private const int PlaybackStatusPlaying = 4;

    private static readonly Guid IidManagerStatics = new("2050c4ee-11a0-57de-aed7-c97c70338245");
    private static readonly Guid IidAsyncInfo = new("00000036-0000-0000-C000-000000000046");

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int RequestAsyncDelegate(IntPtr self, out IntPtr asyncOp);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetCurrentSessionDelegate(IntPtr self, out IntPtr session);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetHStringDelegate(IntPtr self, out IntPtr value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int TryGetMediaPropsDelegate(IntPtr self, out IntPtr asyncOp);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetPlaybackInfoDelegate(IntPtr self, out IntPtr playbackInfo);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetInt32Delegate(IntPtr self, out int value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int AsyncActionDelegate(IntPtr self, out IntPtr asyncOp);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int AsyncGetResultsPtrDelegate(IntPtr self, out IntPtr result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int AsyncGetResultsBoolDelegate(IntPtr self, out byte result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int AsyncCloseDelegate(IntPtr self);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int RoInitialize(int initType);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);

    [DllImport("combase.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int WindowsCreateString(string sourceString, uint length, out IntPtr hstring);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern IntPtr WindowsGetStringRawBuffer(IntPtr hstring, out uint length);

    public static Task<MediaSessionSnapshot> GetCurrentSessionAsync()
    {
        return Task.Run(GetCurrentSessionInternal);
    }

    public static bool TryTogglePlayPause() => RunSessionCommand(slot: 20);
    public static bool TrySkipNext() => RunSessionCommand(slot: 16);
    public static bool TrySkipPrevious() => RunSessionCommand(slot: 17);

    /// <summary>
    /// Formats a raw SourceAppUserModelId into a clean uppercase label for the Now Playing card.
    /// Pure helper for deterministic unit testing.
    /// </summary>
    public static string FormatSourceAppName(string? aumid)
    {
        if (string.IsNullOrWhiteSpace(aumid)) return "NOW PLAYING";
        string s = aumid!.Trim();

        if (s.IndexOf("Spotify", StringComparison.OrdinalIgnoreCase) >= 0) return "SPOTIFY";
        if (s.IndexOf("AppleMusic", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("AppleInc.AppleMusic", StringComparison.OrdinalIgnoreCase) >= 0) return "APPLE MUSIC";
        if (s.IndexOf("msedge", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("MicrosoftEdge", StringComparison.OrdinalIgnoreCase) >= 0) return "MICROSOFT EDGE";
        if (s.IndexOf("Chrome", StringComparison.OrdinalIgnoreCase) >= 0) return "CHROME";
        if (s.IndexOf("Firefox", StringComparison.OrdinalIgnoreCase) >= 0) return "FIREFOX";
        if (s.IndexOf("Brave", StringComparison.OrdinalIgnoreCase) >= 0) return "BRAVE";
        if (s.IndexOf("Opera", StringComparison.OrdinalIgnoreCase) >= 0) return "OPERA";
        if (s.IndexOf("VLC", StringComparison.OrdinalIgnoreCase) >= 0) return "VLC";
        if (s.IndexOf("ZuneMusic", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("MediaPlayer", StringComparison.OrdinalIgnoreCase) >= 0) return "MEDIA PLAYER";
        if (s.IndexOf("Discord", StringComparison.OrdinalIgnoreCase) >= 0) return "DISCORD";
        if (s.IndexOf("Tidal", StringComparison.OrdinalIgnoreCase) >= 0) return "TIDAL";
        if (s.IndexOf("SoundCloud", StringComparison.OrdinalIgnoreCase) >= 0) return "SOUNDCLOUD";

        int bang = s.IndexOf('!');
        if (bang > 0) s = s.Substring(0, bang);
        int underscore = s.IndexOf('_');
        if (underscore > 0) s = s.Substring(0, underscore);
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
        int lastDot = s.LastIndexOf('.');
        if (lastDot >= 0 && lastDot < s.Length - 1) s = s.Substring(lastDot + 1);

        string clean = s.Trim();
        return string.IsNullOrEmpty(clean) ? "NOW PLAYING" : clean.ToUpperInvariant();
    }

    private static MediaSessionSnapshot GetCurrentSessionInternal()
    {
        var snapshot = new MediaSessionSnapshot();
        IntPtr manager = IntPtr.Zero;
        IntPtr session = IntPtr.Zero;
        IntPtr info = IntPtr.Zero;
        IntPtr propsOp = IntPtr.Zero;
        IntPtr props = IntPtr.Zero;

        try
        {
            TryRoInitializeMta();
            manager = AcquireSessionManager();
            if (manager == IntPtr.Zero) return snapshot;

            var getSession = GetVtblDelegate<GetCurrentSessionDelegate>(manager, 6);
            if (getSession(manager, out session) != 0 || session == IntPtr.Zero) return snapshot;

            snapshot.HasSession = true;

            var getSource = GetVtblDelegate<GetHStringDelegate>(session, 6);
            if (getSource(session, out IntPtr hSource) == 0 && hSource != IntPtr.Zero)
            {
                snapshot.SourceApp = FormatSourceAppName(ReadAndDeleteHString(hSource));
            }
            else
            {
                snapshot.SourceApp = "NOW PLAYING";
            }

            var getPlayback = GetVtblDelegate<GetPlaybackInfoDelegate>(session, 9);
            if (getPlayback(session, out info) == 0 && info != IntPtr.Zero)
            {
                var getStatus = GetVtblDelegate<GetInt32Delegate>(info, 7);
                if (getStatus(info, out int pbStatus) == 0)
                {
                    snapshot.IsPlaying = pbStatus == PlaybackStatusPlaying;
                }
            }

            var tryGetProps = GetVtblDelegate<TryGetMediaPropsDelegate>(session, 7);
            if (tryGetProps(session, out propsOp) == 0 && propsOp != IntPtr.Zero)
            {
                if (WaitForAsyncOperation(propsOp, 900))
                {
                    var getResults = GetVtblDelegate<AsyncGetResultsPtrDelegate>(propsOp, 8);
                    if (getResults(propsOp, out props) == 0 && props != IntPtr.Zero)
                    {
                        var getTitle = GetVtblDelegate<GetHStringDelegate>(props, 6);
                        if (getTitle(props, out IntPtr hTitle) == 0 && hTitle != IntPtr.Zero)
                        {
                            snapshot.Title = ReadAndDeleteHString(hTitle);
                        }
                        var getArtist = GetVtblDelegate<GetHStringDelegate>(props, 9);
                        if (getArtist(props, out IntPtr hArtist) == 0 && hArtist != IntPtr.Zero)
                        {
                            snapshot.Artist = ReadAndDeleteHString(hArtist);
                        }
                    }
                }
                CloseAsyncOp(propsOp);
            }
        }
        catch { }
        finally
        {
            ReleaseComPtr(props);
            ReleaseComPtr(propsOp);
            ReleaseComPtr(info);
            ReleaseComPtr(session);
            ReleaseComPtr(manager);
        }

        return snapshot;
    }

    private static bool RunSessionCommand(int slot)
    {
        IntPtr manager = IntPtr.Zero;
        IntPtr session = IntPtr.Zero;
        IntPtr op = IntPtr.Zero;
        try
        {
            TryRoInitializeMta();
            manager = AcquireSessionManager();
            if (manager == IntPtr.Zero) return false;

            var getSession = GetVtblDelegate<GetCurrentSessionDelegate>(manager, 6);
            if (getSession(manager, out session) != 0 || session == IntPtr.Zero) return false;

            var action = GetVtblDelegate<AsyncActionDelegate>(session, slot);
            if (action(session, out op) != 0 || op == IntPtr.Zero) return false;

            bool ok = false;
            if (WaitForAsyncOperation(op, 700))
            {
                var getResults = GetVtblDelegate<AsyncGetResultsBoolDelegate>(op, 8);
                if (getResults(op, out byte res) == 0)
                {
                    ok = res != 0;
                }
            }
            CloseAsyncOp(op);
            return ok;
        }
        catch { return false; }
        finally
        {
            ReleaseComPtr(op);
            ReleaseComPtr(session);
            ReleaseComPtr(manager);
        }
    }

    private static IntPtr AcquireSessionManager()
    {
        IntPtr hClass = IntPtr.Zero;
        IntPtr factory = IntPtr.Zero;
        IntPtr op = IntPtr.Zero;
        try
        {
            if (WindowsCreateString(RuntimeClassName, (uint)RuntimeClassName.Length, out hClass) != 0 || hClass == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }
            Guid iid = IidManagerStatics;
            if (RoGetActivationFactory(hClass, ref iid, out factory) != 0 || factory == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }
            var requestAsync = GetVtblDelegate<RequestAsyncDelegate>(factory, 6);
            if (requestAsync(factory, out op) != 0 || op == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }
            if (!WaitForAsyncOperation(op, 1200))
            {
                CloseAsyncOp(op);
                return IntPtr.Zero;
            }
            var getResults = GetVtblDelegate<AsyncGetResultsPtrDelegate>(op, 8);
            getResults(op, out IntPtr manager);
            CloseAsyncOp(op);
            return manager;
        }
        catch { return IntPtr.Zero; }
        finally
        {
            ReleaseComPtr(op);
            ReleaseComPtr(factory);
            if (hClass != IntPtr.Zero) WindowsDeleteString(hClass);
        }
    }

    private static bool WaitForAsyncOperation(IntPtr asyncOp, int timeoutMs)
    {
        IntPtr asyncInfo = IntPtr.Zero;
        try
        {
            Guid iid = IidAsyncInfo;
#if NETCOREAPP
            int qiHr = Marshal.QueryInterface(asyncOp, in iid, out asyncInfo);
#else
            int qiHr = Marshal.QueryInterface(asyncOp, ref iid, out asyncInfo);
#endif
            if (qiHr != 0 || asyncInfo == IntPtr.Zero)
            {
                return false;
            }
            var getStatus = GetVtblDelegate<GetInt32Delegate>(asyncInfo, 7);
            int elapsed = 0;
            while (elapsed < timeoutMs)
            {
                if (getStatus(asyncInfo, out int status) != 0) return false;
                if (status == AsyncStatusCompleted) return true;
                if (status != AsyncStatusStarted) return false;
                Thread.Sleep(15);
                elapsed += 15;
            }
            return false;
        }
        catch { return false; }
        finally
        {
            ReleaseComPtr(asyncInfo);
        }
    }

    private static void CloseAsyncOp(IntPtr asyncOp)
    {
        IntPtr asyncInfo = IntPtr.Zero;
        try
        {
            Guid iid = IidAsyncInfo;
#if NETCOREAPP
            int qiHr = Marshal.QueryInterface(asyncOp, in iid, out asyncInfo);
#else
            int qiHr = Marshal.QueryInterface(asyncOp, ref iid, out asyncInfo);
#endif
            if (qiHr == 0 && asyncInfo != IntPtr.Zero)
            {
                var close = GetVtblDelegate<AsyncCloseDelegate>(asyncInfo, 10);
                close(asyncInfo);
            }
        }
        catch { }
        finally { ReleaseComPtr(asyncInfo); }
    }

    private static string ReadAndDeleteHString(IntPtr hstr)
    {
        try
        {
            IntPtr buf = WindowsGetStringRawBuffer(hstr, out uint len);
            if (buf == IntPtr.Zero || len == 0) return string.Empty;
            return Marshal.PtrToStringUni(buf, (int)len) ?? string.Empty;
        }
        catch { return string.Empty; }
        finally { WindowsDeleteString(hstr); }
    }

    private static T GetVtblDelegate<T>(IntPtr comPtr, int slot) where T : Delegate
    {
        IntPtr vtbl = Marshal.ReadIntPtr(comPtr);
        IntPtr fn = Marshal.ReadIntPtr(vtbl, slot * IntPtr.Size);
        return Marshal.GetDelegateForFunctionPointer<T>(fn);
    }

    private static void ReleaseComPtr(IntPtr ptr)
    {
        if (ptr != IntPtr.Zero)
        {
            try { Marshal.Release(ptr); } catch { }
        }
    }

    private static void TryRoInitializeMta()
    {
        try { RoInitialize(RoInitMultithreaded); } catch { }
    }
}
