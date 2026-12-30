using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.UI.Shared.Controls;

/// <summary>
/// Frosted dark/light WPF tray menu popup replacing the legacy white WinForms ContextMenuStrip.
/// Opens above the cursor clamped to screen work area, shows live toggle indicators, and
/// dismisses instantly on Deactivated, Escape, or action click.
/// </summary>
public sealed class AuraTrayMenuWindow : Window
{
    private const double ShadowPad = 14.0;
    private const double MenuWidth = 228.0;

    private readonly Border _card;
    private readonly Grid _outer;
    private readonly TranslateTransform _shift = new(0, 8);
    private readonly StackPanel _itemsPanel;

    public AuraTrayMenuWindow(
        bool isDockOn,
        bool isWidgetsOn,
        bool isStartMenuOn,
        Action onOpen,
        Action onToggleLightDark,
        Action onToggleDock,
        Action onToggleWidgets,
        Action onToggleStartMenu,
        Action onQuit)
    {
        Title = "ZERO AURA Tray Menu";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        Color surface = TryFindResource("AuraSurfaceColor") is Color sc ? sc : Color.FromRgb(0x16, 0x1A, 0x24);
        Color accent = TryFindResource("AuraAccentColor") is Color ac ? ac : Color.FromRgb(0x82, 0xAC, 0xD9);
        Color ink = TryFindResource("AuraInkPrimaryColor") is Color ik ? ik : Color.FromRgb(0xF5, 0xF7, 0xFB);
        Color muted = TryFindResource("AuraInkSecondaryColor") is Color sk ? sk : Color.FromRgb(0xA6, 0xB2, 0xC6);
        bool isDark = (0.299 * surface.R + 0.587 * surface.G + 0.114 * surface.B) / 255.0 < 0.5;

        var cardBg = Frozen(Color.FromArgb(isDark ? (byte)238 : (byte)245, surface.R, surface.G, surface.B));
        var rim = Frozen(Color.FromArgb(isDark ? (byte)64 : (byte)48, isDark ? (byte)255 : (byte)15, isDark ? (byte)255 : (byte)23, isDark ? (byte)255 : (byte)42));
        var div = Frozen(Color.FromArgb(isDark ? (byte)36 : (byte)28, isDark ? (byte)255 : (byte)15, isDark ? (byte)255 : (byte)23, isDark ? (byte)255 : (byte)42));
        var hover = Frozen(Color.FromArgb(isDark ? (byte)28 : (byte)18, isDark ? (byte)255 : (byte)15, isDark ? (byte)255 : (byte)23, isDark ? (byte)255 : (byte)42));
        var dangerHover = Frozen(Color.FromArgb(46, 0xE0, 0x5C, 0x5C));
        var inkBrush = Frozen(ink);
        var mutedBrush = Frozen(muted);
        var accentBrush = Frozen(accent);
        var dangerBrush = Frozen(Color.FromRgb(0xEE, 0x7A, 0x7A));

        _itemsPanel = new StackPanel();
        _itemsPanel.Children.Add(MakeRow("Open ZERO AURA", isBold: true, inkBrush, hover, null, () => { CloseSafe(); onOpen(); }));
        _itemsPanel.Children.Add(new Border { Height = 1, Background = div, Margin = new Thickness(8, 4, 8, 4) });
        _itemsPanel.Children.Add(MakeRow("Toggle Light / Dark", false, inkBrush, hover, null, () => { CloseSafe(); onToggleLightDark(); }));
        _itemsPanel.Children.Add(MakeRow("Floating Dock", false, inkBrush, hover, isDockOn ? accentBrush : mutedBrush, () => { CloseSafe(); onToggleDock(); }, isDockOn));
        _itemsPanel.Children.Add(MakeRow("Desktop Widgets", false, inkBrush, hover, isWidgetsOn ? accentBrush : mutedBrush, () => { CloseSafe(); onToggleWidgets(); }, isWidgetsOn));
        _itemsPanel.Children.Add(MakeRow("Custom Start Menu", false, inkBrush, hover, isStartMenuOn ? accentBrush : mutedBrush, () => { CloseSafe(); onToggleStartMenu(); }, isStartMenuOn));
        _itemsPanel.Children.Add(new Border { Height = 1, Background = div, Margin = new Thickness(8, 4, 8, 4) });
        _itemsPanel.Children.Add(MakeRow("Quit ZERO AURA", false, dangerBrush, dangerHover, null, () => { CloseSafe(); onQuit(); }));

        var shadow = new DropShadowEffect
        {
            Color = Colors.Black,
            BlurRadius = 20,
            ShadowDepth = 6,
            Direction = 270,
            Opacity = isDark ? 0.50 : 0.22,
            RenderingBias = RenderingBias.Performance
        };
        shadow.Freeze();

        _card = new Border
        {
            Width = MenuWidth,
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            BorderBrush = rim,
            Background = cardBg,
            Padding = new Thickness(6),
            Child = _itemsPanel
        };

        _outer = new Grid
        {
            Margin = new Thickness(ShadowPad),
            RenderTransform = _shift,
            Opacity = 0.0
        };
        // On its own element: an Effect on the card would redraw the text through a blurry bitmap.
        _outer.Children.Add(new Border { Width = MenuWidth, CornerRadius = _card.CornerRadius, Background = cardBg, Effect = shadow });
        _outer.Children.Add(_card);
        Content = _outer;

        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { CloseSafe(); e.Handled = true; } };
        Deactivated += (_, _) => CloseSafe();
    }

    public void ShowAtCursorDip(Point cursorDip)
    {
        Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double w = DesiredSize.Width > 0 ? DesiredSize.Width : MenuWidth + ShadowPad * 2;
        double h = DesiredSize.Height > 0 ? DesiredSize.Height : 250;

        var work = SystemParameters.WorkArea;
        double left = Math.Max(work.Left + 6, Math.Min(work.Right - w - 6, cursorDip.X - w * 0.5));
        double top = cursorDip.Y - h + ShadowPad - 6;
        if (top < work.Top + 6) top = Math.Min(work.Bottom - h - 6, cursorDip.Y + 6);

        Left = left;
        Top = top;
        Show();
        Activate();

        if (AuraMotion.ShouldReduceMotion)
        {
            _shift.Y = 0;
            _outer.Opacity = 1.0;
        }
        else
        {
            var ease = new QuarticEase { EasingMode = EasingMode.EaseOut };
            _shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8.0, 0.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
            _outer.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(120)) { EasingFunction = ease });
        }
    }

    private bool _closing;

    // Closing a window deactivates it, which asks for a second close.
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        _closing = true;
        base.OnClosing(e);
    }

    private void CloseSafe()
    {
        try { if (IsLoaded && !_closing) Close(); } catch { }
    }

    private static Border MakeRow(string label, bool isBold, Brush fg, Brush hoverBg, Brush? dotBrush, Action onClick, bool isDotFilled = false)
    {
        var grid = new Grid();
        var tb = new TextBlock
        {
            Text = label,
            FontSize = 12.5,
            FontWeight = isBold ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = fg,
            VerticalAlignment = VerticalAlignment.Center
        };
        grid.Children.Add(tb);

        if (dotBrush != null)
        {
            var dot = new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = isDotFilled ? dotBrush : Brushes.Transparent,
                Stroke = dotBrush,
                StrokeThickness = isDotFilled ? 0 : 1.2,
                Opacity = isDotFilled ? 1.0 : 0.45,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            grid.Children.Add(dot);
        }

        var row = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 8, 12, 8),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Child = grid
        };
        row.MouseEnter += (_, _) => row.Background = hoverBg;
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        row.MouseLeftButtonUp += (_, _) => onClick();
        return row;
    }

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
