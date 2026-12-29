using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.UI.Shared.Controls;

/// <summary>
/// Keeps the dock from covering what the user is working on: it slides below the screen while an app window
/// reaches into its place, and comes back when the pointer rests on the bottom edge of the screen.
/// </summary>
public sealed partial class AuraFloatingDockWindow
{
    private const uint EventObjectLocationChange = 0x800B;
    private const long WsExTransparent = 0x00000020;
    private const int MinOverlapPx = 12; // Windows have an invisible border of about 8 pixels.
    private const int LeaveTicks = 3;

    [StructLayout(LayoutKind.Sequential)]
    public struct PixelRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PixelPoint
    {
        public int X, Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out PixelRect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out PixelPoint point);

    private static readonly SolidColorBrush EdgeFill = CreateFrozenBrush(Color.FromArgb(1, 0, 0, 0));

    private readonly HashSet<IntPtr> _appWindows = new();
    private readonly DispatcherTimer _coverCheck = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly DispatcherTimer _edgeRest = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(110) };
    private readonly DispatcherTimer _leaveWatch = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };
    private Border _edge = null!;
    private bool _tucked;
    private bool _calledBack;
    private ContextMenu? _menu;
    private bool _holdOpen;
    private bool _hideWhenCovered = true;
    private int _ticksOutside;

    public bool HideWhenCovered
    {
        get => _hideWhenCovered;
        set { _hideWhenCovered = value; UpdateTuck(); }
    }

    /// <summary>Set while something attached to the dock is open, such as the Start menu.</summary>
    public bool HoldOpen
    {
        get => _holdOpen;
        set { _holdOpen = value; UpdateTuck(); }
    }

    private Grid AddTuckAway(UIElement dock)
    {
        _edge = new Border { Height = 3, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
        _edge.MouseEnter += (_, _) => _edgeRest.Start();
        _edge.MouseLeave += (_, _) => _edgeRest.Stop();
        _edgeRest.Tick += (_, _) =>
        {
            _edgeRest.Stop();
            _calledBack = true;
            _ticksOutside = -4; // Time to move up from the edge.
            UpdateTuck();
        };
        _coverCheck.Tick += (_, _) => { _coverCheck.Stop(); UpdateTuck(); };
        _leaveWatch.Tick += (_, _) => OnLeaveWatch();
        // WPF raises Opening where there is no menu too, and never Closing: ask the menu itself whether it is open.
        AddHandler(ContextMenuOpeningEvent, new ContextMenuEventHandler((_, e) =>
        {
            if (MenuAt(e.OriginalSource as DependencyObject) is not { } menu) return;
            _menu = menu;
            menu.Closed -= OnMenuClosed;
            menu.Closed += OnMenuClosed;
        }), true);

        InitPreview();

        var root = new Grid();
        root.Children.Add(dock);
        root.Children.Add(_edge);
        return root;
    }

    private bool MenuOpen => _menu?.IsOpen == true;

    private void OnMenuClosed(object sender, RoutedEventArgs e) => UpdateTuck();

    /// <summary>The menu a right-click on this element opens, if any.</summary>
    public static ContextMenu? MenuAt(DependencyObject? element)
    {
        for (; element is Visual; element = VisualTreeHelper.GetParent(element))
            if (element is FrameworkElement { ContextMenu: { } menu }) return menu;
        return null;
    }

    private void StopTuckAway()
    {
        _coverCheck.Stop();
        _edgeRest.Stop();
        _leaveWatch.Stop();
        ClosePreview();
    }

    /// <summary>At most one check per interval, also while a window keeps moving.</summary>
    public void CheckCoveredSoon()
    {
        if (!_coverCheck.IsEnabled) _coverCheck.Start();
    }

    private void OnLeaveWatch()
    {
        bool inUse = MenuOpen || PreviewOpen || _holdOpen || _trayOverflowOpen || Mouse.LeftButton == MouseButtonState.Pressed || PointerInDock();
        if (inUse) { _ticksOutside = Math.Min(_ticksOutside, 0); return; }
        if (++_ticksOutside < LeaveTicks) return;
        _leaveWatch.Stop();
        _calledBack = false;
        UpdateTuck();
    }

    private void UpdateTuck()
    {
        if (_selfHwnd == IntPtr.Zero) return;
        bool covered = _hideWhenCovered && IsCovered();
        if (!covered) _calledBack = false;
        // A window that opens under the pointer must not take the dock away while it is in use.
        else if (!_tucked && !_calledBack && PointerInDock()) { _calledBack = true; _ticksOutside = 0; }
        if (_calledBack) _leaveWatch.Start();
        else _leaveWatch.Stop();

        bool tuck = covered && !_calledBack && !_holdOpen && !MenuOpen && !PreviewOpen && !_trayOverflowOpen && !_nativeTrayGuard;
        if (tuck != _tucked) SetTucked(tuck);
    }

    private void SetTucked(bool tuck)
    {
        _tucked = tuck;
        _outerHost.IsHitTestVisible = !tuck;
        _edge.IsHitTestVisible = tuck;
        _edge.Background = tuck ? EdgeFill : null;
        _edge.Margin = new Thickness(0, 0, 0, _replacingNativeTaskbar ? 0 : ShadowMarginBottom - 10.0);

        // No start values: a change of direction halfway continues from where the dock is.
        bool still = AuraMotion.ShouldReduceMotion;
        var ease = new CubicEase { EasingMode = tuck ? EasingMode.EaseIn : EasingMode.EaseOut };
        double drop = tuck && !still ? _capsule.ActualHeight + DockBottomGap : 0.0;
        _entranceShift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(drop, TimeSpan.FromMilliseconds(still ? 0 : tuck ? 190 : 260)) { EasingFunction = ease });
        _outerHost.BeginAnimation(OpacityProperty,
            new DoubleAnimation(tuck ? 0.0 : 1.0, TimeSpan.FromMilliseconds(tuck ? 190 : 140)) { EasingFunction = ease });
    }

    private bool IsCovered()
    {
        if (!TryGetDockRect(out PixelRect dock)) return false;
        foreach (IntPtr hwnd in _appWindows)
        {
            if (IsWindowVisible(hwnd) && !IsIconic(hwnd) && GetWindowRect(hwnd, out PixelRect r) && Covers(r, dock)) return true;
        }
        return false;
    }

    /// <summary>True when the window reaches into the dock's place, not just touches it with its invisible border.</summary>
    public static bool Covers(PixelRect window, PixelRect dock) =>
        Math.Min(window.Right, dock.Right) - Math.Max(window.Left, dock.Left) > MinOverlapPx &&
        Math.Min(window.Bottom, dock.Bottom) - Math.Max(window.Top, dock.Top) > MinOverlapPx;

    private bool PointerInDock()
    {
        if (!TryGetDockRect(out PixelRect dock) || !GetCursorPos(out PixelPoint p)) return false;
        // Down to the edge of the screen, so moving from the edge to the dock does not count as leaving it.
        return p.X >= dock.Left - MinOverlapPx && p.X <= dock.Right + MinOverlapPx && p.Y >= dock.Top - MinOverlapPx && p.Y <= dock.Bottom + 64;
    }

    /// <summary>The visible capsule in screen pixels, where it is when shown.</summary>
    private bool TryGetDockRect(out PixelRect rect)
    {
        if (!GetWindowRect(_selfHwnd, out rect) || rect.Right <= rect.Left) return false;
        var m = HwndSource.FromHwnd(_selfHwnd)?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
        rect.Left += (int)(ShadowMarginLeft * m.M11);
        rect.Right -= (int)(ShadowMarginRight * m.M11);
        rect.Top += (int)(ShadowMarginTop * m.M22);
        rect.Bottom -= (int)(ShadowMarginBottom * m.M22);
        return true;
    }
}
