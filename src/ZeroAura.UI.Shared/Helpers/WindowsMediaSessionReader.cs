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
    public TimeSpan Position { get; set; }
    public TimeSpan Duration { get; set; }
    /// <summary>The player's app ID, for its icon when a track has no cover.</summary>
    public string SourceAppId { get; set; } = string.Empty;
    /// <summary>False for a single video or clip: there is no next track to go to.</summary>
    public bool CanSkipNext { get; set; }
    public bool CanSkipPrevious { get; set; }
    public byte[]? ThumbnailBytes { get; set; }

    public string TrackKey => $"{SourceApp}|{Title}|{Artist}";
}

/// <summary>
/// Pure combase.dll WinRT COM vtable interop for Windows 11 Global System Media Transport Controls (SMTC).
/// Reads title, artist, source app, playback state, timeline progress, and album art thumbnail.
/// Works with Spotify (even minimized), browsers (YouTube, YouTube Music, Twitch), Apple Music, VLC, etc.
/// Zero external NuGet packages; fully compatible with both net472 and net10.0-windows.
/// </summary>
public static class WindowsMediaSessionReader
{
    private const string ManagerClassName = "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager";
    private const string BufferClassName = "Windows.Storage.Streams.Buffer";
    private const int RoInitMultithreaded = 1;
    private const int AsyncStatusStarted = 0;
    private const int AsyncStatusCompleted = 1;
    private const int PlaybackStatusPlaying = 4;
    private const ulong MaxThumbnailBytes = 2 * 1024 * 1024;

