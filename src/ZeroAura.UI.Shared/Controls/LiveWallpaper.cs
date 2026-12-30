using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.UI.Shared.Controls;

/// <summary>
/// A muted, looping video between the desktop icons and the Windows wallpaper, one window per monitor.
/// Sitting there is not a documented Windows feature. Stopping it leaves the real wallpaper as it was.
/// </summary>
// shortcut: each monitor decodes the video itself, share one decoder if two or more screens cost too much.
public sealed class LiveWallpaper : IDisposable
{
    private const int WsChild = 0x40000000, WsVisible = 0x10000000;
    private const int WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExLayered = 0x80000, WsExNoActivate = 0x08000000;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string className, IntPtr title);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string className, IntPtr title);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageTimeoutW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeoutMs, out IntPtr result);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(int exStyle, string className, string name, int style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus { public byte AcLine, BatteryFlag, Percent, Saver; public int LifeTime, FullLifeTime; }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out PowerStatus status);

    public static bool HasBattery => GetSystemPowerStatus(out var s) && (s.BatteryFlag & 128) == 0;

    private sealed class Screen
    {
        public HwndSource Source = null!;
        public IntPtr Handle;
        public MediaElement Video = null!;
        public bool Covered, Open;
    }

    private readonly Uri _video;
    private readonly List<Screen> _screens = new();
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _rebuild;
    private bool _pluggedOnly, _onBattery, _locked, _disposed, _closing;
    private string _layout = string.Empty;

    /// <summary>The video could not be shown, with why. It has already been stopped.</summary>
    public event Action<string>? Failed;

    public LiveWallpaper(string path, bool pluggedOnly)
    {
        _video = new Uri(path, UriKind.Absolute);
        _pluggedOnly = pluggedOnly;
        _onBattery = OnBattery();
        _rebuild = new DispatcherTimer(TimeSpan.FromSeconds(3), DispatcherPriority.Background, (_, _) => Rebuild(), _dispatcher);
        _rebuild.Stop();
        SystemEvents.PowerModeChanged += OnPowerChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
    }

    public bool PluggedOnly
    {
        get => _pluggedOnly;
        set { _pluggedOnly = value; Apply(); }
    }

    public void Start() => Rebuild();

    private static bool OnBattery() => GetSystemPowerStatus(out var s) && s.AcLine == 0;

    private void Rebuild()
    {
        _rebuild.Stop();
        if (_disposed) return;
        CloseScreens();
        _layout = Layout();

        if (!FindDesktop(out IntPtr parent, out IntPtr below) || !GetWindowRect(parent, out NativeRect origin))
        {
            Fail("Windows did not give a place behind the desktop icons.");
            return;
        }

        double scale = GetDpiForSystem() / 96.0;
        try
        {
            foreach (var area in ScreenAreas.GetAll())
            {
                int width = (int)Math.Round(area.Bounds.Width * scale), height = (int)Math.Round(area.Bounds.Height * scale);
                // A layered window is what shows up there, and WPF crashes when its own window is one. So it goes inside a plain one.
                var screen = new Screen
                {
                    Handle = CreateWindowExW(WsExLayered | WsExTransparent | WsExToolWindow | WsExNoActivate, "STATIC", "ZeroAuraLiveWallpaper",
                        WsChild | WsVisible, (int)Math.Round(area.Bounds.X * scale) - origin.Left, (int)Math.Round(area.Bounds.Y * scale) - origin.Top,
                        width, height, parent, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero)
                };
                if (screen.Handle == IntPtr.Zero) throw new InvalidOperationException("Windows did not make the video window.");
                _screens.Add(screen);
                // See-through until the video opens: Windows loads nothing in a hidden window.
                SetLayeredWindowAttributes(screen.Handle, 0, 0, 2);
                // Just under the icons; above the still wallpaper.
                SetWindowPos(screen.Handle, below, 0, 0, 0, 0, 0x13);
                screen.Source = new HwndSource(new HwndSourceParameters("ZeroAuraLiveWallpaperVideo")
                {
                    ParentWindow = screen.Handle,
                    WindowStyle = WsChild | WsVisible,
                    Width = width,
                    Height = height
                });

                var video = screen.Video = new MediaElement
                {
                    LoadedBehavior = MediaState.Manual,
                    UnloadedBehavior = MediaState.Manual,
                    Stretch = Stretch.UniformToFill,
                    IsMuted = true,
                    ScrubbingEnabled = true,
                    Source = _video
                };
                video.MediaOpened += (_, _) => OnOpened(screen);
                video.MediaEnded += (_, _) => { video.Position = TimeSpan.Zero; Apply(); };
                video.MediaFailed += (_, e) => Fail(e.ErrorException?.Message ?? "Windows cannot play this video.");
                screen.Source.RootVisual = video;
                // Explorer restarting destroys its windows, ours with them.
                screen.Source.Disposed += (_, _) => { if (!_closing && !_disposed) _rebuild.Start(); };
                video.Play();
            }
        }
        catch (Exception ex) { Fail(ex.Message); }
    }

    private static bool FindDesktop(out IntPtr parent, out IntPtr below)
    {
        parent = below = IntPtr.Zero;
        IntPtr progman = FindWindowW("Progman", IntPtr.Zero);
        if (progman == IntPtr.Zero) return false;
        // Windows 11 24H2 and later: icons and wallpaper are both children of Progman. Earlier versions
        // only split them after this message.
        if (FindWindowExW(progman, IntPtr.Zero, "WorkerW", IntPtr.Zero) == IntPtr.Zero)
            SendMessageTimeoutW(progman, 0x052C, new IntPtr(0xD), new IntPtr(1), 0, 1000, out _);

        IntPtr icons = FindWindowExW(progman, IntPtr.Zero, "SHELLDLL_DefView", IntPtr.Zero);
        if (icons != IntPtr.Zero && FindWindowExW(progman, IntPtr.Zero, "WorkerW", IntPtr.Zero) != IntPtr.Zero)
        {
            parent = progman;
            below = icons;
            return true;
        }

        // Earlier: the icons sit in one top window and the wallpaper is the WorkerW right after it.
        for (IntPtr top = IntPtr.Zero; (top = FindWindowExW(IntPtr.Zero, top, "WorkerW", IntPtr.Zero)) != IntPtr.Zero;)
        {
            if (FindWindowExW(top, IntPtr.Zero, "SHELLDLL_DefView", IntPtr.Zero) == IntPtr.Zero) continue;
            parent = FindWindowExW(IntPtr.Zero, top, "WorkerW", IntPtr.Zero);
            return parent != IntPtr.Zero;
        }
        return false;
    }

    private void OnOpened(Screen screen)
    {
        if (screen.Open || !_screens.Contains(screen)) return;
        screen.Open = true;
        SetLayeredWindowAttributes(screen.Handle, 0, 255, 2);
        DesktopOcclusionMonitor.Shared.Register(screen.Handle, covered => { screen.Covered = covered; Apply(); }, isWidget: false);
        Apply();
        if (screen == _screens[0]) SampleSoon(screen.Video);
    }

    private void Apply()
    {
        foreach (var s in _screens)
        {
            if (!s.Open) continue;
            if (s.Covered || _locked || (_pluggedOnly && _onBattery)) s.Video.Pause();
            else s.Video.Play();
        }
    }

    /// <summary>Widgets choose their text color from one frame, so it does not flicker with the video.</summary>
    private void SampleSoon(MediaElement video)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (_disposed || video.NaturalVideoWidth <= 0 || video.NaturalVideoHeight <= 0) return;
            const int width = 96;
            int height = Math.Max(1, width * video.NaturalVideoHeight / video.NaturalVideoWidth);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(new VisualBrush(video) { Stretch = Stretch.Fill }, null, new Rect(0, 0, width, height));
            }
            var frame = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            frame.Render(visual);
            var pixels = new byte[width * height * 4];
            frame.CopyPixels(pixels, width * 4, 0);
            WallpaperBehind.SetFrame(pixels, width, height);
        };
        timer.Start();
    }

    private void Fail(string why)
    {
        if (_disposed) return;
        Dispose();
        Failed?.Invoke(why);
    }

    private void CloseScreens()
    {
        _closing = true;
        foreach (var s in _screens)
        {
            DesktopOcclusionMonitor.Shared.Unregister(s.Handle);
            s.Video?.Close();
            if (s.Source is { IsDisposed: false }) s.Source.Dispose();
            DestroyWindow(s.Handle);
        }
        _screens.Clear();
        _closing = false;
    }

    private void OnPowerChanged(object sender, PowerModeChangedEventArgs e) =>
        _dispatcher.BeginInvoke(new Action(() => { _onBattery = OnBattery(); Apply(); }));

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason != SessionSwitchReason.SessionLock && e.Reason != SessionSwitchReason.SessionUnlock) return;
        _dispatcher.BeginInvoke(new Action(() => { _locked = e.Reason == SessionSwitchReason.SessionLock; Apply(); }));
    }

    private static string Layout() => string.Join(";", ScreenAreas.GetAll().Select(a => a.Device + a.Bounds));

    // Background: WPF has to receive the same display change first. Windows also raises this when
    // the video window itself appears, so only a real change of screens may start over.
    private void OnDisplayChanged(object? sender, EventArgs e) =>
        _dispatcher.BeginInvoke(new Action(() => { if (Layout() != _layout) Rebuild(); }), DispatcherPriority.Background);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _rebuild.Stop();
        SystemEvents.PowerModeChanged -= OnPowerChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        CloseScreens();
        WallpaperBehind.SetFrame(null, 0, 0);
    }
}
