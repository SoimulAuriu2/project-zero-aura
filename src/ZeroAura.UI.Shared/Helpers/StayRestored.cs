using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ZeroAura.UI.Shared.Helpers;

/// <summary>The Dock and widgets have no taskbar button, so nobody can bring them back once something minimizes them.</summary>
public static class StayRestored
{
    private const int SwShowNoActivate = 4;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int command);

    public static void Keep(Window window) => window.StateChanged += (_, _) =>
    {
        if (window.WindowState != WindowState.Minimized) return;
        // After the minimize has finished, and without taking the focus from what the user is doing.
        window.Dispatcher.BeginInvoke(new Action(() => ShowWindow(new WindowInteropHelper(window).Handle, SwShowNoActivate)));
    };
}