    private static readonly Guid IidManagerStatics = new("2050c4ee-11a0-57de-aed7-c97c70338245");
    private static readonly Guid IidAsyncInfo = new("00000036-0000-0000-C000-000000000046");
    private static readonly Guid IidRandomAccessStream = new("905a0fe1-bc53-11df-8c49-001e4fc686da");
    private static readonly Guid IidInputStream = new("905a0fe2-bc53-11df-8c49-001e4fc686da");
    private static readonly Guid IidBufferFactory = new("71af914d-c10f-484b-bc50-14bc623b3a27");
    private static readonly Guid IidBuffer = new("905a0fe0-bc53-11df-8c49-001e4fc686da");
    private static readonly Guid IidBufferByteAccess = new("905a0fef-bc53-11df-8c49-001e4fc686da");

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int RequestAsyncDelegate(IntPtr self, out IntPtr asyncOp);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetCurrentSessionDelegate(IntPtr self, out IntPtr session);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetSessionsDelegate(IntPtr self, out IntPtr sessionsVector);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int VectorGetSizeDelegate(IntPtr self, out uint size);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int VectorGetAtDelegate(IntPtr self, uint index, out IntPtr item);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetHStringDelegate(IntPtr self, out IntPtr value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int TryGetMediaPropsDelegate(IntPtr self, out IntPtr asyncOp);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetObjectDelegate(IntPtr self, out IntPtr obj);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetInt32Delegate(IntPtr self, out int value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetUInt32Delegate(IntPtr self, out uint value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetInt64Delegate(IntPtr self, out long value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetUInt64Delegate(IntPtr self, out ulong value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetInputStreamAtDelegate(IntPtr self, ulong position, out IntPtr inputStream);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int BufferCreateDelegate(IntPtr self, uint capacity, out IntPtr buffer);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int InputStreamReadAsyncDelegate(IntPtr self, IntPtr buffer, uint count, uint options, out IntPtr asyncOp);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int BufferByteAccessDelegate(IntPtr self, out IntPtr dataPtr);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int AsyncActionDelegate(IntPtr self, out IntPtr asyncOp);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int AsyncGetResultsPtrDelegate(IntPtr self, out IntPtr result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int AsyncGetResultsBoolDelegate(IntPtr self, out byte result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int AsyncCloseDelegate(IntPtr self);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ChangePositionDelegate(IntPtr self, long position, out IntPtr asyncOp);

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
        return Task.Run(() => GetCurrentSessionInternal());
    }

    public static bool TryTogglePlayPause()
    {
        IntPtr manager = IntPtr.Zero;
        IntPtr session = IntPtr.Zero;
        IntPtr info = IntPtr.Zero;
        try
        {
            TryRoInitializeMta();
            manager = AcquireSessionManager();
            if (manager == IntPtr.Zero) return false;

            session = AcquireBestSession(manager, out _);
            if (session == IntPtr.Zero) return false;

            if (RunSessionBoolCommand(session, slot: 20)) return true;

            // Explicit Play/Pause fallback for players that reject TogglePlayPause.
            bool isPlaying = false;
            var getPlayback = GetVtblDelegate<GetObjectDelegate>(session, 9);
            if (getPlayback(session, out info) == 0 && info != IntPtr.Zero)
            {
                var getStatus = GetVtblDelegate<GetInt32Delegate>(info, 7);
                if (getStatus(info, out int pbStatus) == 0)
                {
                    isPlaying = pbStatus == PlaybackStatusPlaying;
                }
            }

            return RunSessionBoolCommand(session, slot: isPlaying ? 11 : 10);
        }
        catch { return false; }
        finally
        {
            ReleaseComPtr(info);
            ReleaseComPtr(session);
            ReleaseComPtr(manager);
        }
    }

    public static bool TrySkipNext() => RunSessionCommand(slot: 16);
    public static bool TrySkipPrevious() => RunSessionCommand(slot: 17);

    /// <summary>Jumps to a place in the current track, counted from its start.</summary>
    public static bool TrySeek(TimeSpan position)
    {
        IntPtr manager = IntPtr.Zero, session = IntPtr.Zero, timeline = IntPtr.Zero, op = IntPtr.Zero;
        try
        {
            TryRoInitializeMta();
            manager = AcquireSessionManager();
            if (manager == IntPtr.Zero) return false;
            session = AcquireBestSession(manager, out _);
            if (session == IntPtr.Zero) return false;

            long start = 0;
            if (GetVtblDelegate<GetObjectDelegate>(session, 8)(session, out timeline) == 0 && timeline != IntPtr.Zero)
                GetVtblDelegate<GetInt64Delegate>(timeline, 6)(timeline, out start);

            var change = GetVtblDelegate<ChangePositionDelegate>(session, 24);
            if (change(session, start + position.Ticks, out op) != 0 || op == IntPtr.Zero) return false;
            bool ok = WaitForAsyncOperation(op, 750) &&
                GetVtblDelegate<AsyncGetResultsBoolDelegate>(op, 8)(op, out byte result) == 0 && result != 0;
            CloseAsyncOp(op);
            if (ok) lock (TimelineGate) { _lastPosition = position; _lastRead = DateTime.UtcNow; }
            return ok;
        }
        catch { return false; }
        finally
        {
            ReleaseComPtr(op);
            ReleaseComPtr(timeline);
            ReleaseComPtr(session);
            ReleaseComPtr(manager);
        }
    }

    private static readonly object TimelineGate = new();
    private static string _lastTrack = string.Empty;
    private static TimeSpan _lastPosition, _lastDuration;
    private static DateTime _lastRead;
    private static bool _lastPlaying;

    /// <summary>
    /// Firefox and LibreWolf hand Windows an empty timeline after a jump. For the same track, keep the last length
    /// and count on from the last place, so the bar does not empty and stop taking the mouse.
    /// </summary>
    public static (TimeSpan Position, TimeSpan Duration) KeepTimeline(string track, TimeSpan position, TimeSpan duration, bool playing, DateTime now)
    {
        lock (TimelineGate)
        {
            if (duration <= TimeSpan.Zero)
            {
                if (track != _lastTrack) return (position, duration);
                position = _lastPlaying ? _lastPosition + (now - _lastRead) : _lastPosition;
                duration = _lastDuration;
                if (position > duration) position = duration;
            }
            (_lastTrack, _lastPosition, _lastDuration, _lastRead, _lastPlaying) = (track, position, duration, now, playing);
            return (position, duration);
        }
    }

    /// <summary>
    /// Formats a media timeline TimeSpan cleanly ("m:ss", or "h:mm:ss" when 1 hour or longer).
    /// Pure helper for deterministic unit testing.
    /// </summary>
    public static string FormatMediaTime(TimeSpan time)
    {
        if (time <= TimeSpan.Zero) return "0:00";
        int totalSeconds = (int)Math.Floor(time.TotalSeconds);
        int hours = totalSeconds / 3600;
        int minutes = (totalSeconds % 3600) / 60;
        int seconds = totalSeconds % 60;
        return hours > 0
            ? $"{hours}:{minutes:00}:{seconds:00}"
            : $"{minutes}:{seconds:00}";
    }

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
        IntPtr timeline = IntPtr.Zero;
        IntPtr propsOp = IntPtr.Zero;
        IntPtr props = IntPtr.Zero;

        try
        {
            TryRoInitializeMta();
            manager = AcquireSessionManager();
            if (manager == IntPtr.Zero) return snapshot;

            session = AcquireBestSession(manager, out bool isPlaying);
            if (session == IntPtr.Zero) return snapshot;

            snapshot.HasSession = true;
            snapshot.IsPlaying = isPlaying;

            var getSource = GetVtblDelegate<GetHStringDelegate>(session, 6);
            if (getSource(session, out IntPtr hSource) == 0 && hSource != IntPtr.Zero)
            {
                snapshot.SourceAppId = ReadAndDeleteHString(hSource);
                snapshot.SourceApp = FormatSourceAppName(snapshot.SourceAppId);
            }
            else
            {
                snapshot.SourceApp = "NOW PLAYING";
            }

            snapshot.CanSkipNext = CanSkip(session, slot: 12);
            snapshot.CanSkipPrevious = CanSkip(session, slot: 13);

            // Read timeline properties (slot 8)
            try
            {
                var getTimeline = GetVtblDelegate<GetObjectDelegate>(session, 8);
                if (getTimeline(session, out timeline) == 0 && timeline != IntPtr.Zero)
                {
                    var getStart = GetVtblDelegate<GetInt64Delegate>(timeline, 6);
                    var getEnd = GetVtblDelegate<GetInt64Delegate>(timeline, 7);
                    var getPos = GetVtblDelegate<GetInt64Delegate>(timeline, 10);
                    long startTicks = 0, endTicks = 0, posTicks = 0;
                    getStart(timeline, out startTicks);
                    getEnd(timeline, out endTicks);
                    getPos(timeline, out posTicks);
                    long dur = Math.Max(0, endTicks - startTicks);
                    // Players report the position now and then, not while it moves: add the time since.
                    // With no length there is no real position either: counting on would invent one.
                    if (isPlaying && dur > 0 && GetVtblDelegate<GetInt64Delegate>(timeline, 11)(timeline, out long updated) == 0 && updated > 0)
                        posTicks += Math.Max(0, DateTime.UtcNow.ToFileTimeUtc() - updated);
                    long pos = Math.Max(0, Math.Min(dur > 0 ? dur : long.MaxValue, posTicks - startTicks));
                    snapshot.Duration = TimeSpan.FromTicks(dur);
                    snapshot.Position = TimeSpan.FromTicks(pos);
                }
            }
            catch { }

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

                        // Read every time: a browser names the new song before it has swapped the picture.
                        if (!string.IsNullOrWhiteSpace(snapshot.Title)) snapshot.ThumbnailBytes = TryReadThumbnailBytes(props);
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
            ReleaseComPtr(timeline);
            ReleaseComPtr(session);
            ReleaseComPtr(manager);
        }

        if (!string.IsNullOrWhiteSpace(snapshot.Title))
        {
            (snapshot.Position, snapshot.Duration) = KeepTimeline(snapshot.SourceAppId + "|" + snapshot.TrackKey,
                snapshot.Position, snapshot.Duration, snapshot.IsPlaying, DateTime.UtcNow);
        }
        return snapshot;
    }

    /// <summary>
    /// Selects the most relevant SMTC session:
    /// 1) First session actively playing
    /// 2) Current session reported by Windows, if it has a title
    /// 3) Any session with a title: a paused video on a website beats an unnamed clip
    /// 4) Current session, then the first available one
    /// </summary>
    private static IntPtr AcquireBestSession(IntPtr manager, out bool isPlaying)
    {
        isPlaying = false;
        IntPtr sessionsVec = IntPtr.Zero;
        IntPtr currentSession = IntPtr.Zero;
        IntPtr firstSession = IntPtr.Zero;
        IntPtr titledSession = IntPtr.Zero;

        try
        {
            var getCurrent = GetVtblDelegate<GetCurrentSessionDelegate>(manager, 6);
            getCurrent(manager, out currentSession);

            if (currentSession != IntPtr.Zero && IsSessionPlaying(currentSession))
            {
                isPlaying = true;
                IntPtr ret = currentSession;
                currentSession = IntPtr.Zero;
                return ret;
            }

            var getSessions = GetVtblDelegate<GetSessionsDelegate>(manager, 7);
            if (getSessions(manager, out sessionsVec) == 0 && sessionsVec != IntPtr.Zero)
            {
                var getSize = GetVtblDelegate<VectorGetSizeDelegate>(sessionsVec, 7);
                var getAt = GetVtblDelegate<VectorGetAtDelegate>(sessionsVec, 6);
                if (getSize(sessionsVec, out uint count) == 0)
                {
                    uint limit = Math.Min(count, 16u);
                    for (uint i = 0; i < limit; i++)
                    {
                        IntPtr candidate = IntPtr.Zero;
                        if (getAt(sessionsVec, i, out candidate) != 0 || candidate == IntPtr.Zero) continue;

                        if (IsSessionPlaying(candidate))
                        {
                            isPlaying = true;
                            ReleaseComPtr(firstSession);
                            firstSession = IntPtr.Zero;
                            ReleaseComPtr(currentSession);
                            currentSession = IntPtr.Zero;
                            return candidate;
                        }

                        if (titledSession == IntPtr.Zero && HasTitle(candidate))
                        {
                            titledSession = candidate;
                        }
                        else if (firstSession == IntPtr.Zero)
                        {
                            firstSession = candidate;
                        }
                        else
                        {
                            ReleaseComPtr(candidate);
                        }
                    }
                }
            }

            if (titledSession != IntPtr.Zero && (currentSession == IntPtr.Zero || !HasTitle(currentSession)))
            {
                IntPtr ret = titledSession;
                titledSession = IntPtr.Zero;
                return ret;
            }

            if (currentSession != IntPtr.Zero)
            {
                IntPtr ret = currentSession;
                currentSession = IntPtr.Zero;
                return ret;
            }

            if (firstSession != IntPtr.Zero)
            {
                IntPtr ret = firstSession;
                firstSession = IntPtr.Zero;
                return ret;
            }
        }
        catch { }
        finally
        {
            ReleaseComPtr(titledSession);
            ReleaseComPtr(firstSession);
            ReleaseComPtr(currentSession);
            ReleaseComPtr(sessionsVec);
        }

        return IntPtr.Zero;
    }

    private static bool CanSkip(IntPtr session, int slot)
    {
        IntPtr info = IntPtr.Zero, controls = IntPtr.Zero;
        try
        {
            return GetVtblDelegate<GetObjectDelegate>(session, 9)(session, out info) == 0 && info != IntPtr.Zero
                && GetVtblDelegate<GetObjectDelegate>(info, 6)(info, out controls) == 0 && controls != IntPtr.Zero
                && GetVtblDelegate<AsyncGetResultsBoolDelegate>(controls, slot)(controls, out byte enabled) == 0 && enabled != 0;
        }
        catch { return false; }
        finally
        {
            ReleaseComPtr(controls);
            ReleaseComPtr(info);
        }
    }

    private static bool HasTitle(IntPtr session)
    {
        IntPtr op = IntPtr.Zero, props = IntPtr.Zero, title = IntPtr.Zero;
        try
        {
            if (GetVtblDelegate<TryGetMediaPropsDelegate>(session, 7)(session, out op) != 0 || op == IntPtr.Zero) return false;
            if (WaitForAsyncOperation(op, 300) && GetVtblDelegate<AsyncGetResultsPtrDelegate>(op, 8)(op, out props) == 0 && props != IntPtr.Zero)
                GetVtblDelegate<GetHStringDelegate>(props, 6)(props, out title);
            CloseAsyncOp(op);
            return title != IntPtr.Zero && !string.IsNullOrWhiteSpace(ReadAndDeleteHString(title));
        }
        catch { return false; }
        finally
        {
            ReleaseComPtr(props);
            ReleaseComPtr(op);
        }
    }

    private static bool IsSessionPlaying(IntPtr session)
    {
        IntPtr info = IntPtr.Zero;
        try
        {
            var getPlayback = GetVtblDelegate<GetObjectDelegate>(session, 9);
            if (getPlayback(session, out info) == 0 && info != IntPtr.Zero)
            {
                var getStatus = GetVtblDelegate<GetInt32Delegate>(info, 7);
                if (getStatus(info, out int pbStatus) == 0)
                {
                    return pbStatus == PlaybackStatusPlaying;
                }
            }
        }
        catch { }
        finally { ReleaseComPtr(info); }
        return false;
    }

    private static byte[]? TryReadThumbnailBytes(IntPtr mediaProps)
    {
        IntPtr streamRef = IntPtr.Zero;
        IntPtr openOp = IntPtr.Zero;
        IntPtr streamWithType = IntPtr.Zero;
        IntPtr ras = IntPtr.Zero;
        IntPtr inputStream = IntPtr.Zero;
        IntPtr hBufClass = IntPtr.Zero;
        IntPtr bufFactory = IntPtr.Zero;
        IntPtr buf = IntPtr.Zero;
        IntPtr readOp = IntPtr.Zero;
        IntPtr outBufObj = IntPtr.Zero;
        IntPtr outBuf = IntPtr.Zero;
        IntPtr byteAccess = IntPtr.Zero;

        try
        {
            var getThumb = GetVtblDelegate<GetObjectDelegate>(mediaProps, 15);
            if (getThumb(mediaProps, out streamRef) != 0 || streamRef == IntPtr.Zero) return null;

            var openRead = GetVtblDelegate<AsyncActionDelegate>(streamRef, 6);
            if (openRead(streamRef, out openOp) != 0 || openOp == IntPtr.Zero) return null;
            if (!WaitForAsyncOperation(openOp, 900)) { CloseAsyncOp(openOp); return null; }

            var getStream = GetVtblDelegate<AsyncGetResultsPtrDelegate>(openOp, 8);
            getStream(openOp, out streamWithType);
            CloseAsyncOp(openOp);
            if (streamWithType == IntPtr.Zero) return null;

            Guid rasIid = IidRandomAccessStream;
            if (QueryInterfaceCompat(streamWithType, ref rasIid, out ras) != 0 || ras == IntPtr.Zero) return null;

            var getSize = GetVtblDelegate<GetUInt64Delegate>(ras, 6);
            if (getSize(ras, out ulong size) != 0 || size == 0 || size > MaxThumbnailBytes) return null;

            var getInput = GetVtblDelegate<GetInputStreamAtDelegate>(ras, 8);
            if (getInput(ras, 0, out inputStream) != 0 || inputStream == IntPtr.Zero) return null;

            Guid inIid = IidInputStream;
            IntPtr inputIface = IntPtr.Zero;
            if (QueryInterfaceCompat(inputStream, ref inIid, out inputIface) != 0 || inputIface == IntPtr.Zero) return null;
            ReleaseComPtr(inputStream);
            inputStream = inputIface;

            if (WindowsCreateString(BufferClassName, (uint)BufferClassName.Length, out hBufClass) != 0 || hBufClass == IntPtr.Zero) return null;
            Guid bfIid = IidBufferFactory;
            if (RoGetActivationFactory(hBufClass, ref bfIid, out bufFactory) != 0 || bufFactory == IntPtr.Zero) return null;

            var createBuf = GetVtblDelegate<BufferCreateDelegate>(bufFactory, 6);
            if (createBuf(bufFactory, (uint)size, out buf) != 0 || buf == IntPtr.Zero) return null;

            var readAsync = GetVtblDelegate<InputStreamReadAsyncDelegate>(inputStream, 6);
            if (readAsync(inputStream, buf, (uint)size, 0, out readOp) != 0 || readOp == IntPtr.Zero) return null;
            if (!WaitForAsyncOperation(readOp, 1000)) { CloseAsyncOp(readOp); return null; }

            // ReadAsync returns IAsyncOperationWithProgress, whose GetResults is slot 10 (slot 8 is put_Completed).
            var getBufRes = GetVtblDelegate<AsyncGetResultsPtrDelegate>(readOp, 10);
            getBufRes(readOp, out outBufObj);
            CloseAsyncOp(readOp);
            if (outBufObj == IntPtr.Zero) return null;

            Guid bIid = IidBuffer;
            if (QueryInterfaceCompat(outBufObj, ref bIid, out outBuf) != 0 || outBuf == IntPtr.Zero) return null;

            var getLen = GetVtblDelegate<GetUInt32Delegate>(outBuf, 7);
            if (getLen(outBuf, out uint len) != 0 || len == 0 || len > MaxThumbnailBytes) return null;

            Guid baIid = IidBufferByteAccess;
            if (QueryInterfaceCompat(outBuf, ref baIid, out byteAccess) != 0 || byteAccess == IntPtr.Zero) return null;

            var getPtr = GetVtblDelegate<BufferByteAccessDelegate>(byteAccess, 3);
            if (getPtr(byteAccess, out IntPtr dataPtr) != 0 || dataPtr == IntPtr.Zero) return null;

            var bytes = new byte[len];
            Marshal.Copy(dataPtr, bytes, 0, (int)len);
            return bytes;
        }
        catch { return null; }
        finally
        {
            ReleaseComPtr(byteAccess);
            ReleaseComPtr(outBuf);
            ReleaseComPtr(outBufObj);
            ReleaseComPtr(readOp);
            ReleaseComPtr(buf);
            ReleaseComPtr(bufFactory);
            if (hBufClass != IntPtr.Zero) WindowsDeleteString(hBufClass);
            ReleaseComPtr(inputStream);
            ReleaseComPtr(ras);
            ReleaseComPtr(streamWithType);
            ReleaseComPtr(openOp);
            ReleaseComPtr(streamRef);
        }
    }

    private static bool RunSessionCommand(int slot)
    {
        IntPtr manager = IntPtr.Zero;
        IntPtr session = IntPtr.Zero;
        try
        {
            TryRoInitializeMta();
            manager = AcquireSessionManager();
            if (manager == IntPtr.Zero) return false;

            session = AcquireBestSession(manager, out _);
            if (session == IntPtr.Zero) return false;

            return RunSessionBoolCommand(session, slot);
        }
        catch { return false; }
        finally
        {
            ReleaseComPtr(session);
            ReleaseComPtr(manager);
        }
    }

    private static bool RunSessionBoolCommand(IntPtr session, int slot)
    {
        IntPtr op = IntPtr.Zero;
        try
        {
            var action = GetVtblDelegate<AsyncActionDelegate>(session, slot);
            if (action(session, out op) != 0 || op == IntPtr.Zero) return false;

            bool ok = false;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            if (WaitForAsyncOperation(op, 750))
            {
                var getResults = GetVtblDelegate<AsyncGetResultsBoolDelegate>(op, 8);
                if (getResults(op, out byte res) == 0)
                {
                    ok = res != 0;
                }
            }
            // Still running after the wait: it was sent, and a media key on top would run it twice.
            else ok = watch.ElapsedMilliseconds >= 700;
            CloseAsyncOp(op);
            return ok;
        }
        catch { return false; }
        finally
        {
            ReleaseComPtr(op);
        }
    }

    private static IntPtr AcquireSessionManager()
    {
        IntPtr hClass = IntPtr.Zero;
        IntPtr factory = IntPtr.Zero;
        IntPtr op = IntPtr.Zero;
        try
        {
            if (WindowsCreateString(ManagerClassName, (uint)ManagerClassName.Length, out hClass) != 0 || hClass == IntPtr.Zero)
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
            if (QueryInterfaceCompat(asyncOp, ref iid, out asyncInfo) != 0 || asyncInfo == IntPtr.Zero)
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
            if (QueryInterfaceCompat(asyncOp, ref iid, out asyncInfo) == 0 && asyncInfo != IntPtr.Zero)
            {
                var close = GetVtblDelegate<AsyncCloseDelegate>(asyncInfo, 10);
                close(asyncInfo);
            }
        }
        catch { }
        finally { ReleaseComPtr(asyncInfo); }
    }

    private static int QueryInterfaceCompat(IntPtr ptr, ref Guid iid, out IntPtr ppv)
    {
#if NETCOREAPP
        return Marshal.QueryInterface(ptr, in iid, out ppv);
#else
        return Marshal.QueryInterface(ptr, ref iid, out ppv);
#endif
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
