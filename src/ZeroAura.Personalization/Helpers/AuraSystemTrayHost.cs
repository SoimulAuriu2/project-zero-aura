using System.Drawing;
using System.IO;

namespace ZeroAura.Personalization.Helpers;

/// <summary>
/// Lightweight Windows system tray daemon host using System.Windows.Forms.NotifyIcon.
/// Keeps Floating Dock and Desktop Widgets alive when the Personalization Center window is closed.
/// Uses explicit namespace qualification to avoid WPF/WinForms type collisions.
/// </summary>
public sealed class AuraSystemTrayHost : IDisposable
{
    private readonly System.Windows.Forms.NotifyIcon _notifyIcon;
    private readonly System.Windows.Forms.ContextMenuStrip _menu;
    private Icon? _loadedIcon;
    private bool _balloonShown;
    private bool _disposed;

    public AuraSystemTrayHost(
        Action onOpen,
        Action onToggleLightDark,
        Action onToggleDock,
        Action onToggleWidgets,
        Action onQuit)
    {
        _menu = new System.Windows.Forms.ContextMenuStrip();

        var openItem = new System.Windows.Forms.ToolStripMenuItem("Open ZERO AURA");
        openItem.Font = new Font(openItem.Font, FontStyle.Bold);
        openItem.Click += (_, _) => onOpen();
        _menu.Items.Add(openItem);

        _menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

        var themeItem = new System.Windows.Forms.ToolStripMenuItem("Toggle Light / Dark");
        themeItem.Click += (_, _) => onToggleLightDark();
        _menu.Items.Add(themeItem);

        var dockItem = new System.Windows.Forms.ToolStripMenuItem("Toggle Floating Dock");
        dockItem.Click += (_, _) => onToggleDock();
        _menu.Items.Add(dockItem);

        var widgetsItem = new System.Windows.Forms.ToolStripMenuItem("Toggle Desktop Widgets");
        widgetsItem.Click += (_, _) => onToggleWidgets();
        _menu.Items.Add(widgetsItem);

        _menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

        var quitItem = new System.Windows.Forms.ToolStripMenuItem("Quit ZERO AURA");
        quitItem.Click += (_, _) => onQuit();
        _menu.Items.Add(quitItem);

        _loadedIcon = LoadTrayIcon();
        _notifyIcon = new System.Windows.Forms.NotifyIcon
        {
            Text = "ZERO AURA",
            Icon = _loadedIcon ?? SystemIcons.Application,
            ContextMenuStrip = _menu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => onOpen();
        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Left)
            {
                onOpen();
            }
        };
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
                return new Icon(icoPath, new Size(32, 32));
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
        try
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
        }
        catch { }
        try { _menu.Dispose(); } catch { }
        try { _loadedIcon?.Dispose(); } catch { }
    }
}
