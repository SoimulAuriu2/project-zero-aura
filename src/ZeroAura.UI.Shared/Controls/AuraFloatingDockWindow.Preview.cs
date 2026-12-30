using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZeroAura.UI.Shared.Controls;

/// <summary>
/// Resting on an app with two or more windows shows a live picture of each above the dock, as the Windows taskbar does.
/// </summary>
public sealed partial class AuraFloatingDockWindow
{
    private const double ThumbWidth = 200;
    private const double ThumbHeight = 124;
    private static readonly SolidColorBrush CloseHoverBrush = CreateFrozenBrush(Color.FromRgb(0xC4, 0x2B, 0x1C)); // Windows' close red.

    [StructLayout(LayoutKind.Sequential)]
    private struct ThumbnailProperties
    {
        public int Flags;
        public PixelRect Destination, Source;
        public byte Opacity;
        public int Visible, SourceClientAreaOnly;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PixelSize
    {
        public int Width, Height;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmRegisterThumbnail(IntPtr destination, IntPtr source, out IntPtr thumbnail);

    [DllImport("dwmapi.dll")]
    private static extern int DwmUnregisterThumbnail(IntPtr thumbnail);

    [DllImport("dwmapi.dll")]
    private static extern int DwmQueryThumbnailSourceSize(IntPtr thumbnail, out PixelSize size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail, ref ThumbnailProperties properties);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private readonly DispatcherTimer _previewRest = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly DispatcherTimer _previewWatch = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly Dictionary<IntPtr, IntPtr> _thumbnails = new(); // window -> DWM thumbnail
    private DockItemState? _previewItem;
    private Window? _preview;
    private PixelRect _previewAnchor;
    private int _previewTicksOutside;

    private bool PreviewOpen => _preview != null;

    private void InitPreview()
    {
        _previewRest.Tick += (_, _) => { _previewRest.Stop(); ShowPreview(); };
        _previewWatch.Tick += (_, _) => OnPreviewWatch();
    }

    private void AttachPreview(DockItemState item)
    {
        item.Slot.MouseEnter += (_, _) =>
        {
            bool several = WindowsOf(item.MatchedRunningHwnd).Count > 1;
            ToolTipService.SetIsEnabled(item.Slot, !several); // The previews carry the titles.
            if (!several) return;
            _previewItem = item;
            _previewRest.Start();
        };
        item.Slot.MouseLeave += (_, _) => _previewRest.Stop();
        item.Slot.PreviewMouseDown += (_, _) => ClosePreview();
    }

    /// <summary>All windows of the app that owns this window.</summary>
    private List<(IntPtr Hwnd, string Title)> WindowsOf(IntPtr hwnd) =>
        hwnd == IntPtr.Zero
            ? new()
            : EnumerateGroupedRunningWindows().FirstOrDefault(g => g.Windows.Any(w => w.Hwnd == hwnd))?.Windows ?? new();

    private void ShowPreview()
    {
        var item = _previewItem;
        ClosePreview();
        if (item == null || !item.Slot.IsMouseOver || !TryGetDockRect(out PixelRect dock)) return;
        var windows = WindowsOf(item.MatchedRunningHwnd);
        if (windows.Count < 2) return;

        Point slotLeft = item.Slot.PointToScreen(new Point(0, 0));
        Point slotRight = item.Slot.PointToScreen(new Point(item.Slot.ActualWidth, 0));
        _previewAnchor = new PixelRect { Left = (int)slotLeft.X, Right = (int)slotRight.X, Top = dock.Top, Bottom = dock.Bottom };
        if (Screen is not { } area) return;
        var screen = area.Bounds; // In WPF units, one scale for all monitors.
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;

        var cards = new WrapPanel { MaxWidth = screen.Width - 32 };
        var places = new List<(IntPtr Hwnd, FrameworkElement Place)>();
        foreach (var (hwnd, title) in windows)
            cards.Children.Add(MakePreviewCard(hwnd, title, cards, places));

        var preview = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = slotLeft.X / scale,
            Top = dock.Top / scale - ThumbHeight - 60,
            // Not transparent: DWM thumbnails do not draw on a layered window.
            Background = CreateFrozenBrush(_isDark ? Color.FromRgb(0x1A, 0x1E, 0x28) : Color.FromRgb(0xF6, 0xF8, 0xFC)),
            Content = new Border { Padding = new Thickness(6), Child = cards }
        };
        _preview = preview;
        preview.SourceInitialized += (_, _) =>
        {
            IntPtr handle = new WindowInteropHelper(preview).Handle;
            // Drawn on the CPU, like the Dock: with the graphics card busy (a game or an editor) the window
            // came up empty, showing only the pictures Windows puts in it.
            if (HwndSource.FromHwnd(handle)?.CompositionTarget is { } target) target.RenderMode = RenderMode.SoftwareOnly;
            int round = 2;
            DwmSetWindowAttribute(handle, 33, ref round, sizeof(int));
        };
        preview.Show();
        preview.UpdateLayout();

        IntPtr self = new WindowInteropHelper(preview).Handle;
        double dpi = VisualTreeHelper.GetDpi(preview).DpiScaleX;
        var at = PlacePreview(_previewAnchor, (int)(preview.ActualWidth * dpi), (int)(preview.ActualHeight * dpi),
            (int)(screen.Left * dpi), (int)(screen.Right * dpi), (int)(8 * dpi));
        SetWindowPos(self, HwndTopmost, at.X, at.Y, 0, 0, SwpNoSize | SwpNoActivate);
        preview.UpdateLayout();
        dpi = VisualTreeHelper.GetDpi(preview).DpiScaleX;

        foreach (var (hwnd, place) in places)
        {
            if (DwmRegisterThumbnail(self, hwnd, out IntPtr thumb) != 0) continue;
            _thumbnails[hwnd] = thumb;
            DwmQueryThumbnailSourceSize(thumb, out PixelSize source);
            Point corner = place.TranslatePoint(new Point(0, 0), preview);
            var box = new PixelRect
            {
                Left = (int)(corner.X * dpi),
                Top = (int)(corner.Y * dpi),
                Right = (int)((corner.X + ThumbWidth) * dpi),
                Bottom = (int)((corner.Y + ThumbHeight) * dpi)
            };
            var properties = new ThumbnailProperties
            {
                Flags = 0x1 | 0x4 | 0x8, // destination, opacity, visible
                Destination = FitThumbnail(source.Width, source.Height, box),
                Opacity = 255,
                Visible = 1
            };
            DwmUpdateThumbnailProperties(thumb, ref properties);
        }

        _previewTicksOutside = 0;
        _previewWatch.Start();
    }

