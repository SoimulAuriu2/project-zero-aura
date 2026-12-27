using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Media;
using ZeroAura.UI.Shared.Controls;

namespace ZeroAura.Personalization.Helpers;

/// <summary>
/// Lightweight Windows system tray daemon host using System.Windows.Forms.NotifyIcon
/// paired with ZERO AURA's frosted WPF AuraTrayMenuWindow (zero legacy white WinForms menu).
/// </summary>
public sealed class AuraSystemTrayHost : IDisposable
{
    private readonly System.Windows.Forms.NotifyIcon _notifyIcon;
    private readonly Func<bool> _isDockOn;
    private readonly Func<bool> _isWidgetsOn;
    private readonly Func<bool> _isStartMenuOn;
    private readonly Action _onOpen;
    private readonly Action _onToggleLightDark;
    private readonly Action _onToggleDock;
    private readonly Action _onToggleWidgets;
    private readonly Action _onToggleStartMenu;
    private readonly Action _onQuit;
    private AuraTrayMenuWindow? _activeMenu;
    private Icon? _loadedIcon;
    private bool _balloonShown;
    private bool _disposed;

    public AuraSystemTrayHost(
        Action onOpen,
        Action onToggleLightDark,
        Action onToggleDock,
        Action onToggleWidgets,
        Action onQuit,
        Action? onToggleStartMenu = null,
        Func<bool>? isDockOn = null,
        Func<bool>? isWidgetsOn = null,
        Func<bool>? isStartMenuOn = null)
    {
        _onOpen = onOpen;
        _onToggleLightDark = onToggleLightDark;
        _onToggleDock = onToggleDock;
        _onToggleWidgets = onToggleWidgets;
        _onToggleStartMenu = onToggleStartMenu ?? (() => { });
        _onQuit = onQuit;
        _isDockOn = isDockOn ?? (() => false);
        _isWidgetsOn = isWidgetsOn ?? (() => false);
        _isStartMenuOn = isStartMenuOn ?? (() => false);

        _loadedIcon = LoadTrayIcon();
        _notifyIcon = new System.Windows.Forms.NotifyIcon
        {
            Text = "ZERO AURA",
            Icon = _loadedIcon ?? SystemIcons.Application,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => _onOpen();
        _notifyIcon.MouseUp += (_, e) =>
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Left)
            {
                _onOpen();
            }
            else if (e.Button == System.Windows.Forms.MouseButtons.Right)
            {
                var pt = System.Windows.Forms.Cursor.Position;
                Application.Current?.Dispatcher.BeginInvoke(new Action(() => ShowFrostedMenu(pt.X, pt.Y)));
            }
        };
    }

    private void ShowFrostedMenu(int pxX, int pxY)
    {
        if (_disposed) return;
        try { _activeMenu?.Close(); } catch { }

        double scaleX = 1.0, scaleY = 1.0;
        if (Application.Current?.MainWindow != null)
        {
            var dpi = VisualTreeHelper.GetDpi(Application.Current.MainWindow);
            scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
            scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
        }

        _activeMenu = new AuraTrayMenuWindow(
            _isDockOn(),
            _isWidgetsOn(),
            _isStartMenuOn(),
            _onOpen,
            _onToggleLightDark,
            _onToggleDock,
            _onToggleWidgets,
            _onToggleStartMenu,
            _onQuit);
        _activeMenu.Closed += (_, _) => _activeMenu = null;
        _activeMenu.ShowAtCursorDip(new System.Windows.Point(pxX / scaleX, pxY / scaleY));
    }

    public void ShowMinimizedBalloonOnce()
    {
        if (_disposed || _balloonShown) return;
        _balloonShown = true;
        try
        {
            _notifyIcon.ShowBalloonTip(
                2200,
                "ZERO AURA is still running",
                "Your Floating Dock and Widgets stay active in the background. Right-click this tray icon to quit.",
                System.Windows.Forms.ToolTipIcon.Info);
        }
        catch { }
    }

    private static Icon? LoadTrayIcon()
    {
        try
        {
            string icoPath = Path.Combine(AssetLocator.FindAssetsRoot(), "brand", "zero-aura.ico");
            if (File.Exists(icoPath))
            {
                return new Icon(icoPath, new System.Drawing.Size(32, 32));
            }
        }
        catch { }

        try
        {
            string exePath = System.Reflection.Assembly.GetExecutingAssembly().Location;
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
            {
                return Icon.ExtractAssociatedIcon(exePath);
            }
        }
        catch { }
        return null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _activeMenu?.Close(); } catch { }
        try
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
        }
        catch { }
        try { _loadedIcon?.Dispose(); } catch { }
    }
}
