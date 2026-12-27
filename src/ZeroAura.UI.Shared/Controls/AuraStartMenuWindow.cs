using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using ZeroAura.Core.Models;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.UI.Shared.Controls;

/// <summary>
/// Customization options for the optional frosted-glass ZERO AURA Start Menu.
/// </summary>
public sealed class StartMenuAppearanceOptions
{
    public string Layout { get; set; } = "Balanced";
    public double GlassOpacity { get; set; } = 0.88;
    public bool ShowQuickFolders { get; set; } = true;
    public bool ShowAllApps { get; set; } = true;
}

/// <summary>
/// Optional frosted-glass Start Menu launcher matching ZERO AURA's Floating Dock material.
/// Scans installed apps asynchronously so pressing the Windows key opens in under 15 ms.
/// Features: live search with clear button, Compact/Balanced/Expanded sizing, live glass opacity,
/// toggleable quick folders and all-apps list, right-click Pin/Unpin synced to dock, user badge, and power menu.
/// </summary>
public sealed class AuraStartMenuWindow : Window
{
    private const double CornerRadiusPx = 22.0;
    private const double ShadowPad = 20.0;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LockWorkStation();

    [DllImport("powrprof.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetSuspendState([MarshalAs(UnmanagedType.Bool)] bool hibernate, [MarshalAs(UnmanagedType.Bool)] bool forceCritical, [MarshalAs(UnmanagedType.Bool)] bool disableWakeEvent);

    private readonly Border _card;
    private readonly Border _innerBevel;
    private readonly TextBox _searchBox;
    private readonly TextBlock _searchPlaceholder;
    private readonly TextBlock _searchClearBtn;
    private readonly StackPanel _pinnedSection;
    private readonly UniformGrid _pinnedGrid;
    private readonly TextBlock _appsHeading;
    private readonly TextBlock _loadingHint;
    private readonly ListBox _appsList;
    private readonly StackPanel _footerFolders;
    private readonly StackPanel _userBadge;
    private readonly TextBlock _userInitials;
    private readonly TextBlock _userNameText;
    private readonly Border _userAvatar;
    private readonly Border _powerButton;
    private readonly TranslateTransform _openShift = new(0, 12);
    private readonly Grid _outerHost;
    private readonly Action<List<AuraDockAppItem>>? _onPinnedAppsChanged;

    private List<AuraDockAppItem> _pinnedApps = new();
    private List<StartMenuAppEntry> _allApps = new();
    private bool _appsLoaded;
    private bool _appsLoading;
    private bool _isDark = true;
    private bool _reducedTransparency;
    private StartMenuAppearanceOptions _options = new();
    private Color _accentColor = Color.FromRgb(0x82, 0xAC, 0xD9);
    private Color _inkPrimary = Color.FromRgb(0xF5, 0xF7, 0xFB);
    private Color _inkSecondary = Color.FromRgb(0xB4, 0xBE, 0xCE);
    private Brush _hoverBrush = Brushes.Transparent;
    private DateTime _lastDeactivatedUtc = DateTime.MinValue;
    private double _menuWidth = 556.0;
    private double _menuHeight = 530.0;
    private int _pinnedColumns = 4;

    public AuraStartMenuWindow(
        IList<AuraDockAppItem>? pinnedApps = null,
        bool reducedTransparency = false,
        Action<List<AuraDockAppItem>>? onPinnedAppsChanged = null,
        StartMenuAppearanceOptions? options = null)
    {
        Title = "ZERO AURA Start Menu";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;

        _reducedTransparency = reducedTransparency;
        _onPinnedAppsChanged = onPinnedAppsChanged;
        if (options != null) _options = options;
        ApplyLayoutDimensions(_options.Layout);
        Width = _menuWidth + ShadowPad * 2;
        Height = _menuHeight + ShadowPad * 2;

        _pinnedApps = (pinnedApps != null && pinnedApps.Count > 0 ? pinnedApps : AuraTaskbarConfig.CreateDefaultPinnedApps())
            .Select(a => a.Clone()).ToList();

        var rootLayout = new Grid();
        rootLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rootLayout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        rootLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Top Search Pill with inline clear button
        var searchHost = new Border
        {
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 8, 10, 8),
            Margin = new Thickness(0, 0, 0, 14)
        };
        searchHost.Name = "SearchHost";
        var searchGrid = new Grid();
        searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var searchIcon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 9,2 A 7,7 0 1 0 9,16 A 7,7 0 1 0 9,2 M 14.2,14.2 L 19,19"),
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Width = 14,
            Height = 14,
            Stretch = Stretch.Uniform,
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        searchGrid.Children.Add(searchIcon);

        var tbLayer = new Grid();
        Grid.SetColumn(tbLayer, 1);
        _searchPlaceholder = new TextBlock
        {
            Text = "Search apps...",
            FontSize = 13.5,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        _searchBox = new TextBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontSize = 13.5,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        _searchClearBtn = new TextBlock
        {
            Text = "×",
            FontSize = 16,
            FontWeight = FontWeights.Medium,
            Padding = new Thickness(6, 0, 4, 1),
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand,
            Visibility = Visibility.Collapsed,
            ToolTip = "Clear search",
            Tag = "MutedLabel"
        };
        _searchBox.TextChanged += (_, _) =>
        {
            bool hasText = !string.IsNullOrEmpty(_searchBox.Text);
            _searchPlaceholder.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
            _searchClearBtn.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
            ApplyFilter();
        };
        tbLayer.Children.Add(_searchPlaceholder);
        tbLayer.Children.Add(_searchBox);
        searchGrid.Children.Add(tbLayer);

        _searchClearBtn.MouseLeftButtonUp += (_, e) =>
        {
            _searchBox.Text = string.Empty;
            _searchBox.Focus();
            e.Handled = true;
        };
        Grid.SetColumn(_searchClearBtn, 2);
        searchGrid.Children.Add(_searchClearBtn);

        searchHost.Child = searchGrid;
        rootLayout.Children.Add(searchHost);

        // Middle Content: Pinned Grid + Virtualized All Apps
        var midGrid = new Grid();
        midGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        midGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        midGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        _pinnedSection = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        _pinnedSection.Children.Add(new TextBlock { Text = "Pinned", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 0, 0, 8), Tag = "MutedLabel" });
        _pinnedGrid = new UniformGrid { Columns = _pinnedColumns };
        _pinnedSection.Children.Add(_pinnedGrid);
        midGrid.Children.Add(_pinnedSection);

        _appsHeading = new TextBlock { Text = "All apps", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 0, 0, 6), Tag = "MutedLabel" };
        Grid.SetRow(_appsHeading, 1);
        midGrid.Children.Add(_appsHeading);

        var appsLayer = new Grid();
        _loadingHint = new TextBlock
        {
            Text = "Loading apps...",
            FontSize = 12,
            Margin = new Thickness(8, 6, 0, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Visibility = Visibility.Collapsed,
            Tag = "MutedLabel"
        };
        _appsList = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FocusVisualStyle = null,
            ItemTemplate = BuildAppRowTemplate()
        };
        VirtualizingPanel.SetIsVirtualizing(_appsList, true);
        VirtualizingPanel.SetVirtualizationMode(_appsList, VirtualizationMode.Recycling);
        ScrollViewer.SetHorizontalScrollBarVisibility(_appsList, ScrollBarVisibility.Disabled);
        _appsList.ItemContainerStyle = BuildListItemStyle();
        _appsList.MouseLeftButtonUp += (_, _) => LaunchSelectedApp();
        _appsList.ContextMenuOpening += OnAppsListContextMenuOpening;
        appsLayer.Children.Add(_appsList);
        appsLayer.Children.Add(_loadingHint);
        Grid.SetRow(appsLayer, 2);
        midGrid.Children.Add(appsLayer);

        Grid.SetRow(midGrid, 1);
        rootLayout.Children.Add(midGrid);

        // Footer: User badge + Quick folders + Power button
        var footer = new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 10, 0, 0),
            Margin = new Thickness(0, 10, 0, 0)
        };
        var footerGrid = new Grid();
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftFooter = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _userAvatar = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            Margin = new Thickness(2, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        string rawUser = string.IsNullOrWhiteSpace(Environment.UserName) ? "User" : Environment.UserName.Trim();
        _userInitials = new TextBlock
        {
            Text = GetUserInitials(rawUser),
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        _userAvatar.Child = _userInitials;
        _userNameText = new TextBlock
        {
            Text = rawUser,
            FontSize = 11.5,
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
            Tag = "InkLabel"
        };
        _userBadge = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _userBadge.Children.Add(_userAvatar);
        _userBadge.Children.Add(_userNameText);
        leftFooter.Children.Add(_userBadge);

        _footerFolders = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        leftFooter.Children.Add(_footerFolders);
        footerGrid.Children.Add(leftFooter);

        _powerButton = new Border
        {
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(10, 6, 10, 6),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Power options"
        };
        var powerContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var powerGlyph = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 10,2 V 9 M 5.8,4.2 A 6.5,6.5 0 1 0 14.2,4.2"),
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            Width = 13,
            Height = 13,
            Stretch = Stretch.Uniform,
            Margin = new Thickness(0, 0, 6, 0)
        };
        powerContent.Children.Add(powerGlyph);
        powerContent.Children.Add(new TextBlock { Text = "Power", FontSize = 12, FontWeight = FontWeights.Medium, Tag = "InkLabel" });
        _powerButton.Child = powerContent;
        _powerButton.MouseEnter += (_, _) => _powerButton.Background = _hoverBrush;
        _powerButton.MouseLeave += (_, _) => _powerButton.Background = Brushes.Transparent;
        _powerButton.MouseLeftButtonUp += (_, _) =>
        {
            var menu = BuildPowerMenu();
            menu.PlacementTarget = _powerButton;
            menu.Placement = PlacementMode.Top;
            menu.IsOpen = true;
        };
        Grid.SetColumn(_powerButton, 1);
        footerGrid.Children.Add(_powerButton);
        footer.Child = footerGrid;
        Grid.SetRow(footer, 2);
        rootLayout.Children.Add(footer);

        // Layered glass card
        var cardLayer = new Grid();
        _innerBevel = new Border
        {
            CornerRadius = new CornerRadius(CornerRadiusPx - 1.0),
            Margin = new Thickness(1),
            BorderThickness = new Thickness(0, 1, 0, 0),
            IsHitTestVisible = false
        };
        cardLayer.Children.Add(_innerBevel);
        cardLayer.Children.Add(new Border { Padding = new Thickness(20, 18, 20, 14), Child = rootLayout });

        _card = new Border
        {
            Width = _menuWidth,
            Height = _menuHeight,
            CornerRadius = new CornerRadius(CornerRadiusPx),
            BorderThickness = new Thickness(1),
            Child = cardLayer
        };

        _outerHost = new Grid
        {
            Margin = new Thickness(ShadowPad),
            Background = Brushes.Transparent,
            RenderTransform = _openShift,
            Opacity = 0.0
        };
        _outerHost.Children.Add(_card);
        Content = _outerHost;

        PreviewKeyDown += OnPreviewKeyDown;
        Deactivated += (_, _) =>
        {
            _lastDeactivatedUtc = DateTime.UtcNow;
            if (IsVisible) Hide();
        };

        ApplyThemeStyle(_reducedTransparency, options: _options);
    }

    public static (double Width, double Height, int Columns) GetLayoutMetrics(string? layout) => (layout ?? "Balanced").ToLowerInvariant() switch
    {
        "compact" => (468.0, 460.0, 3),
        "expanded" => (656.0, 576.0, 5),
        _ => (556.0, 530.0, 4)
    };

    private void ApplyLayoutDimensions(string? layout)
    {
        var (w, h, cols) = GetLayoutMetrics(layout);
        _menuWidth = w;
        _menuHeight = h;
        _pinnedColumns = cols;
    }

    public void UpdatePinnedApps(IList<AuraDockAppItem> apps)
    {
        _pinnedApps = (apps != null && apps.Count > 0 ? apps : AuraTaskbarConfig.CreateDefaultPinnedApps())
            .Select(a => a.Clone()).ToList();
        RebuildPinnedGrid();
    }

    public void ApplyThemeStyle(bool reducedTransparency, string? fontFamily = null, StartMenuAppearanceOptions? options = null)
    {
        _reducedTransparency = reducedTransparency;
        if (options != null) _options = options;

        ApplyLayoutDimensions(_options.Layout);
        Width = _menuWidth + ShadowPad * 2;
        Height = _menuHeight + ShadowPad * 2;
        _card.Width = _menuWidth;
        _card.Height = _menuHeight;
        _pinnedGrid.Columns = _pinnedColumns;

        Color surface = TryFindResource("AuraSurfaceColor") is Color c ? c : Color.FromRgb(0x16, 0x1A, 0x24);
        _accentColor = TryFindResource("AuraAccentColor") is Color ac ? ac : Color.FromRgb(0x82, 0xAC, 0xD9);
        _inkPrimary = TryFindResource("AuraInkPrimaryColor") is Color ik ? ik : Color.FromRgb(0xF5, 0xF7, 0xFB);
        _inkSecondary = TryFindResource("AuraInkSecondaryColor") is Color sk ? sk : Color.FromRgb(0xB4, 0xBE, 0xCE);
        _isDark = (0.299 * surface.R + 0.587 * surface.G + 0.114 * surface.B) / 255.0 < 0.5;

        if (!string.IsNullOrWhiteSpace(fontFamily)) FontFamily = new FontFamily(fontFamily);

        double glassOpacity = Math.Max(0.35, Math.Min(1.0, _options.GlassOpacity));
        _card.Background = MakeGlassFill(_isDark, surface, reducedTransparency, glassOpacity);
        _card.BorderBrush = MakeGlassRim(_isDark);
        _innerBevel.BorderBrush = FrozenBrush(Color.FromArgb(_isDark ? (byte)36 : (byte)155, 255, 255, 255));
        _card.Effect = MakeShadow(_isDark);

        var inkBrush = FrozenBrush(_inkPrimary);
        var mutedBrush = FrozenBrush(_inkSecondary);
        var divBrush = FrozenBrush(Color.FromArgb(_isDark ? (byte)42 : (byte)30, _isDark ? (byte)255 : (byte)15, _isDark ? (byte)255 : (byte)23, _isDark ? (byte)255 : (byte)42));
        var searchBg = FrozenBrush(Color.FromArgb(_isDark ? (byte)28 : (byte)18, _isDark ? (byte)255 : (byte)15, _isDark ? (byte)255 : (byte)23, _isDark ? (byte)255 : (byte)42));

        _searchBox.Foreground = inkBrush;
        _searchBox.CaretBrush = FrozenBrush(_accentColor);
        _searchPlaceholder.Foreground = mutedBrush;
        _userAvatar.Background = FrozenBrush(Color.FromArgb(46, _accentColor.R, _accentColor.G, _accentColor.B));
        _userInitials.Foreground = FrozenBrush(_accentColor);

        if (_card.Child is Grid cardLayer && cardLayer.Children.Count > 1 &&
            cardLayer.Children[1] is Border pad && pad.Child is Grid rootLayout)
        {
            if (rootLayout.Children[0] is Border sh)
            {
                sh.Background = searchBg;
                sh.BorderBrush = divBrush;
                if (sh.Child is Grid sg && sg.Children[0] is System.Windows.Shapes.Path sp) sp.Stroke = mutedBrush;
            }
            if (rootLayout.Children[2] is Border ft) ft.BorderBrush = divBrush;
        }

        foreach (TextBlock tb in FindTagged<TextBlock>(_card, "MutedLabel")) tb.Foreground = mutedBrush;
        foreach (TextBlock tb in FindTagged<TextBlock>(_card, "InkLabel")) tb.Foreground = inkBrush;
        if (_powerButton.Child is StackPanel psp && psp.Children[0] is System.Windows.Shapes.Path pg) pg.Stroke = inkBrush;

        _hoverBrush = FrozenBrush(Color.FromArgb(_isDark ? (byte)28 : (byte)18, _isDark ? (byte)255 : (byte)15, _isDark ? (byte)255 : (byte)23, _isDark ? (byte)255 : (byte)42));
        _appsList.ItemContainerStyle = BuildListItemStyle();

        // Hide quick folders on Compact if desired; always show user badge cleanly when folders are hidden.
        bool showFolders = _options.ShowQuickFolders;
        _footerFolders.Visibility = showFolders ? Visibility.Visible : Visibility.Collapsed;
        _userBadge.Visibility = (!showFolders || _menuWidth >= 600) ? Visibility.Visible : Visibility.Collapsed;

        RebuildPinnedGrid();
        RebuildFooterFolders();
        ApplyFilter();
    }

    /// <summary>
    /// Pre-warms the installed apps catalog off the UI thread so the very first Windows-key tap is instant.
    /// </summary>
    public void PrewarmCatalogAsync()
    {
        if (_appsLoaded || _appsLoading) return;
        _appsLoading = true;
        Task.Run(() =>
        {
            List<StartMenuAppEntry> scanned;
            try { scanned = StartMenuAppCatalog.ScanInstalledApps(); }
            catch { scanned = new List<StartMenuAppEntry>(); }

            Dispatcher.BeginInvoke(new Action(() =>
            {
                _allApps = scanned;
                _appsLoaded = true;
                _appsLoading = false;
                _loadingHint.Visibility = Visibility.Collapsed;
                if (IsVisible) ApplyFilter();
            }));
        });
    }

    public void ToggleNearBottomCenter(double anchorBottomDip)
    {
        if (IsVisible)
        {
            Hide();
            return;
        }
        if ((DateTime.UtcNow - _lastDeactivatedUtc).TotalMilliseconds < 240)
        {
            return;
        }

        // Open immediately (<15ms); kick off async scan if catalog is not yet warmed.
        if (!_appsLoaded)
        {
            _loadingHint.Visibility = _options.ShowAllApps ? Visibility.Visible : Visibility.Collapsed;
            PrewarmCatalogAsync();
        }

        _searchBox.Text = string.Empty;
        ApplyFilter();

        var work = SystemParameters.WorkArea;
        Left = work.Left + (work.Width - Width) * 0.5;
        Top = Math.Max(work.Top + 10, anchorBottomDip - Height + ShadowPad - 10);

        Show();
        Activate();
        _searchBox.Focus();

        if (AuraMotion.ShouldReduceMotion)
        {
            _openShift.Y = 0;
            _outerHost.Opacity = 1.0;
        }
        else
        {
            var ease = new QuarticEase { EasingMode = EasingMode.EaseOut };
            _openShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12.0, 0.0, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease });
            _outerHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
        }
    }

    public void ReleaseCachedIcons()
    {
        foreach (var app in _allApps) app.UnloadIcon();
        _appsList.ItemsSource = null;
        _appsLoaded = false;
        _appsLoading = false;
    }

    private void ApplyFilter()
    {
        string q = _searchBox.Text ?? string.Empty;
        bool searching = !string.IsNullOrWhiteSpace(q);
        _pinnedSection.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;

        bool showApps = searching || _options.ShowAllApps;
        _appsHeading.Visibility = showApps ? Visibility.Visible : Visibility.Collapsed;
        _appsList.Visibility = showApps ? Visibility.Visible : Visibility.Collapsed;
        if (!showApps)
        {
            _loadingHint.Visibility = Visibility.Collapsed;
            return;
        }

        _appsHeading.Text = searching ? "Results" : "All apps";

        var filtered = StartMenuAppCatalog.FilterApps(_allApps, q);
        _appsList.ItemsSource = filtered;
        if (filtered.Count > 0) _appsList.SelectedIndex = 0;
        if (_appsLoaded) _loadingHint.Visibility = Visibility.Collapsed;
    }

    private void RebuildPinnedGrid()
    {
        _pinnedGrid.Children.Clear();
        var inkBrush = FrozenBrush(_inkPrimary);
        var hoverBg = FrozenBrush(Color.FromArgb(_isDark ? (byte)28 : (byte)18, _isDark ? (byte)255 : (byte)15, _isDark ? (byte)255 : (byte)23, _isDark ? (byte)255 : (byte)42));
        int maxPinned = _pinnedColumns * 2;

        foreach (var app in _pinnedApps.Take(maxPinned))
        {
            var captured = app;
            var tile = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(6, 10, 6, 8),
                Margin = new Thickness(2),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand
            };
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            BitmapSource? icon = ResolvePinnedIcon(app.TargetPath);
            if (icon != null)
            {
                var img = new Image { Source = icon, Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Center };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                sp.Children.Add(img);
            }
            sp.Children.Add(new TextBlock
            {
                Text = app.Name,
                FontSize = 11.5,
                Foreground = inkBrush,
                Margin = new Thickness(0, 6, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 104
            });
            tile.Child = sp;
            tile.MouseEnter += (_, _) => tile.Background = hoverBg;
            tile.MouseLeave += (_, _) => tile.Background = Brushes.Transparent;
            tile.MouseLeftButtonUp += (_, _) =>
            {
                Hide();
                LaunchTarget(captured.TargetPath, captured.Arguments);
            };

            var ctx = new ContextMenu();
            var unpinItem = new MenuItem { Header = $"Unpin {captured.Name} from Start & Dock" };
            unpinItem.Click += (_, _) =>
            {
                _pinnedApps.RemoveAll(p => string.Equals(p.TargetPath, captured.TargetPath, StringComparison.OrdinalIgnoreCase) &&
                                           string.Equals(p.Name, captured.Name, StringComparison.OrdinalIgnoreCase));
                RebuildPinnedGrid();
                _onPinnedAppsChanged?.Invoke(_pinnedApps.Select(a => a.Clone()).ToList());
            };
            ctx.Items.Add(unpinItem);
            tile.ContextMenu = ctx;

            _pinnedGrid.Children.Add(tile);
        }
    }

    private void OnAppsListContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (_appsList.SelectedItem is not StartMenuAppEntry entry)
        {
            e.Handled = true;
            return;
        }

        string target = entry.ShortcutPath ?? string.Empty;
        bool alreadyPinned = _pinnedApps.Any(p => string.Equals(p.Name, entry.Name, StringComparison.OrdinalIgnoreCase));

        var menu = new ContextMenu();
        var pinItem = new MenuItem { Header = alreadyPinned ? $"Unpin {entry.Name} from Start & Dock" : $"Pin {entry.Name} to Start & Dock" };
        pinItem.Click += (_, _) =>
        {
            if (alreadyPinned)
            {
                _pinnedApps.RemoveAll(p => string.Equals(p.Name, entry.Name, StringComparison.OrdinalIgnoreCase));
            }
            else if (!string.IsNullOrWhiteSpace(target))
            {
                _pinnedApps.Add(new AuraDockAppItem { Name = entry.Name, TargetPath = target });
            }
            RebuildPinnedGrid();
            _onPinnedAppsChanged?.Invoke(_pinnedApps.Select(a => a.Clone()).ToList());
        };
        menu.Items.Add(pinItem);

        if (!string.IsNullOrWhiteSpace(target) && File.Exists(target))
        {
            var openLoc = new MenuItem { Header = "Open file location" };
            openLoc.Click += (_, _) =>
            {
                Hide();
                try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{target}\"") { UseShellExecute = true }); } catch { }
            };
            menu.Items.Add(openLoc);
        }

        _appsList.ContextMenu = menu;
    }

    private void RebuildFooterFolders()
    {
        _footerFolders.Children.Clear();
        var inkBrush = FrozenBrush(_inkPrimary);
        var hoverBg = FrozenBrush(Color.FromArgb(_isDark ? (byte)28 : (byte)18, _isDark ? (byte)255 : (byte)15, _isDark ? (byte)255 : (byte)23, _isDark ? (byte)255 : (byte)42));

        var folders = new (string Label, string Target)[]
        {
            ("Home", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),
            ("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
            ("Downloads", System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")),
            ("Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)),
            ("Settings", "ms-settings:")
        };

        foreach (var (label, target) in folders)
        {
            string t = target;
            var btn = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(9, 5, 9, 5),
                Margin = new Thickness(0, 0, 4, 0),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                Child = new TextBlock { Text = label, FontSize = 11.5, Foreground = inkBrush }
            };
            btn.MouseEnter += (_, _) => btn.Background = hoverBg;
            btn.MouseLeave += (_, _) => btn.Background = Brushes.Transparent;
            btn.MouseLeftButtonUp += (_, _) =>
            {
                Hide();
                LaunchTarget(t, null);
            };
            _footerFolders.Children.Add(btn);
        }
    }

    private ContextMenu BuildPowerMenu()
    {
        var m = new ContextMenu();
        var lockItem = new MenuItem { Header = "Lock" };
        lockItem.Click += (_, _) => { Hide(); LockWorkStation(); };
        var sleepItem = new MenuItem { Header = "Sleep" };
        sleepItem.Click += (_, _) => { Hide(); SetSuspendState(false, false, false); };
        var restartItem = new MenuItem { Header = "Restart" };
        restartItem.Click += (_, _) => { Hide(); RunPowerCommand("/r /t 0"); };
        var shutdownItem = new MenuItem { Header = "Shut down" };
        shutdownItem.Click += (_, _) => { Hide(); RunPowerCommand("/s /t 0"); };
        m.Items.Add(lockItem);
        m.Items.Add(sleepItem);
        m.Items.Add(new Separator());
        m.Items.Add(restartItem);
        m.Items.Add(shutdownItem);
        return m;
    }

    private static string GetUserInitials(string userName)
    {
        var parts = userName.Split(new[] { ' ', '.', '_', '-' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2) return (char.ToUpperInvariant(parts[0][0]).ToString() + char.ToUpperInvariant(parts[1][0]));
        return userName.Length >= 1 ? char.ToUpperInvariant(userName[0]).ToString() : "U";
    }

    private static void RunPowerCommand(string args)
    {
        try
        {
            string exe = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "shutdown.exe");
            Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true });
        }
        catch { }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Hide();
            e.Handled = true;
        }
        else if (e.Key == Key.Down)
        {
            if (_appsList.Items.Count > 0)
            {
                _appsList.SelectedIndex = Math.Min(_appsList.Items.Count - 1, _appsList.SelectedIndex + 1);
                _appsList.ScrollIntoView(_appsList.SelectedItem);
            }
            e.Handled = true;
        }
        else if (e.Key == Key.Up)
        {
            if (_appsList.Items.Count > 0)
            {
                _appsList.SelectedIndex = Math.Max(0, _appsList.SelectedIndex - 1);
                _appsList.ScrollIntoView(_appsList.SelectedItem);
            }
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            LaunchSelectedApp();
            e.Handled = true;
        }
    }

    private void LaunchSelectedApp()
    {
        if (_appsList.SelectedItem is StartMenuAppEntry entry && !string.IsNullOrWhiteSpace(entry.ShortcutPath))
        {
            Hide();
            LaunchTarget(entry.ShortcutPath, null);
        }
    }

    private static void LaunchTarget(string target, string? args)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(target)) return;
            if (target.StartsWith(@"shell:AppsFolder\", StringComparison.OrdinalIgnoreCase))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", target) { UseShellExecute = true });
                return;
            }
            Process.Start(new ProcessStartInfo(target, args ?? string.Empty) { UseShellExecute = true });
        }
        catch { }
    }

    private static BitmapSource? ResolvePinnedIcon(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return NativeStockIconExtractor.GetStockIcon("explorer");
        if (target.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)) return NativeStockIconExtractor.GetStockIcon("explorer");
        if (target.Equals("ms-settings:", StringComparison.OrdinalIgnoreCase)) return NativeStockIconExtractor.GetStockIcon("settings");
        if (target.Equals("wt.exe", StringComparison.OrdinalIgnoreCase) || target.EndsWith("\\wt.exe", StringComparison.OrdinalIgnoreCase))
        {
            return NativeStockIconExtractor.GetShellItemIcon(@"shell:AppsFolder\Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", 64)
                ?? NativeStockIconExtractor.GetStockIcon("file-code");
        }
        return NativeStockIconExtractor.GetShellItemIcon(target, 64)
            ?? NativeStockIconExtractor.GetFileIcon(target)
            ?? NativeStockIconExtractor.GetStockIcon("file-generic");
    }

    private DataTemplate BuildAppRowTemplate()
    {
        var tpl = new DataTemplate(typeof(StartMenuAppEntry));
        var sp = new FrameworkElementFactory(typeof(StackPanel));
        sp.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        sp.SetValue(MarginProperty, new Thickness(6, 5, 6, 5));

        var img = new FrameworkElementFactory(typeof(Image));
        img.SetBinding(Image.SourceProperty, new System.Windows.Data.Binding("Icon"));
        img.SetValue(WidthProperty, 20.0);
        img.SetValue(HeightProperty, 20.0);
        img.SetValue(MarginProperty, new Thickness(0, 0, 12, 0));
        sp.AppendChild(img);

        var tb = new FrameworkElementFactory(typeof(TextBlock));
        tb.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Name"));
        tb.SetValue(TextBlock.FontSizeProperty, 13.0);
        tb.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        tb.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        sp.AppendChild(tb);

        tpl.VisualTree = sp;
        return tpl;
    }

    private Style BuildListItemStyle()
    {
        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(FocusVisualStyleProperty, null));
        style.Setters.Add(new Setter(ForegroundProperty, FrozenBrush(_inkPrimary)));
        style.Setters.Add(new Setter(CursorProperty, Cursors.Hand));
        var tpl = new ControlTemplate(typeof(ListBoxItem));
        var bd = new FrameworkElementFactory(typeof(Border));
        bd.Name = "RowBd";
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        bd.AppendChild(cp);
        tpl.VisualTree = bd;

        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, _hoverBrush, "RowBd"));
        tpl.Triggers.Add(hover);

        var sel = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        sel.Setters.Add(new Setter(Border.BackgroundProperty, FrozenBrush(Color.FromArgb(40, _accentColor.R, _accentColor.G, _accentColor.B)), "RowBd"));
        tpl.Triggers.Add(sel);

        style.Setters.Add(new Setter(TemplateProperty, tpl));
        return style;
    }

    private static IEnumerable<T> FindTagged<T>(DependencyObject root, string tag) where T : FrameworkElement
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T fe && Equals(fe.Tag, tag)) yield return fe;
            foreach (var sub in FindTagged<T>(child, tag)) yield return sub;
        }
    }

    private static SolidColorBrush FrozenBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Brush MakeGlassFill(bool isDark, Color surface, bool reducedTransparency, double opacity = 0.88)
    {
        if (reducedTransparency) return FrozenBrush(Color.FromArgb(246, surface.R, surface.G, surface.B));
        byte topAlpha = (byte)Math.Max(72, Math.Min(250, Math.Round(opacity * 255.0)));
        byte botAlpha = (byte)Math.Max(64, Math.Min(245, Math.Round(opacity * 242.0)));
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        if (isDark)
        {
            b.GradientStops.Add(new GradientStop(Color.FromArgb(topAlpha, (byte)Math.Min(255, surface.R + 10), (byte)Math.Min(255, surface.G + 12), (byte)Math.Min(255, surface.B + 16)), 0.0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(botAlpha, (byte)Math.Max(0, surface.R - 4), (byte)Math.Max(0, surface.G - 4), (byte)Math.Max(0, surface.B - 4)), 1.0));
        }
        else
        {
            b.GradientStops.Add(new GradientStop(Color.FromArgb(topAlpha, 255, 255, 255), 0.0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(botAlpha, 240, 244, 250), 1.0));
        }
        b.Freeze();
        return b;
    }

    private static LinearGradientBrush MakeGlassRim(bool isDark)
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        if (isDark)
        {
            b.GradientStops.Add(new GradientStop(Color.FromArgb(90, 255, 255, 255), 0.0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(28, 255, 255, 255), 0.45));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(16, 255, 255, 255), 1.0));
        }
        else
        {
            b.GradientStops.Add(new GradientStop(Color.FromArgb(220, 255, 255, 255), 0.0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(64, 145, 160, 185), 1.0));
        }
        b.Freeze();
        return b;
    }

    private static DropShadowEffect MakeShadow(bool isDark)
    {
        var eff = new DropShadowEffect
        {
            Color = isDark ? Colors.Black : Color.FromRgb(0x18, 0x22, 0x35),
            BlurRadius = 26,
            ShadowDepth = 8,
            Direction = 270,
            Opacity = isDark ? 0.50 : 0.20,
            RenderingBias = RenderingBias.Performance
        };
        eff.Freeze();
        return eff;
    }

    public static void RenderStartMenuCloseup(string outPath, bool isDark, Color accentColor, string? wallpaperPath = null)
    {
        const int width = 760;
        const int height = 620;
        const double previewW = 556.0;
        const double previewH = 502.0;
        var surface = isDark ? Color.FromRgb(0x16, 0x1A, 0x24) : Color.FromRgb(0xF6, 0xF8, 0xFC);
        var ink = isDark ? Color.FromRgb(0xF5, 0xF7, 0xFB) : Color.FromRgb(0x0F, 0x17, 0x2A);
        var muted = isDark ? Color.FromRgb(0xA6, 0xB2, 0xC6) : Color.FromRgb(0x47, 0x55, 0x69);

        var root = new Canvas { Width = width, Height = height };
        if (!string.IsNullOrWhiteSpace(wallpaperPath) && File.Exists(wallpaperPath))
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.UriSource = new Uri(wallpaperPath, UriKind.Absolute);
            bi.DecodePixelWidth = 1024;
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.EndInit();
            bi.Freeze();
            root.Children.Add(new Image { Source = bi, Width = width, Height = height, Stretch = Stretch.UniformToFill });
            root.Children.Add(new Rectangle { Width = width, Height = height, Fill = FrozenBrush(Color.FromArgb(isDark ? (byte)64 : (byte)32, 8, 12, 20)) });
        }

        var card = new Border
        {
            Width = previewW,
            Height = previewH,
            CornerRadius = new CornerRadius(CornerRadiusPx),
            BorderThickness = new Thickness(1),
            BorderBrush = MakeGlassRim(isDark),
            Background = MakeGlassFill(isDark, surface, false, 0.88),
            Effect = MakeShadow(isDark),
            Padding = new Thickness(20, 18, 20, 14)
        };
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var search = new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = FrozenBrush(Color.FromArgb(28, 255, 255, 255)),
            BorderBrush = FrozenBrush(Color.FromArgb(40, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 0, 16),
            Child = new TextBlock { Text = "Search apps...", FontSize = 13.5, Foreground = FrozenBrush(muted) }
        };
        layout.Children.Add(search);

        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = "Pinned", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = FrozenBrush(muted), Margin = new Thickness(4, 0, 0, 8) });
        var pinned = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 16) };
        foreach (var (name, key) in new[] { ("File Explorer", "explorer"), ("Settings", "settings"), ("Terminal", "wt.exe"), ("Browser", "network") })
        {
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(4, 8, 4, 8) };
            var ic = key == "wt.exe" ? ResolvePinnedIcon("wt.exe") : NativeStockIconExtractor.GetStockIcon(key);
            if (ic != null) sp.Children.Add(new Image { Source = ic, Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = name, FontSize = 11.5, Foreground = FrozenBrush(ink), Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Center });
            pinned.Children.Add(sp);
        }
        body.Children.Add(pinned);

        body.Children.Add(new TextBlock { Text = "All apps", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = FrozenBrush(muted), Margin = new Thickness(4, 0, 0, 8) });
        foreach (string appName in new[] { "Calculator", "Notepad", "Paint", "Task Manager", "Windows PowerShell" })
        {
            body.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 7, 10, 7),
                Background = appName == "Calculator" ? FrozenBrush(Color.FromArgb(40, accentColor.R, accentColor.G, accentColor.B)) : Brushes.Transparent,
                Child = new TextBlock { Text = appName, FontSize = 13, Foreground = FrozenBrush(ink) }
            });
        }
        Grid.SetRow(body, 1);
        layout.Children.Add(body);

        var footer = new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 0),
            BorderBrush = FrozenBrush(Color.FromArgb(38, 255, 255, 255)),
            Padding = new Thickness(0, 10, 0, 0)
        };
        var fg = new Grid();
        var leftFolders = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var avatar = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            Background = FrozenBrush(Color.FromArgb(46, accentColor.R, accentColor.G, accentColor.B)),
            Margin = new Thickness(0, 0, 8, 0),
            Child = new TextBlock { Text = "A", FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = FrozenBrush(accentColor), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        leftFolders.Children.Add(avatar);
        foreach (string f in new[] { "Home", "Documents", "Downloads", "Pictures", "Settings" })
        {
            leftFolders.Children.Add(new TextBlock { Text = f, FontSize = 11.5, Foreground = FrozenBrush(ink), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center });
        }
        fg.Children.Add(leftFolders);
        fg.Children.Add(new TextBlock { Text = "Power", FontSize = 12, FontWeight = FontWeights.Medium, Foreground = FrozenBrush(accentColor), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center });
        footer.Child = fg;
        Grid.SetRow(footer, 2);
        layout.Children.Add(footer);

        card.Child = layout;
        Canvas.SetLeft(card, (width - previewW) * 0.5);
        Canvas.SetTop(card, 22);
        root.Children.Add(card);

        var dock = AuraFloatingDockWindow.BuildShowcasePreview(isDark, accentColor);
        dock.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(dock, (width - dock.DesiredSize.Width) * 0.5);
        Canvas.SetTop(dock, height - dock.DesiredSize.Height - 16);
        root.Children.Add(dock);

        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(root);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath)!);
        using var fs = new FileStream(outPath, FileMode.Create, FileAccess.Write, FileShare.None);
        enc.Save(fs);
    }
}