    private FrameworkElement MakePreviewCard(IntPtr hwnd, string title, Panel cards, List<(IntPtr, FrameworkElement)> places)
    {
        Brush ink = _isDark ? DarkTooltipInkBrush : LightTooltipInkBrush;
        Brush hover = _isDark ? DarkHoverPillBrush : LightHoverPillBrush;

        var close = new Button
        {
            Content = "✕",
            Width = 22,
            Height = 22,
            Foreground = ink,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Focusable = false,
            ToolTip = "Close window"
        };
        // A bare template: the standard button paints its own blue hover over any colour set here.
        var face = new FrameworkElementFactory(typeof(Border));
        face.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        face.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        var glyph = new FrameworkElementFactory(typeof(ContentPresenter));
        glyph.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        glyph.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        face.AppendChild(glyph);
        close.Template = new ControlTemplate(typeof(Button)) { VisualTree = face };
        close.MouseEnter += (_, _) => { close.Background = CloseHoverBrush; close.Foreground = Brushes.White; };
        close.MouseLeave += (_, _) => { close.Background = Brushes.Transparent; close.Foreground = ink; };

        var header = new DockPanel { Width = ThumbWidth, Margin = new Thickness(0, 0, 0, 4) };
        if (RefusesClose(hwnd)) close.Visibility = Visibility.Collapsed;
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 11.5,
            Foreground = ink,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        });

        var place = new Border { Width = ThumbWidth, Height = ThumbHeight };
        places.Add((hwnd, place));

        var card = new Border
        {
            Padding = new Thickness(6),
            CornerRadius = new CornerRadius(8),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Child = new StackPanel { Children = { header, place } }
        };
        card.MouseEnter += (_, _) => card.Background = hover;
        card.MouseLeave += (_, _) => card.Background = Brushes.Transparent;
        card.MouseLeftButtonUp += (_, _) =>
        {
            ClosePreview();
            BringToFront(hwnd);
        };
        close.Click += (_, _) =>
        {
            PostMessageW(hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
            // The window may ask to save first, so bring the previews down instead of guessing that it closed.
            ClosePreview();
            _fastEventDebounce.Stop();
            _fastEventDebounce.Start();
        };
        return card;
    }

    private void OnPreviewWatch()
    {
        if (_preview == null || !GetCursorPos(out PixelPoint p) ||
            !GetWindowRect(new WindowInteropHelper(_preview).Handle, out PixelRect r))
        {
            ClosePreview();
            return;
        }

        // From the top of the preview down to the dock, so crossing the gap does not count as leaving.
        bool onPreview = p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < _previewAnchor.Top;
        bool onIcon = p.X >= _previewAnchor.Left && p.X < _previewAnchor.Right && p.Y >= _previewAnchor.Top && p.Y < _previewAnchor.Bottom;
        if (onPreview || onIcon) _previewTicksOutside = 0;
        else if (++_previewTicksOutside >= 2) ClosePreview();
    }

    private void ClosePreview()
    {
        _previewRest.Stop();
        _previewWatch.Stop();
        foreach (IntPtr thumb in _thumbnails.Values) DwmUnregisterThumbnail(thumb);
        _thumbnails.Clear();
        var preview = _preview;
        if (preview == null) return;
        _preview = null;
        preview.Close();
        UpdateTuck();
    }

    /// <summary>The largest rectangle with the window's shape that fits the box, centred in it.</summary>
    public static PixelRect FitThumbnail(int width, int height, PixelRect box)
    {
        if (width <= 0 || height <= 0) return box;
        double scale = Math.Min((box.Right - box.Left) / (double)width, (box.Bottom - box.Top) / (double)height);
        int w = (int)(width * scale), h = (int)(height * scale);
        int left = box.Left + (box.Right - box.Left - w) / 2, top = box.Top + (box.Bottom - box.Top - h) / 2;
        return new PixelRect { Left = left, Top = top, Right = left + w, Bottom = top + h };
    }

    /// <summary>Top left corner of the previews: centred over the icon, above the dock, inside the screen.</summary>
    public static (int X, int Y) PlacePreview(PixelRect anchor, int width, int height, int screenLeft, int screenRight, int gap)
    {
        int x = (anchor.Left + anchor.Right - width) / 2;
        x = Math.Max(screenLeft + gap, Math.Min(x, screenRight - width - gap));
        return (x, anchor.Top - height - gap);
    }
}
