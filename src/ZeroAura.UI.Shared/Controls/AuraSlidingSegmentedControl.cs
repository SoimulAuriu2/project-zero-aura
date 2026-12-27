using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.UI.Shared.Controls;

/// <summary>
/// Apple-design fluid sliding segmented control with critically damped X + Width springs
/// (dampingRatio 1.0, response 0.22s). Always redirects from the live presentation value so
/// rapid clicks glide smoothly without jumping or restarting. Supports both Pill (Apple segmented)
/// and Underline (minimal category tabs) variants.
/// </summary>
public sealed class AuraSlidingSegmentedControl : Grid
{
    public enum SegmentVariant { Pill, Underline }

    public static readonly DependencyProperty OptionLabelsProperty = DependencyProperty.Register(
        nameof(OptionLabels), typeof(string), typeof(AuraSlidingSegmentedControl),
        new PropertyMetadata(string.Empty, OnOptionsChanged));

    public static readonly DependencyProperty OptionValuesProperty = DependencyProperty.Register(
        nameof(OptionValues), typeof(string), typeof(AuraSlidingSegmentedControl),
        new PropertyMetadata(string.Empty, OnOptionsChanged));

    public static readonly DependencyProperty SelectedValueProperty = DependencyProperty.Register(
        nameof(SelectedValue), typeof(string), typeof(AuraSlidingSegmentedControl),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedValueChanged));

    public static readonly DependencyProperty VisualVariantProperty = DependencyProperty.Register(
        nameof(VisualVariant), typeof(SegmentVariant), typeof(AuraSlidingSegmentedControl),
        new PropertyMetadata(SegmentVariant.Pill, OnVariantChanged));

    public static readonly DependencyProperty ItemPaddingProperty = DependencyProperty.Register(
        nameof(ItemPadding), typeof(Thickness), typeof(AuraSlidingSegmentedControl),
        new PropertyMetadata(new Thickness(13, 6, 13, 6), OnOptionsChanged));

    public event Action<string>? SelectionChanged;

    private readonly Border _shell;
    private readonly Grid _inner;
    private readonly Border _thumb;
    private readonly TranslateTransform _thumbShift = new();
    private readonly StackPanel _buttonRow = new() { Orientation = Orientation.Horizontal };
    private readonly List<(Button Button, string Value, string Label)> _items = new();
    private readonly AuraSpringAnimator _xSpring;
    private readonly AuraSpringAnimator _wSpring;
    private bool _hasInitializedPosition;

    public AuraSlidingSegmentedControl()
    {
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;

        _thumb = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            IsHitTestVisible = false,
            RenderTransform = _thumbShift,
            Opacity = 0
        };

        _inner = new Grid();
        _inner.Children.Add(_thumb);
        _inner.Children.Add(_buttonRow);

        _shell = new Border { Child = _inner };
        Children.Add(_shell);

        _xSpring = new AuraSpringAnimator(0.0, x => _thumbShift.X = x, dampingRatio: 1.0, response: 0.22, epsilon: 0.12);
        _wSpring = new AuraSpringAnimator(0.0, w => _thumb.Width = Math.Max(0, w), dampingRatio: 1.0, response: 0.22, epsilon: 0.12);

        ApplyVariantVisuals();
        Loaded += (_, _) => Dispatcher.BeginInvoke(new Action(() => MoveThumbToSelected(instant: true)), System.Windows.Threading.DispatcherPriority.Loaded);
        SizeChanged += (_, _) => MoveThumbToSelected(instant: true);
    }

    public string OptionLabels
    {
        get => (string)GetValue(OptionLabelsProperty);
        set => SetValue(OptionLabelsProperty, value);
    }

    public string OptionValues
    {
        get => (string)GetValue(OptionValuesProperty);
        set => SetValue(OptionValuesProperty, value);
    }

    public string SelectedValue
    {
        get => (string)GetValue(SelectedValueProperty);
        set => SetValue(SelectedValueProperty, value);
    }

    public SegmentVariant VisualVariant
    {
        get => (SegmentVariant)GetValue(VisualVariantProperty);
        set => SetValue(VisualVariantProperty, value);
    }

    public Thickness ItemPadding
    {
        get => (Thickness)GetValue(ItemPaddingProperty);
        set => SetValue(ItemPaddingProperty, value);
    }

    private static void OnOptionsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AuraSlidingSegmentedControl ctrl) ctrl.RebuildItems();
    }

    private static void OnSelectedValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AuraSlidingSegmentedControl ctrl)
        {
            ctrl.UpdateButtonStyles();
            ctrl.MoveThumbToSelected(instant: !ctrl._hasInitializedPosition || AuraMotion.ShouldReduceMotion);
        }
    }

    private static void OnVariantChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AuraSlidingSegmentedControl ctrl)
        {
            ctrl.ApplyVariantVisuals();
            ctrl.RebuildItems();
        }
    }

    private void ApplyVariantVisuals()
    {
        if (VisualVariant == SegmentVariant.Pill)
        {
            _shell.CornerRadius = new CornerRadius(9);
            _shell.Padding = new Thickness(3);
            _shell.BorderThickness = new Thickness(1);
            _shell.SetResourceReference(Border.BackgroundProperty, "AuraSidebarBrush");
            _shell.SetResourceReference(Border.BorderBrushProperty, "AuraBorderHairlineBrush");

            _thumb.CornerRadius = new CornerRadius(6.5);
            _thumb.Height = double.NaN;
            _thumb.VerticalAlignment = VerticalAlignment.Stretch;
            _thumb.BorderThickness = new Thickness(1);
            _thumb.SetResourceReference(Border.BackgroundProperty, "AuraElevatedBrush");
            _thumb.SetResourceReference(Border.BorderBrushProperty, "AuraBorderStrongBrush");
        }
        else
        {
            _shell.CornerRadius = new CornerRadius(0);
            _shell.Padding = new Thickness(0, 0, 0, 1);
            _shell.BorderThickness = new Thickness(0, 0, 0, 1);
            _shell.Background = Brushes.Transparent;
            _shell.SetResourceReference(Border.BorderBrushProperty, "AuraBorderHairlineBrush");

            _thumb.CornerRadius = new CornerRadius(1.5);
            _thumb.Height = 2.5;
            _thumb.VerticalAlignment = VerticalAlignment.Bottom;
            _thumb.BorderThickness = new Thickness(0);
            _thumb.SetResourceReference(Border.BackgroundProperty, "AuraAccentBrush");
        }
    }

    private void RebuildItems()
    {
        _buttonRow.Children.Clear();
        _items.Clear();

        string[] labels = (OptionLabels ?? string.Empty).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim()).ToArray();
        string[] values = string.IsNullOrWhiteSpace(OptionValues)
            ? labels
            : OptionValues.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToArray();

        for (int i = 0; i < labels.Length; i++)
        {
            string label = labels[i];
            string value = i < values.Length ? values[i] : label;

            var btn = new Button
            {
                Content = label,
                FontSize = VisualVariant == SegmentVariant.Pill ? 12.5 : 13.0,
                Padding = VisualVariant == SegmentVariant.Pill ? ItemPadding : new Thickness(2, 6, 2, 9),
                Margin = VisualVariant == SegmentVariant.Pill ? new Thickness(0) : new Thickness(0, 0, 22, 0),
                Cursor = Cursors.Hand,
                FocusVisualStyle = null,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                RenderTransformOrigin = new Point(0.5, 0.5),
                Template = BuildCleanTemplate()
            };

            btn.PreviewMouseLeftButtonDown += (_, _) =>
            {
                if (!AuraMotion.ShouldReduceMotion && VisualVariant == SegmentVariant.Pill)
                {
                    var st = EnsureScaleTransform(btn);
                    st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.955, TimeSpan.FromMilliseconds(75)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                    st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.955, TimeSpan.FromMilliseconds(75)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                }
            };
            btn.PreviewMouseLeftButtonUp += (_, _) => RestoreScale(btn);
            btn.MouseLeave += (_, _) => RestoreScale(btn);

            btn.Click += (_, _) =>
            {
                bool changed = !string.Equals(SelectedValue, value, StringComparison.OrdinalIgnoreCase);
                SelectedValue = value;
                if (changed) SelectionChanged?.Invoke(value);
                else MoveThumbToSelected(instant: false);
            };

            _items.Add((btn, value, label));
            _buttonRow.Children.Add(btn);
        }

        UpdateButtonStyles();
        Dispatcher.BeginInvoke(new Action(() => MoveThumbToSelected(instant: true)), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static ScaleTransform EnsureScaleTransform(Button btn)
    {
        if (btn.RenderTransform is ScaleTransform s) return s;
        s = new ScaleTransform(1, 1);
        btn.RenderTransform = s;
        return s;
    }

    private static void RestoreScale(Button btn)
    {
        if (btn.RenderTransform is ScaleTransform st)
        {
            st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
    }

    private static ControlTemplate BuildCleanTemplate()
    {
        var tpl = new ControlTemplate(typeof(Button));
        var bd = new FrameworkElementFactory(typeof(Border));
        bd.Name = "Bd";
        bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        bd.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });

        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        bd.AppendChild(cp);
        tpl.VisualTree = bd;
        return tpl;
    }

    private void UpdateButtonStyles()
    {
        string sel = SelectedValue ?? string.Empty;
        foreach (var (btn, val, _) in _items)
        {
            bool active = string.Equals(val, sel, StringComparison.OrdinalIgnoreCase);
            btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium;
            btn.SetResourceReference(Control.ForegroundProperty, active ? "AuraInkPrimaryBrush" : "AuraInkSecondaryBrush");
        }
    }

    private void MoveThumbToSelected(bool instant)
    {
        if (!IsLoaded || _items.Count == 0) return;
        string sel = SelectedValue ?? string.Empty;
        int idx = _items.FindIndex(i => string.Equals(i.Value, sel, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) idx = 0;

        var targetBtn = _items[idx].Button;
        if (targetBtn.ActualWidth <= 0) return;

        Point origin = targetBtn.TranslatePoint(new Point(0, 0), _inner);
        double targetX = origin.X;
        double targetW = VisualVariant == SegmentVariant.Underline
            ? Math.Max(14, targetBtn.ActualWidth - targetBtn.Margin.Right * 0 + 0)
            : targetBtn.ActualWidth;

        // Exclude trailing margin visually for Underline variant (Margin is outside ActualWidth in WPF)
        _thumb.Opacity = 1.0;
        if (instant || !_hasInitializedPosition || AuraMotion.ShouldReduceMotion)
        {
            _xSpring.SnapTo(targetX);
            _wSpring.SnapTo(targetW);
            _hasInitializedPosition = true;
        }
        else
        {
            _xSpring.SetTarget(targetX);
            _wSpring.SetTarget(targetW);
        }
    }
}
