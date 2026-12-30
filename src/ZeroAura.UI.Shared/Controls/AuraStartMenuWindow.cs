using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Shapes;
using System.Windows.Threading;
using ZeroAura.Core.Design;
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
    public string WeatherCity { get; set; } = string.Empty;
}

/// <summary>
/// Airy two-pane Liquid Glass Start Menu powered by native Windows 11 DWM Acrylic blur
/// (DWMSBT_TRANSIENTWINDOW + DWMWCP_ROUND + WindowChrome), crisp Lucide 8-tooth Settings icons,
/// and an interruptible bottom-center spring animation.
/// Searches ALL installed apps (Win32 + UWP/Store via shell:AppsFolder) FIRST, then local &amp;
/// Windows Search indexed files/folders, then Settings and inline math.
/// </summary>
public sealed class AuraStartMenuWindow : Window
{
    private const double CornerRadiusPx = 18.0;
    private const double ShadowMargin = 24.0;
    private static readonly BlurEffect SharedGlassBlur = CreateSharedGlassBlur();
    private static readonly LinearGradientBrush SharedGlassRimDark = CreateGlassRim(true);
    private static readonly LinearGradientBrush SharedGlassRimLight = CreateGlassRim(false);
    private static readonly DropShadowEffect SharedShadowDark = CreateSoftShadow(true);
    private static readonly DropShadowEffect SharedShadowLight = CreateSoftShadow(false);

    private static BlurEffect CreateSharedGlassBlur()
    {
        var eff = new BlurEffect
        {
            Radius = 32,
            KernelType = KernelType.Gaussian,
            RenderingBias = RenderingBias.Performance
        };
        eff.Freeze();
        return eff;
    }

    private const string SettingsGearPath = "M 12,15 A 3,3 0 1 0 12,9 A 3,3 0 1 0 12,15 Z M 19.4,15 A 1.65,1.65 0 0 0 19.73,16.82 L 19.79,16.88 A 2,2 0 1 1 16.96,19.71 L 16.9,19.65 A 1.65,1.65 0 0 0 15.08,19.32 A 1.65,1.65 0 0 0 14.08,20.83 V 21 A 2,2 0 1 1 10.08,21 V 20.91 A 1.65,1.65 0 0 0 9,19.4 A 1.65,1.65 0 0 0 7.18,19.73 L 7.12,19.79 A 2,2 0 1 1 4.29,16.96 L 4.35,16.9 A 1.65,1.65 0 0 0 4.68,15.08 A 1.65,1.65 0 0 0 3.17,14.08 H 3 A 2,2 0 1 1 3,10.08 H 3.09 A 1.65,1.65 0 0 0 4.6,9 A 1.65,1.65 0 0 0 4.27,7.18 L 4.21,7.12 A 2,2 0 1 1 7.04,4.29 L 7.1,4.35 A 1.65,1.65 0 0 0 8.92,4.68 H 9 A 1.65,1.65 0 0 0 10,3.17 V 3 A 2,2 0 1 1 14,3 V 3.09 A 1.65,1.65 0 0 0 15,4.6 A 1.65,1.65 0 0 0 16.82,4.27 L 16.88,4.21 A 2,2 0 1 1 19.71,7.04 L 19.65,7.1 A 1.65,1.65 0 0 0 19.32,8.92 V 9 A 1.65,1.65 0 0 0 20.83,10 H 21 A 2,2 0 1 1 21,14 H 20.91 A 1.65,1.65 0 0 0 19.4,15 Z";

    private readonly Border _card;
    private readonly Grid _glassClipHost;
    private readonly Image _backdropImage;
    private readonly Border _readabilityTint;
    private readonly Border _glassTintLayer;
    private Color _rawInkSecondary;
    private bool _brightBackdrop;
    private readonly Border _innerBevel;
    private readonly Border _sidebarPanel;
    private readonly Grid _outerHost;
    // The shadow lives beside the card, not on it: an effect on the card would be redone with the whole menu on every
    // caret blink. Clipped to the outside so the see-through glass never shows it.
    private readonly Border _shadowCaster = new() { CornerRadius = new CornerRadius(CornerRadiusPx), Background = Brushes.Black };
    private readonly Grid _shadowHost = new() { IsHitTestVisible = false, CacheMode = new BitmapCache() };
    public const double OpenResponse = 0.26;
    // At this speed the stepped spring settles cleanly at 0.88; 1.0 would creep through the last pixels.
    public const double OpenDamping = 0.88;
    public const double OpenKick = 0.6 * 2.0 * Math.PI / OpenResponse;
    private const double OpenRise = 22.0; // must stay inside ShadowMargin, or the window cuts the bottom edge off
    private const double OpenShrink = 0.06;
    private readonly TranslateTransform _openShift = new(0, OpenRise);
    private readonly ScaleTransform _openScale = new(1.0 - OpenShrink, 1.0 - OpenShrink);
    private readonly AuraSpringAnimator _openSpring;
    private readonly AuraSpringAnimator _scrollSpring;
    private ScrollViewer? _resultsScrollViewer;
    private bool _scrollHooked;
    private readonly DispatcherTimer _idleEvictTimer;
    private double _dpiScaleX = 1.0;
    private double _dpiScaleY = 1.0;
    private bool _isClosing;
    private readonly DispatcherTimer _indexSearchTimer;
    private int _searchGen;
    private int _iconHydrateGen;
    private DateTime _lastWeatherRefreshUtc = DateTime.MinValue;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("shell32.dll", EntryPoint = "#261", CharSet = CharSet.Unicode)]
    private static extern void GetUserTilePath(string? username, uint whatever, System.Text.StringBuilder picpath, int maxLength);

    private readonly List<Border> _sideCards = new();
    private readonly List<System.Windows.Shapes.Path> _actionIconPaths = new();

    // Left sidebar elements
    private readonly Border _userAvatar;
    private readonly ImageBrush? _userAvatarBrush;
    private readonly Ellipse _onlineDot;
    private readonly TextBlock _userInitials;
    private readonly TextBlock _greetingText;
    private readonly TextBlock _subUserText;
    private readonly TextBlock _myDayTitle;
    private readonly Border _weatherPill;
    private readonly TextBlock _weatherPillText;
    private readonly TextBlock _myDayDateText;
    private readonly TextBlock _myDayTimeText;
    private readonly Border _calBtn;
    private readonly TextBlock _calBtnText;
    private readonly TextBlock _mediaHeading;
    private readonly StackPanel _eqBars;
    private bool _eqMoving;
    private readonly Border _mediaArtBorder;
    private readonly Image _mediaArtImage;
    private readonly TextBlock _mediaTitleText;
    private readonly TextBlock _mediaArtistText;
    private readonly Border _mediaProgTrack;
    private readonly Border _mediaProgressFill;
    private readonly DispatcherTimer _mediaTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    private TimeSpan _mediaDuration;
    private string? _mediaShownSource;
    private bool _seeking, _canSkipNext, _canSkipPrevious;
    private TimeSpan _mediaPosition;
    private string _artAppId = string.Empty, _iconAppId = string.Empty;
    private ImageSource? _appIcon;
    private TimeSpan? _seekTo;
    private DateTime _seekAt;
    private readonly System.Windows.Shapes.Ellipse _seekDot = new() { Width = 9, Height = 9, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Hidden, RenderTransform = new TranslateTransform() };
    private readonly System.Windows.Shapes.Path _mediaPlayGlyph;
    private readonly System.Windows.Shapes.Path _mediaNextGlyph, _mediaBackGlyph;
    private readonly StackPanel _quickLinksSection;
    private readonly TextBlock _quickLinksHeading;
    private readonly UniformGrid _quickLinksGrid;
    private readonly TextBlock _tasksHeading;
    private readonly StackPanel _tasksListPanel;
    private readonly TextBlock _plusLabel;
    private readonly TextBox _newTaskBox;
    private readonly TextBlock _newTaskPlaceholder;

    // Right pane elements
    private readonly Border _searchHost;
    private readonly System.Windows.Shapes.Path _searchIconPath;
    private readonly TextBox _searchBox;
    private readonly TextBlock _searchPlaceholder;
    private readonly TextBlock _searchClearBtn;
    private readonly StackPanel _categoryPillsPanel;
    private readonly Grid _defaultRightView;
    private readonly Grid _searchResultsView;
    private readonly TextBlock _pinnedHeading;
    private readonly TextBlock _allAppsToggleText;
    private readonly WrapPanel _pinnedGrid;
    private readonly Grid _recentSection;
    private readonly TextBlock _recentHeading;
    private readonly TextBlock _seeAllText;
    private readonly UniformGrid _recentGrid;
    private readonly TextBlock _resultsHeading;
    private readonly TextBlock _backBtnText;
    private readonly TextBlock _loadingHint;
    private readonly ListBox _resultsList;

    // Footer elements
    private readonly Border _footerBorder;
    private readonly StackPanel _footerLeftIcons;
    private readonly StackPanel _powerIconsPanel;
    private readonly Border _powerDivider;
    private readonly Border _powerConfirmPill;
    private readonly TextBlock _powerConfirmLabel;
    private readonly TextBlock _powerCancelText;
    private readonly Border _powerConfirmActionBtn;
    private readonly TextBlock _powerConfirmActionText;
    private string _pendingPowerAction = string.Empty;

    private readonly Action<List<AuraDockAppItem>>? _onPinnedAppsChanged;
    private readonly Action? _onOpenPersonalization;

    private List<AuraDockAppItem> _pinnedApps = new();
    private List<StartMenuAppEntry> _allApps = new();
    private List<RecentFileEntry> _recentFiles = new();
    private List<RecentFileEntry> _userFiles = new();
    private static List<StartTaskItem> _tasks => DailyData.Tasks;
    private bool _catalogLoaded;
    private bool _catalogLoading;
    private bool _showingAllApps;
    private string _activeCategory = "All";
    private bool _isDark = true;
    private bool _reducedTransparency;
    private string _lastMediaTrackKey = string.Empty;
    private byte[]? _artBytes;
    private StartMenuAppearanceOptions _options = new();

    private Color _surfaceColor = Color.FromRgb(0x14, 0x18, 0x22);
    private Color _accentColor = Color.FromRgb(0x82, 0xAC, 0xD9);
    private Color _inkPrimary = Color.FromRgb(0xF5, 0xF7, 0xFB);
    private Color _inkSecondary = Color.FromRgb(0xA9, 0xB5, 0xC9);
    private Brush _hoverBrush = Brushes.Transparent;
    private Brush _cardFillBrush = Brushes.Transparent;
    private Brush _cardRimBrush = Brushes.Transparent;
    private Brush _pillBgBrush = Brushes.Transparent;
    private Brush _accentSoftBrush = Brushes.Transparent;
    private DateTime _lastDeactivatedUtc = DateTime.MinValue;
    private DateTime _catalogLoadedUtc = DateTime.MinValue;
    private string? _resultsQuery;

    private double _menuWidth = 824.0;
    private double _menuHeight = 588.0;
    private int _pinnedColumns = 4;

    public AuraStartMenuWindow(
        IList<AuraDockAppItem>? pinnedApps = null,
        bool reducedTransparency = false,
        Action<List<AuraDockAppItem>>? onPinnedAppsChanged = null,
        StartMenuAppearanceOptions? options = null,
        Action? onOpenPersonalization = null)
    {
        Title = "ZERO AURA Start Menu";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        // Whole pixels and pixel-fitted letters, as in the other menus. Fixed: Auto lets text go soft whenever something moves.
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        TextOptions.SetTextHintingMode(this, TextHintingMode.Fixed);
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;

        _openSpring = new AuraSpringAnimator(0.0, OnOpenSpringFrame, dampingRatio: 1.0, response: OpenResponse, epsilon: 0.004);
        _scrollSpring = new AuraSpringAnimator(0.0, v => _resultsScrollViewer?.ScrollToVerticalOffset(v), dampingRatio: 1.0, response: 0.15, epsilon: 0.5);

        _idleEvictTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
        _idleEvictTimer.Tick += (_, _) =>
        {
            _idleEvictTimer.Stop();
            if (IsVisible) return;
            EvictIdleBitmaps();
            DesktopOcclusionMonitor.TrimWorkingSet();
        };

        _reducedTransparency = reducedTransparency;
        _onPinnedAppsChanged = onPinnedAppsChanged;
        _onOpenPersonalization = onOpenPersonalization;
        if (options != null) _options = options;

        ApplyLayoutDimensions(_options.Layout);
        Width = _menuWidth + ShadowMargin * 2.0;
        Height = _menuHeight + ShadowMargin * 2.0;

        _pinnedApps = (pinnedApps != null && pinnedApps.Count > 0 ? pinnedApps : AuraTaskbarConfig.CreateDefaultPinnedApps())
            .Select(a => a.Clone()).ToList();
        DailyData.Changed += RebuildTasksUI;
        Closed += (_, _) => DailyData.Changed -= RebuildTasksUI;

        _indexSearchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _indexSearchTimer.Tick += (_, _) =>
        {
            _indexSearchTimer.Stop();
            TriggerLiveWindowsIndexSearch();
        };

        var mainGrid = new Grid();
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var panesGrid = new Grid();
        panesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(266, GridUnitType.Pixel) });
        panesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // ==================== LEFT SIDEBAR ====================
        _sidebarPanel = new Border
        {
            BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(24, 22, 20, 16)
        };
        var sideStack = new StackPanel();

        // 1. Profile Greeting Header
        var profileRow = new Grid { Margin = new Thickness(0, 0, 0, 18) };
        profileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        profileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        profileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var avatarWrap = new Grid { Width = 40, Height = 40, Margin = new Thickness(0, 0, 12, 0) };
        _userAvatar = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(20) };
        string rawUser = string.IsNullOrWhiteSpace(Environment.UserName) ? "User" : Environment.UserName.Trim();
        _userInitials = new TextBlock
        {
            Text = GetUserInitials(rawUser),
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        BitmapSource? accountPic = TryLoadWindowsAccountPicture();
        if (accountPic != null)
        {
            _userAvatarBrush = new ImageBrush(accountPic) { Stretch = Stretch.UniformToFill };
            _userAvatarBrush.Freeze();
            _userAvatar.Background = _userAvatarBrush;
            _userInitials.Visibility = Visibility.Collapsed;
        }
        _userAvatar.Child = _userInitials;
        avatarWrap.Children.Add(_userAvatar);
        _onlineDot = new Ellipse
        {
            Width = 9,
            Height = 9,
            Fill = FrozenBrush(Color.FromRgb(0x34, 0xD3, 0x99)),
            StrokeThickness = 1.5,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom
        };
        avatarWrap.Children.Add(_onlineDot);
        profileRow.Children.Add(avatarWrap);

        var greetStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _greetingText = new TextBlock { Text = BuildGreeting(rawUser), FontSize = 14.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        _subUserText = new TextBlock { Text = Environment.MachineName, FontSize = 11, Opacity = 0.8 };
        greetStack.Children.Add(_greetingText);
        greetStack.Children.Add(_subUserText);
        Grid.SetColumn(greetStack, 1);
        profileRow.Children.Add(greetStack);

        var gearBtn = MakeIconButton(SettingsGearPath, "Personalization settings", () =>
        {
            HideImmediate();
            if (_onOpenPersonalization != null) _onOpenPersonalization();
            else LaunchTarget("ms-settings:personalization", null);
        });
        Grid.SetColumn(gearBtn, 2);
        profileRow.Children.Add(gearBtn);
        sideStack.Children.Add(profileRow);

        // 2. My Day (real date, live time, weather)
        var myDayCard = MakeSidebarCard();
        var myDayInner = new StackPanel();
        var myDayHead = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        myDayHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        myDayHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _myDayTitle = new TextBlock { Text = "Today", FontSize = 11.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        myDayHead.Children.Add(_myDayTitle);
        _weatherPill = new Border
        {
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(8, 2.5, 8, 2.5),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0)
        };
        _weatherPillText = new TextBlock { Text = "Weather", FontSize = 10, TextTrimming = TextTrimming.CharacterEllipsis };
        _weatherPill.Child = _weatherPillText;
        Grid.SetColumn(_weatherPill, 1);
        myDayHead.Children.Add(_weatherPill);
        myDayInner.Children.Add(myDayHead);

        var dayRow = new Grid();
        dayRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        dayRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var dayTextStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _myDayDateText = new TextBlock { Text = DateTime.Now.ToString("dddd, MMM d"), FontSize = 12.5, FontWeight = FontWeights.Medium };
        _myDayTimeText = new TextBlock { Text = DateTime.Now.ToString("HH:mm"), FontSize = 11, Margin = new Thickness(0, 1, 0, 0) };
        dayTextStack.Children.Add(_myDayDateText);
        dayTextStack.Children.Add(_myDayTimeText);
        dayRow.Children.Add(dayTextStack);

        _calBtnText = new TextBlock { Text = "Calendar", FontSize = 10.5, FontWeight = FontWeights.Medium };
        _calBtn = new Border
        {
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(9, 4, 9, 4),
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand,
            Child = _calBtnText
        };
        _calBtn.MouseEnter += (_, _) => _calBtn.Background = _hoverBrush;
        _calBtn.MouseLeave += (_, _) => _calBtn.Background = _accentSoftBrush;
        _calBtn.MouseLeftButtonUp += (_, _) => { Hide(); LaunchTarget("outlookcal:", null); };
        Grid.SetColumn(_calBtn, 1);
        dayRow.Children.Add(_calBtn);
        myDayInner.Children.Add(dayRow);
        myDayCard.Child = myDayInner;
        sideStack.Children.Add(myDayCard);

        // 3. Now Playing
        var mediaCard = MakeSidebarCard();
        var mediaInner = new StackPanel();
        var mediaHead = new Grid { Margin = new Thickness(0, 0, 0, 9) };
        _mediaHeading = new TextBlock { Text = "Now Playing", FontSize = 11.5, FontWeight = FontWeights.SemiBold };
        mediaHead.Children.Add(_mediaHeading);
        _eqBars = new StackPanel { Orientation = Orientation.Horizontal, Height = 10, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        foreach (double height in new[] { 5.4, 9.4, 3.4, 7.4 })
            _eqBars.Children.Add(new Border { Width = 1.4, Height = height, CornerRadius = new CornerRadius(0.7), Margin = new Thickness(0.8, 0, 0.8, 0), VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform() });
        mediaHead.Children.Add(_eqBars);
        IsVisibleChanged += (_, _) => { if (!IsVisible) MoveBars(false); };
        mediaInner.Children.Add(mediaHead);

        var mediaBody = new Grid();
        mediaBody.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        mediaBody.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        mediaBody.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _mediaArtBorder = new Border
        {
            Width = 38,
            Height = 38,
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(0, 0, 10, 0),
            ClipToBounds = true
        };
        _mediaArtImage = new Image { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(_mediaArtImage, BitmapScalingMode.HighQuality);
        _mediaArtBorder.Child = _mediaArtImage;
        mediaBody.Children.Add(_mediaArtBorder);

        var trackStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        _mediaTitleText = new TextBlock { Text = "Idle", FontSize = 12, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis };
        _mediaArtistText = new TextBlock { Text = "No active media", FontSize = 10.5, TextTrimming = TextTrimming.CharacterEllipsis };
        _mediaProgTrack = new Border { Height = 2.5, CornerRadius = new CornerRadius(1.25), Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
        _mediaProgressFill = new Border { Height = 2.5, CornerRadius = new CornerRadius(1.25), Width = 0, HorizontalAlignment = HorizontalAlignment.Left };
        _mediaProgTrack.Child = _mediaProgressFill;
        trackStack.Children.Add(_mediaTitleText);
        trackStack.Children.Add(_mediaArtistText);
        // The line is too thin to grab, so a taller clear strip around it takes the mouse.
        var seekBar = new Border { Height = 14, Margin = new Thickness(0, 1, 0, -4), Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = new Grid { Children = { _mediaProgTrack, _seekDot } }, ToolTip = "Drag to seek" };
        _mediaProgTrack.Margin = new Thickness(0);
        _mediaProgTrack.VerticalAlignment = VerticalAlignment.Center;
        seekBar.MouseLeftButtonDown += (_, e) => { if (_mediaDuration > TimeSpan.Zero && seekBar.CaptureMouse()) { _seeking = true; ShowSeek(e.GetPosition(_mediaProgTrack).X); e.Handled = true; } };
        seekBar.MouseMove += (_, e) => { if (_seeking) ShowSeek(e.GetPosition(_mediaProgTrack).X); };
        seekBar.MouseLeftButtonUp += async (_, e) =>
        {
            if (!_seeking) return;
            var target = TimeSpan.FromTicks((long)(_mediaDuration.Ticks * ShowSeek(e.GetPosition(_mediaProgTrack).X)));
            seekBar.ReleaseMouseCapture();
            e.Handled = true;
            await SeekAsync(target);
            await RefreshMediaAsync();
        };
        seekBar.LostMouseCapture += (_, _) => _seeking = false;
        _mediaTimer.Tick += async (_, _) =>
        {
            if (!IsVisible) _mediaTimer.Stop();
            else await RefreshMediaAsync();
        };
        Grid.SetColumn(trackStack, 1);
        mediaBody.Children.Add(trackStack);

        var mediaBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _mediaPlayGlyph = new System.Windows.Shapes.Path { Data = Geometry.Parse("M 3,2 L 10,6 L 3,10 Z"), Width = 10, Height = 10, Stretch = Stretch.Uniform };
        var playBtn = WrapSmallMediaBtn(_mediaPlayGlyph, "Play / Pause", async () =>
        {
            await Task.Run(() => WindowsMediaSessionReader.TryTogglePlayPause());
            await RefreshMediaAsync();
        });
        _mediaNextGlyph = new System.Windows.Shapes.Path { Data = Geometry.Parse("M 2,2 L 8,6 L 2,10 Z M 9,2 V 10"), StrokeThickness = 1.4, Width = 10, Height = 10, Stretch = Stretch.Uniform };
        var nextBtn = WrapSmallMediaBtn(_mediaNextGlyph, "Next track, or 10 seconds ahead", async () =>
        {
            if (_canSkipNext) await Task.Run(() => WindowsMediaSessionReader.TrySkipNext());
            else if (_mediaDuration > TimeSpan.Zero) await SeekAsync(TimeSpan.FromTicks(Math.Min(_mediaDuration.Ticks, (_mediaPosition + TimeSpan.FromSeconds(10)).Ticks)));
            await RefreshMediaAsync();
        });
        _mediaBackGlyph = new System.Windows.Shapes.Path { Data = Geometry.Parse("M 9,2 L 3,6 L 9,10 Z M 2,2 V 10"), StrokeThickness = 1.4, Width = 10, Height = 10, Stretch = Stretch.Uniform };
        var backBtn = WrapSmallMediaBtn(_mediaBackGlyph, "Previous track, 10 seconds back, or start over", async () =>
        {
            if (_canSkipPrevious) await Task.Run(() => WindowsMediaSessionReader.TrySkipPrevious());
            // Without a length the position is unknown too, and starting over still works.
            else await SeekAsync(_mediaDuration > TimeSpan.Zero ? TimeSpan.FromTicks(Math.Max(0, (_mediaPosition - TimeSpan.FromSeconds(10)).Ticks)) : TimeSpan.Zero);
            await RefreshMediaAsync();
        });
        mediaBtns.Children.Add(backBtn);
        mediaBtns.Children.Add(playBtn);
        mediaBtns.Children.Add(nextBtn);
        Grid.SetColumn(mediaBtns, 2);
        mediaBody.Children.Add(mediaBtns);
        mediaInner.Children.Add(mediaBody);
        mediaInner.Children.Add(seekBar); // across the whole card: beside the buttons it was too short to drag
        mediaCard.Child = mediaInner;
        sideStack.Children.Add(mediaCard);

        // 4. Quick Links (borderless whisper-hover rows)
        _quickLinksSection = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
        _quickLinksHeading = new TextBlock { Text = "Places", FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 0, 0, 6) };
        _quickLinksSection.Children.Add(_quickLinksHeading);
        _quickLinksGrid = new UniformGrid { Columns = 2 };
        _quickLinksSection.Children.Add(_quickLinksGrid);
        sideStack.Children.Add(_quickLinksSection);

        // 5. Real user tasks (empty by default, zero AI placeholder tasks)
        var tasksSection = new StackPanel { Margin = new Thickness(4, 0, 0, 0) };
        _tasksHeading = new TextBlock { Text = "Tasks", FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 0, 0, 6) };
        tasksSection.Children.Add(_tasksHeading);
        _tasksListPanel = new StackPanel();
        tasksSection.Children.Add(_tasksListPanel);

        var addTaskRow = new Grid { Margin = new Thickness(4, 4, 0, 0) };
        addTaskRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        addTaskRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _plusLabel = new TextBlock { Text = "+", FontSize = 13, FontWeight = FontWeights.Medium, Margin = new Thickness(0, -1, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        addTaskRow.Children.Add(_plusLabel);
        var taskTbHost = new Grid();
        _newTaskPlaceholder = new TextBlock { Text = "Add a task", FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        _newTaskBox = new TextBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontSize = 11.5,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        _newTaskBox.TextChanged += (_, _) => _newTaskPlaceholder.Visibility = string.IsNullOrEmpty(_newTaskBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        _newTaskBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(_newTaskBox.Text))
            {
                _tasks.Add(new StartTaskItem { Text = _newTaskBox.Text.Trim(), Done = false });
                _newTaskBox.Text = string.Empty;
                DailyData.SaveTasks();
                e.Handled = true;
            }
        };
        taskTbHost.Children.Add(_newTaskPlaceholder);
        taskTbHost.Children.Add(_newTaskBox);
        Grid.SetColumn(taskTbHost, 1);
        addTaskRow.Children.Add(taskTbHost);
        tasksSection.Children.Add(addTaskRow);
        sideStack.Children.Add(tasksSection);

        _sidebarPanel.Child = sideStack;
        Grid.SetColumn(_sidebarPanel, 0);
        panesGrid.Children.Add(_sidebarPanel);

        // ==================== RIGHT MAIN PANE ====================
        var rightPane = new Grid { Margin = new Thickness(28, 22, 28, 16) };
        rightPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rightPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rightPane.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        _searchHost = new Border
        {
            Height = 40,
            CornerRadius = new CornerRadius(20),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(15, 0, 10, 0),
            Margin = new Thickness(0, 0, 0, 14)
        };
        var searchGrid = new Grid();
        searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _searchIconPath = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 9,2 A 7,7 0 1 0 9,16 A 7,7 0 1 0 9,2 M 14.2,14.2 L 19,19"),
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Width = 14,
            Height = 14,
            Stretch = Stretch.Uniform,
            Margin = new Thickness(0, 0, 11, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        searchGrid.Children.Add(_searchIconPath);

        var tbLayer = new Grid();
        Grid.SetColumn(tbLayer, 1);
        _searchPlaceholder = new TextBlock
        {
            Text = "Search apps or files...",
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
            FontSize = 17,
            FontWeight = FontWeights.Normal,
            Padding = new Thickness(6, 0, 4, 1),
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand,
            Visibility = Visibility.Collapsed,
            ToolTip = "Clear search"
        };
        _searchBox.TextChanged += (_, _) =>
        {
            if (_outerHost?.CacheMode != null && !_isClosing) _outerHost.CacheMode = null;
            bool hasText = !string.IsNullOrEmpty(_searchBox.Text);
            _searchPlaceholder.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
            _searchClearBtn.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
            if (hasText) _showingAllApps = false;
            UpdateRightPaneView();
            _indexSearchTimer.Stop();
            if (hasText && _searchBox.Text.Trim().Length >= 2)
            {
                _indexSearchTimer.Start();
            }
        };
        _searchClearBtn.MouseLeftButtonUp += (_, e) =>
        {
            _searchBox.Text = string.Empty;
            _searchBox.Focus();
            e.Handled = true;
        };
        tbLayer.Children.Add(_searchPlaceholder);
        tbLayer.Children.Add(_searchBox);
        searchGrid.Children.Add(tbLayer);
        Grid.SetColumn(_searchClearBtn, 2);
        searchGrid.Children.Add(_searchClearBtn);
        _searchHost.Child = searchGrid;
        rightPane.Children.Add(_searchHost);

        _categoryPillsPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 18) };
        Grid.SetRow(_categoryPillsPanel, 1);
        rightPane.Children.Add(_categoryPillsPanel);

        // Default Right View: Pinned (Auto) + Recent Activity (up to 6 items in 2x3 grid)
        _defaultRightView = new Grid();
        _defaultRightView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _defaultRightView.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var pinnedWrap = new StackPanel { Margin = new Thickness(0, 0, 0, 22) };
        var pinnedHead = new Grid { Margin = new Thickness(4, 0, 2, 12) };
        _pinnedHeading = new TextBlock { Text = "Pinned", FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        _allAppsToggleText = new TextBlock
        {
            Text = "All apps  →",
            FontSize = 11.5,
            Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        _allAppsToggleText.MouseLeftButtonUp += (_, _) =>
        {
            _showingAllApps = true;
            UpdateRightPaneView();
        };
        pinnedHead.Children.Add(_pinnedHeading);
        pinnedHead.Children.Add(_allAppsToggleText);
        pinnedWrap.Children.Add(pinnedHead);

        _pinnedGrid = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left };
        pinnedWrap.Children.Add(_pinnedGrid);
        _defaultRightView.Children.Add(pinnedWrap);

        _recentSection = new Grid { VerticalAlignment = VerticalAlignment.Top };
        _recentSection.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _recentSection.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var recHead = new Grid { Margin = new Thickness(4, 0, 2, 10) };
        _recentHeading = new TextBlock { Text = "Recent Activity", FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        _seeAllText = new TextBlock
        {
            Text = "See all  →",
            FontSize = 11.5,
            Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        _seeAllText.MouseLeftButtonUp += (_, _) =>
        {
            Hide();
            string rec = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Recent");
            LaunchTarget(rec, null);
        };
        recHead.Children.Add(_recentHeading);
        recHead.Children.Add(_seeAllText);
        _recentSection.Children.Add(recHead);

        _recentGrid = new UniformGrid { Columns = 3 };
        Grid.SetRow(_recentGrid, 1);
        _recentSection.Children.Add(_recentGrid);
        Grid.SetRow(_recentSection, 1);
        _defaultRightView.Children.Add(_recentSection);

        // Search / All Apps Results View
        _searchResultsView = new Grid { Visibility = Visibility.Collapsed };
        _searchResultsView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _searchResultsView.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var resHead = new Grid { Margin = new Thickness(4, 0, 2, 10) };
        _resultsHeading = new TextBlock { Text = "Results", FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        _backBtnText = new TextBlock
        {
            Text = "←  Back",
            FontSize = 11.5,
            Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        _backBtnText.MouseLeftButtonUp += (_, _) =>
        {
            _showingAllApps = false;
            _activeCategory = "All";
            _searchBox.Text = string.Empty;
            RebuildCategoryPills();
            UpdateRightPaneView();
        };
        resHead.Children.Add(_resultsHeading);
        resHead.Children.Add(_backBtnText);
        _searchResultsView.Children.Add(resHead);

        var listLayer = new Grid();
        _loadingHint = new TextBlock { Text = "Indexing apps & files...", FontSize = 12, Margin = new Thickness(8, 8, 0, 0), Visibility = Visibility.Collapsed };
        _resultsList = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FocusVisualStyle = null,
            ItemTemplate = BuildSearchResultTemplate()
        };
        VirtualizingPanel.SetIsVirtualizing(_resultsList, true);
        VirtualizingPanel.SetVirtualizationMode(_resultsList, VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(_resultsList, ScrollUnit.Pixel);
        VirtualizingPanel.SetCacheLengthUnit(_resultsList, VirtualizationCacheLengthUnit.Page);
        VirtualizingPanel.SetCacheLength(_resultsList, new VirtualizationCacheLength(1, 1));
        ScrollViewer.SetCanContentScroll(_resultsList, true);
        ScrollViewer.SetHorizontalScrollBarVisibility(_resultsList, ScrollBarVisibility.Disabled);
        ScrollViewer.SetPanningMode(_resultsList, PanningMode.VerticalOnly);
        ScrollViewer.SetPanningDeceleration(_resultsList, 0.003);
        _resultsList.Loaded += (_, _) => EnsureResultsScrollViewerHooked();
        _resultsList.PreviewMouseWheel += OnResultsPreviewMouseWheel;
        _resultsList.MouseLeftButtonUp += (_, e) =>
        {
            // Only a click on a row opens it, not one on the empty space below the results.
            if (ItemsControl.ContainerFromElement(_resultsList, (DependencyObject)e.OriginalSource) != null) ExecuteSelectedResult();
        };
        _resultsList.ContextMenu = new ContextMenu(); // Without one, WPF ignores the first right-click.
        _resultsList.ContextMenuOpening += OnResultsContextMenuOpening;
        listLayer.Children.Add(_resultsList);
        listLayer.Children.Add(_loadingHint);
        Grid.SetRow(listLayer, 1);
        _searchResultsView.Children.Add(listLayer);

        var viewSwitchHost = new Grid();
        viewSwitchHost.Children.Add(_defaultRightView);
        viewSwitchHost.Children.Add(_searchResultsView);
        Grid.SetRow(viewSwitchHost, 2);
        rightPane.Children.Add(viewSwitchHost);

        Grid.SetColumn(rightPane, 1);
        panesGrid.Children.Add(rightPane);
        mainGrid.Children.Add(panesGrid);

        // ==================== FOOTER BAR ====================
        _footerBorder = new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(24, 12, 24, 12)
        };
        var footerGrid = new Grid();

        _footerLeftIcons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _footerLeftIcons.Children.Add(MakeShellIconButton(
            NativeStockIconExtractor.GetStockIcon("explorer"),
            "M 2,5 A 1.5,1.5 0 0 1 3.5,3.5 H 7.5 L 9.5,5.5 H 16.5 A 1.5,1.5 0 0 1 18,7 V 15 A 1.5,1.5 0 0 1 16.5,16.5 H 3.5 A 1.5,1.5 0 0 1 2,15 Z",
            "File Explorer",
            () => { HideImmediate(); LaunchTarget("explorer.exe", null); }));
        _footerLeftIcons.Children.Add(MakeShellIconButton(
            ResolvePinnedIcon("wt.exe"),
            "M 3,5 L 8,10 L 3,15 M 10,15 H 17",
            "Windows Terminal",
            () => { HideImmediate(); LaunchTarget("wt.exe", null); }));
        _footerLeftIcons.Children.Add(MakeIconButton(SettingsGearPath, "ZERO AURA Settings", () =>
        {
            HideImmediate();
            if (_onOpenPersonalization != null) _onOpenPersonalization();
            else LaunchTarget("ms-settings:", null);
        }));
        footerGrid.Children.Add(_footerLeftIcons);

        _powerConfirmPill = new Border
        {
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(13, 5, 7, 5),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed
        };
        var confirmRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _powerConfirmLabel = new TextBlock { Text = "Restart PC?", FontSize = 11.5, FontWeight = FontWeights.Medium, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        _powerCancelText = new TextBlock { Text = "Cancel", FontSize = 11 };
        var cancelBtn = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(9, 4, 9, 4), Margin = new Thickness(0, 0, 4, 0), Cursor = Cursors.Hand, Background = Brushes.Transparent, Child = _powerCancelText };
        cancelBtn.MouseEnter += (_, _) => cancelBtn.Background = _hoverBrush;
        cancelBtn.MouseLeave += (_, _) => cancelBtn.Background = Brushes.Transparent;
        cancelBtn.MouseLeftButtonUp += (_, _) => HidePowerConfirm();
        _powerConfirmActionText = new TextBlock { Text = "Restart", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
        _powerConfirmActionBtn = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(11, 4, 11, 4), Cursor = Cursors.Hand, Background = FrozenBrush(Color.FromRgb(0xD9, 0x5A, 0x5A)), Child = _powerConfirmActionText };
        _powerConfirmActionBtn.MouseLeftButtonUp += (_, _) =>
        {
            string act = _pendingPowerAction;
            HidePowerConfirm();
            Hide();
            if (act == "restart") SafeSystemPower.Restart();
            else if (act == "shutdown") SafeSystemPower.ShutDown();
        };
        confirmRow.Children.Add(_powerConfirmLabel);
        confirmRow.Children.Add(cancelBtn);
        confirmRow.Children.Add(_powerConfirmActionBtn);
        _powerConfirmPill.Child = confirmRow;
        footerGrid.Children.Add(_powerConfirmPill);

        _powerIconsPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        _powerIconsPanel.Children.Add(MakeIconButton("M 13.5,3.2 A 6.8,6.8 0 1 0 16.8,13.5 A 5.4,5.4 0 1 1 13.5,3.2 Z", "Sleep", () => { Hide(); SafeSystemPower.Sleep(); }));
        _powerIconsPanel.Children.Add(MakeIconButton("M 16,10 A 6,6 0 1 1 14.2,5.8 M 14.2,2.5 V 6 H 10.7", "Restart", () => ShowPowerConfirm("restart")));
        _powerIconsPanel.Children.Add(MakeIconButton("M 10,2.5 V 9 M 5.8,4.6 A 6.4,6.4 0 1 0 14.2,4.6", "Shut down", () => ShowPowerConfirm("shutdown")));
        _powerDivider = new Border { Width = 1, Height = 16, Margin = new Thickness(8, 0, 8, 0) };
        _powerIconsPanel.Children.Add(_powerDivider);
        _powerIconsPanel.Children.Add(MakeIconButton("M 10,3.5 A 3,3 0 1 0 10,9.5 A 3,3 0 1 0 10,3.5 M 4.5,16.5 C 4.5,13 7,11.5 10,11.5 C 13,11.5 15.5,13 15.5,16.5", "Lock", () => { Hide(); SafeSystemPower.Lock(); }));
        footerGrid.Children.Add(_powerIconsPanel);

        _footerBorder.Child = footerGrid;
        Grid.SetRow(_footerBorder, 1);
        mainGrid.Children.Add(_footerBorder);

        _backdropImage = new Image
        {
            Stretch = Stretch.Fill,
            Margin = new Thickness(-24),
            IsHitTestVisible = false
        };
        _readabilityTint = new Border { IsHitTestVisible = false };
        _glassTintLayer = new Border { IsHitTestVisible = false };

        _innerBevel = new Border
        {
            CornerRadius = new CornerRadius(CornerRadiusPx - 1.0),
            Margin = new Thickness(0),
            BorderThickness = new Thickness(0, 1, 0, 0),
            IsHitTestVisible = false
        };

        _glassClipHost = new Grid
        {
            Clip = new RectangleGeometry(new Rect(0, 0, _menuWidth - 2.0, _menuHeight - 2.0), CornerRadiusPx - 1.0, CornerRadiusPx - 1.0)
        };
        _glassClipHost.Children.Add(_backdropImage);
        _glassClipHost.Children.Add(_readabilityTint);
        _glassClipHost.Children.Add(_glassTintLayer);
        _glassClipHost.Children.Add(_innerBevel);
        _glassClipHost.Children.Add(mainGrid);

        var cardTransform = new TransformGroup();
        cardTransform.Children.Add(_openScale);
        cardTransform.Children.Add(_openShift);

        _card = new Border
        {
            Width = _menuWidth,
            Height = _menuHeight,
            CornerRadius = new CornerRadius(CornerRadiusPx),
            BorderThickness = new Thickness(1),
            Child = _glassClipHost
        };

        _outerHost = new Grid
        {
            Margin = new Thickness(ShadowMargin),
            Background = Brushes.Transparent,
            RenderTransformOrigin = new Point(0.5, 1.0),
            RenderTransform = cardTransform,
            Opacity = 0.0
        };
        _shadowHost.Children.Add(_shadowCaster);
        _outerHost.Children.Add(_shadowHost);
        _outerHost.Children.Add(_card);
        Content = _outerHost;

        PreviewKeyDown += OnPreviewKeyDown;
        Deactivated += (_, _) =>
        {
            HidePowerConfirm();
            // Hiding the menu ourselves also ends up here and must not block the next press.
            if (!IsVisible || _isClosing) return;
            _lastDeactivatedUtc = DateTime.UtcNow;
            DismissAnimated();
        };

        ApplyThemeStyle(_reducedTransparency, options: _options);
    }

    public static (double Width, double Height, int Columns) GetLayoutMetrics(string? layout) => (layout ?? "Balanced").ToLowerInvariant() switch
    {
        "compact" => (700.0, 526.0, 3),
        "expanded" => (924.0, 636.0, 5),
        _ => (824.0, 588.0, 4)
    };

    private void ApplyLayoutDimensions(string? layout)
    {
        var (w, h, cols) = GetLayoutMetrics(layout);
        _menuWidth = w;
        _menuHeight = h;
        _pinnedColumns = cols;
    }

    private void ShowPowerConfirm(string action)
    {
        _pendingPowerAction = action;
        _powerConfirmLabel.Text = action == "restart" ? "Restart PC?" : "Shut down PC?";
        _powerConfirmActionText.Text = action == "restart" ? "Restart" : "Shut down";
        _powerIconsPanel.Visibility = Visibility.Collapsed;
        _powerConfirmPill.Visibility = Visibility.Visible;
    }

    private void HidePowerConfirm()
    {
        _pendingPowerAction = string.Empty;
        _powerConfirmPill.Visibility = Visibility.Collapsed;
        _powerIconsPanel.Visibility = Visibility.Visible;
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
        Width = _menuWidth + ShadowMargin * 2.0;
        Height = _menuHeight + ShadowMargin * 2.0;
        _card.Width = _menuWidth;
        _card.Height = _menuHeight;
        var clipGeo = new RectangleGeometry(new Rect(0, 0, _menuWidth - 2.0, _menuHeight - 2.0), CornerRadiusPx - 1.0, CornerRadiusPx - 1.0);
        clipGeo.Freeze();
        _glassClipHost.Clip = clipGeo;
        _shadowHost.Width = _shadowCaster.Width = _menuWidth;
        _shadowHost.Height = _shadowCaster.Height = _menuHeight;
        var outside = new CombinedGeometry(GeometryCombineMode.Exclude,
            new RectangleGeometry(new Rect(-60, -60, _menuWidth + 120, _menuHeight + 120)),
            new RectangleGeometry(new Rect(0.5, 0.5, _menuWidth - 1.0, _menuHeight - 1.0), CornerRadiusPx, CornerRadiusPx));
        outside.Freeze();
        _shadowHost.Clip = outside;

        _surfaceColor = TryFindResource("AuraSurfaceColor") is Color c ? c : Color.FromRgb(0x14, 0x18, 0x22);
        _accentColor = TryFindResource("AuraAccentColor") is Color ac ? ac : Color.FromRgb(0x82, 0xAC, 0xD9);
        _inkPrimary = TryFindResource("AuraInkPrimaryColor") is Color ik ? ik : Color.FromRgb(0xF5, 0xF7, 0xFB);
        Color rawSec = TryFindResource("AuraInkSecondaryColor") is Color sk ? sk : Color.FromRgb(0xB8, 0xC4, 0xD6);
        _isDark = (0.299 * _surfaceColor.R + 0.587 * _surfaceColor.G + 0.114 * _surfaceColor.B) / 255.0 < 0.5;
        if (!string.IsNullOrWhiteSpace(fontFamily)) FontFamily = new FontFamily(fontFamily);

        double glassOpacity = Math.Max(0.15, Math.Min(1.0, _options.GlassOpacity));
        double tOp = Math.Max(0.0, Math.Min(1.0, (glassOpacity - 0.15) / 0.85));
        _glassTintLayer.Background = MakeGlassFill(_isDark, _surfaceColor, reducedTransparency, glassOpacity);
        _rawInkSecondary = rawSec;
        FitTintToBackdrop();
        _inkSecondary = MutedInk(_brightBackdrop);
        _card.Background = Brushes.Transparent;
        _card.BorderBrush = MakeGlassRim(_isDark);
        _shadowCaster.Effect = MakeSoftShadow(_isDark);
        _innerBevel.BorderBrush = FrozenBrush(Color.FromArgb(_isDark ? (byte)54 : (byte)195, 255, 255, 255));
        if (reducedTransparency)
        {
            _backdropImage.Visibility = Visibility.Collapsed;
            _backdropImage.Source = null;
        }
        else if (_backdropImage.Source != null)
        {
            _backdropImage.Visibility = Visibility.Visible;
        }

        var inkBrush = FrozenBrush(_inkPrimary);
        var mutedBrush = FrozenBrush(_inkSecondary);
        var accentBrush = FrozenBrush(_accentColor);
        var divBrush = FrozenBrush(Color.FromArgb(_isDark ? (byte)28 : (byte)26, _isDark ? (byte)255 : (byte)15, _isDark ? (byte)255 : (byte)23, _isDark ? (byte)255 : (byte)42));
        _hoverBrush = FrozenBrush(Color.FromArgb(_isDark ? (byte)32 : (byte)20, _isDark ? (byte)255 : (byte)15, _isDark ? (byte)255 : (byte)23, _isDark ? (byte)255 : (byte)42));
        _cardFillBrush = FrozenBrush(Color.FromArgb(_isDark ? (byte)26 : (byte)130, 255, 255, 255));
        _cardRimBrush = FrozenBrush(Color.FromArgb(_isDark ? (byte)44 : (byte)54, _isDark ? (byte)255 : (byte)148, _isDark ? (byte)255 : (byte)163, _isDark ? (byte)255 : (byte)184));
        _pillBgBrush = FrozenBrush(Color.FromArgb(_isDark ? (byte)36 : (byte)26, _isDark ? (byte)255 : (byte)15, _isDark ? (byte)255 : (byte)23, _isDark ? (byte)255 : (byte)42));
        _accentSoftBrush = FrozenBrush(Color.FromArgb(_isDark ? (byte)58 : (byte)38, _accentColor.R, _accentColor.G, _accentColor.B));

        Foreground = inkBrush;

        _sidebarPanel.Background = FrozenBrush(Color.FromArgb(
            reducedTransparency ? (byte)250 : (byte)(_isDark ? Math.Round(14 + tOp * 44) : Math.Round(18 + tOp * 44)),
            _isDark ? (byte)10 : (byte)222,
            _isDark ? (byte)14 : (byte)229,
            _isDark ? (byte)24 : (byte)244));
        _sidebarPanel.BorderBrush = divBrush;
        _footerBorder.BorderBrush = divBrush;
        _powerDivider.Background = divBrush;

        foreach (var sc in _sideCards) { sc.Background = _cardFillBrush; sc.BorderBrush = _cardRimBrush; }
        foreach (var p in _actionIconPaths) p.Stroke = inkBrush;

        _userAvatar.Background = _userAvatarBrush ?? _accentSoftBrush;
        _userInitials.Foreground = accentBrush;
        _onlineDot.Stroke = FrozenBrush(_surfaceColor);
        _greetingText.Foreground = inkBrush;
        _subUserText.Foreground = mutedBrush;

        _myDayTitle.Foreground = mutedBrush;
        _weatherPill.Background = _pillBgBrush;
        _weatherPillText.Foreground = inkBrush;
        _myDayDateText.Foreground = inkBrush;
        _myDayTimeText.Foreground = mutedBrush;
        _calBtn.Background = _accentSoftBrush;
        _calBtnText.Foreground = FrozenBrush(_isDark
            ? Color.FromRgb(
                (byte)Math.Min(255, Math.Round(_accentColor.R + (255 - _accentColor.R) * 0.55)),
                (byte)Math.Min(255, Math.Round(_accentColor.G + (255 - _accentColor.G) * 0.55)),
                (byte)Math.Min(255, Math.Round(_accentColor.B + (255 - _accentColor.B) * 0.55)))
            : _accentColor);

        _mediaHeading.Foreground = mutedBrush;
        foreach (Border bar in _eqBars.Children) bar.Background = mutedBrush;
        _mediaArtBorder.Background = _pillBgBrush;
        _mediaTitleText.Foreground = inkBrush;
        _mediaArtistText.Foreground = mutedBrush;
        _mediaProgTrack.Background = _pillBgBrush;
        _mediaProgressFill.Background = accentBrush;
        _seekDot.Fill = accentBrush;
        _mediaPlayGlyph.Fill = inkBrush;
        _mediaNextGlyph.Fill = inkBrush;
        _mediaNextGlyph.Stroke = inkBrush;
        _mediaBackGlyph.Fill = inkBrush;
        _mediaBackGlyph.Stroke = inkBrush;

        _quickLinksHeading.Foreground = mutedBrush;
        _tasksHeading.Foreground = mutedBrush;
        _plusLabel.Foreground = mutedBrush;
        _newTaskPlaceholder.Foreground = mutedBrush;
        _newTaskBox.Foreground = inkBrush;
        _newTaskBox.CaretBrush = accentBrush;

        _searchHost.Background = _cardFillBrush;
        _searchHost.BorderBrush = _cardRimBrush;
        _searchIconPath.Stroke = mutedBrush;
        _searchBox.Foreground = inkBrush;
        _searchBox.CaretBrush = accentBrush;
        _searchPlaceholder.Foreground = mutedBrush;
        _searchClearBtn.Foreground = mutedBrush;

        _pinnedHeading.Foreground = mutedBrush;
        _allAppsToggleText.Foreground = mutedBrush;
        _recentHeading.Foreground = mutedBrush;
        _seeAllText.Foreground = mutedBrush;
        _resultsHeading.Foreground = mutedBrush;
        _backBtnText.Foreground = mutedBrush;
        _loadingHint.Foreground = mutedBrush;

        _powerConfirmPill.Background = _pillBgBrush;
        _powerConfirmPill.BorderBrush = _cardRimBrush;
        _powerConfirmLabel.Foreground = inkBrush;
        _powerCancelText.Foreground = mutedBrush;

        _quickLinksSection.Visibility = _options.ShowQuickFolders ? Visibility.Visible : Visibility.Collapsed;
        _allAppsToggleText.Visibility = _options.ShowAllApps ? Visibility.Visible : Visibility.Collapsed;
        _resultsList.ItemContainerStyle = BuildListItemStyle();

        RebuildQuickLinks();
        RebuildTasksUI();
        RebuildCategoryPills();
        RebuildPinnedGrid();
        RebuildRecentGrid();
        UpdateRightPaneView();
    }

    public void PrewarmCatalogAsync()
    {
        if (_catalogLoaded || _catalogLoading) return;
        _catalogLoading = true;
        Task.Run(() =>
        {
            List<StartMenuAppEntry> apps;
            List<RecentFileEntry> recents;
            List<RecentFileEntry> userFiles;
            try { apps = StartMenuAppCatalog.ScanInstalledApps(); } catch { apps = new(); }
            try { recents = StartMenuAppCatalog.ScanRecentFiles(12); } catch { recents = new(); }
            try { userFiles = StartMenuAppCatalog.ScanUserQuickFiles(900, 3); } catch { userFiles = new(); }

            Dispatcher.BeginInvoke(new Action(() =>
            {
                _allApps = apps;
                _recentFiles = recents;
                _userFiles = userFiles;
                _catalogLoaded = true;
                _catalogLoadedUtc = DateTime.UtcNow;
                _catalogLoading = false;
                _loadingHint.Visibility = Visibility.Collapsed;
                RebuildRecentGrid();
                if (IsVisible) UpdateRightPaneView();
                else WarmUp();
            }));
        });
    }

    private void OnOpenSpringFrame(double progress)
    {
        // The last 0.4% is a quarter of a pixel; drawing it would take as long as the visible part.
        bool arrived = !_isClosing && progress >= 0.996;
        double t = arrived ? 1.0 : Math.Max(0.0, Math.Min(1.0, progress));
        if (AuraMotion.ShouldReduceMotion)
        {
            _openShift.Y = 0.0;
            _openScale.ScaleX = 1.0;
            _openScale.ScaleY = 1.0;
            _outerHost.Opacity = t;
        }
        else
        {
            double s = 1.0 - OpenShrink * (1.0 - t);
            _openScale.ScaleX = s;
            _openScale.ScaleY = s;
            _openShift.Y = OpenRise * (1.0 - t);
            _outerHost.Opacity = Math.Min(1.0, t * 1.5);
        }

        if (_isClosing && t <= 0.02)
        {
            _isClosing = false;
            _openSpring.Stop();
            _outerHost.CacheMode = null;
            _backdropImage.Source = null;
            _hiddenUtc = DateTime.UtcNow;
            Hide();
            RestartIdleEvictTimer();
        }
        else if (arrived)
        {
            _openSpring.Stop();
            _outerHost.CacheMode = null;
        }
    }

    private void DismissAnimated()
    {
        if (!IsVisible) return;
        if (AuraMotion.ShouldReduceMotion)
        {
            HideImmediate();
            return;
        }
        _isClosing = true;
        _outerHost.CacheMode ??= new BitmapCache(_dpiScaleX > 0 ? _dpiScaleX : 1.0);
        _openSpring.Configure(dampingRatio: 1.0, response: 0.13, epsilon: 0.008);
        _openSpring.SetTarget(0.0);
    }

    private void HideImmediate()
    {
        _isClosing = false;
        _openSpring.Stop();
        _outerHost.CacheMode = null;
        _backdropImage.Source = null;
        _hiddenUtc = DateTime.UtcNow;
        Hide();
        RestartIdleEvictTimer();
    }

    private void RestartIdleEvictTimer()
    {
        _idleEvictTimer.Stop();
        _idleEvictTimer.Start();
    }

    private void EvictIdleBitmaps()
    {
        foreach (var app in _allApps) app.UnloadIcon();
        foreach (var f in _userFiles) f.UnloadIcon();
        _mediaArtImage.Source = null;
        _lastMediaTrackKey = string.Empty;
        _glass = null;
    }

    private Task<BitmapSource?>? _glass;
    private Int32Rect _glassArea;
    private DateTime _glassUtc, _hiddenUtc;

    /// <summary>Photographs and blurs what is behind the menu, away from the UI thread.</summary>
    private void CaptureGlass(Int32Rect area)
    {
        double radius = SharedGlassBlur.Radius / (_menuWidth + 48.0);
        _glassArea = area;
        _glassUtc = DateTime.UtcNow;
        _glass = Task.Run(() =>
        {
            var shot = AuraGlassBackdrop.CaptureLiveGlassBackdrop(area.X, area.Y, area.Width, area.Height);
            return shot == null ? null : (BitmapSource?)SoftBlur.Apply(shot, radius * shot.PixelWidth);
        });
    }

    /// <summary>Called when the Windows key goes down, so the glass is ready by the time it is released.</summary>
    public void PrepareToOpen(double anchorBottomDip)
    {
        // Right after closing, the last frame of the menu may still be on screen; the glass from before is better.
        if (IsVisible || _reducedTransparency || (DateTime.UtcNow - _hiddenUtc).TotalMilliseconds < 200) return;
        CaptureGlass(Place(anchorBottomDip, null));
    }

    /// <summary>Moves the window to its place and returns the area behind it in pixels.</summary>
    private Int32Rect Place(double anchorBottomDip, Rect? workArea)
    {
        var work = workArea ?? SystemParameters.WorkArea;
        Left = work.Left + (work.Width - _menuWidth) * 0.5 - ShadowMargin;
        Top = Math.Max(work.Top + 10, anchorBottomDip - _menuHeight - 12) - ShadowMargin;

        var dpi = VisualTreeHelper.GetDpi(this);
        _dpiScaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        _dpiScaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
        return new Int32Rect(
            (int)Math.Round((Left + ShadowMargin - 24.0) * _dpiScaleX),
            (int)Math.Round((Top + ShadowMargin - 24.0) * _dpiScaleY),
            (int)Math.Round((_menuWidth + 48.0) * _dpiScaleX),
            (int)Math.Round((_menuHeight + 48.0) * _dpiScaleY));
    }

    public bool IsWarmingUp { get; private set; }

    /// <summary>Receives how each opening turned out; true when something is wrong.</summary>
    public Action<bool, string>? Report { get; set; }

    // An invisible menu raises no error, so look at it a moment after opening and write down what is there.
    private void ReportOpening()
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            bool open = IsVisible && !_isClosing;
            bool wrong = open && (_outerHost.Opacity < 0.99 || ActualWidth <= 0);
            Report?.Invoke(wrong, FormattableString.Invariant(
                $"{(!open ? "closed again within 0.5s" : wrong ? "NOT SHOWING" : "shown")}; opacity={_outerHost.Opacity:0.##} spring={_openSpring.Value:0.##}->{_openSpring.Target} running={_openSpring.IsRunning} active={IsActive} at={Left:0},{Top:0} size={ActualWidth:0}x{ActualHeight:0} renderTier={RenderCapability.Tier >> 16} glass={!_reducedTransparency}"));
        };
        timer.Start();
    }

    /// <summary>Shows the menu once outside every screen, so the first real opening is as quick as the later ones.</summary>
    private void WarmUp()
    {
        if (IsVisible || new WindowInteropHelper(this).Handle != IntPtr.Zero) return;
        IsWarmingUp = true;
        ShowActivated = false;
        if (!_reducedTransparency) CaptureGlass(Place(SystemParameters.WorkArea.Bottom, null));
        _outerHost.CacheMode = new BitmapCache(_dpiScaleX);
        OnOpenSpringFrame(0.5); // an invisible menu would skip the drawing this is for
        Left = SystemParameters.VirtualScreenLeft - Width - 200.0;
        Top = SystemParameters.VirtualScreenTop - Height - 200.0;
        Show();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            // Opened for real meanwhile.
            if (!IsWarmingUp) return;
            HideImmediate();
            IsWarmingUp = false;
            ShowActivated = true;
        };
        timer.Start();
    }

    /// <param name="pressedUtc">When the button behind this call was pressed. Pressing it takes focus, which already closes an open menu.</param>
    public void ToggleNearBottomCenter(double anchorBottomDip, DateTime? pressedUtc = null, Rect? workArea = null)
    {
        if (pressedUtc is DateTime pressed && pressed >= _lastDeactivatedUtc && (pressed - _lastDeactivatedUtc).TotalMilliseconds < 200)
        {
            _lastDeactivatedUtc = DateTime.MinValue; // only this press closed it; the next one opens it again
            return;
        }
        if (IsWarmingUp)
        {
            Hide();
            IsWarmingUp = false;
            ShowActivated = true;
        }
        if (IsVisible && !_isClosing)
        {
            DismissAnimated();
            return;
        }

        _idleEvictTimer.Stop();
        bool interruptingClose = _isClosing && IsVisible;
        _isClosing = false;

        string rawUser = string.IsNullOrWhiteSpace(Environment.UserName) ? "User" : Environment.UserName.Trim();
        _greetingText.Text = BuildGreeting(rawUser);
        _myDayDateText.Text = DateTime.Now.ToString("dddd, MMM d");
        _myDayTimeText.Text = DateTime.Now.ToString("HH:mm");
        HidePowerConfirm();

        if (!_catalogLoaded)
        {
            _loadingHint.Visibility = Visibility.Visible;
            PrewarmCatalogAsync();
        }
        else if ((DateTime.UtcNow - _catalogLoadedUtc).TotalMinutes >= 5.0)
        {
            // Pick up newly installed apps and recent files; the current list stays usable meanwhile.
            _catalogLoaded = false;
            PrewarmCatalogAsync();
        }

        bool needPills = !string.Equals(_activeCategory, "All", StringComparison.OrdinalIgnoreCase) || _categoryPillsPanel.Children.Count == 0;
        _showingAllApps = false;
        _activeCategory = "All";
        if (!string.IsNullOrEmpty(_searchBox.Text)) _searchBox.Text = string.Empty;
        if (needPills) RebuildCategoryPills();
        if (_defaultRightView.Visibility != Visibility.Visible) UpdateRightPaneView();

        var area = Place(anchorBottomDip, workArea);

        if (!interruptingClose && !_reducedTransparency)
        {
            // Tapping quickly reuses the glass for longer: a new photo would hold up the menu and catch its own last frame.
            double keep = (DateTime.UtcNow - _hiddenUtc).TotalMilliseconds < 300 ? 10.0 : 1.0;
            if (_glass == null || _glassArea != area || (DateTime.UtcNow - _glassUtc).TotalSeconds > keep) CaptureGlass(area);
            _backdropImage.Source = _glass!.GetAwaiter().GetResult();
            _backdropImage.Visibility = _backdropImage.Source != null ? Visibility.Visible : Visibility.Collapsed;
            if (FitTintToBackdrop()) ApplyThemeStyle(_reducedTransparency);
        }
        else if (_reducedTransparency)
        {
            _backdropImage.Source = null;
            _backdropImage.Visibility = Visibility.Collapsed;
        }

        if (!AuraMotion.ShouldReduceMotion)
        {
            _outerHost.CacheMode ??= new BitmapCache(_dpiScaleX);
        }

        ReportOpening();
        if (!interruptingClose)
        {
            _openSpring.SnapTo(0.0);
            OnOpenSpringFrame(0.0);
            Show();
        }

        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero) SetForegroundWindow(hwnd);
        Activate();
        _searchBox.Focus();
        Keyboard.Focus(_searchBox);

        if ((DateTime.UtcNow - _lastWeatherRefreshUtc).TotalMinutes >= 5.0)
        {
            _lastWeatherRefreshUtc = DateTime.UtcNow;
            _ = RefreshWeatherAsync();
        }
        _ = RefreshMediaAsync();
        _mediaTimer.Start();

        _openSpring.Configure(
            dampingRatio: OpenDamping,
            response: AuraMotion.ShouldReduceMotion ? 0.12 : OpenResponse,
            epsilon: 0.004);
        if (interruptingClose)
        {
            _openSpring.SetTarget(1.0);
        }
        else
        {
            // Kick off spring on Render priority so frame-0 paint finishes before frame 1 steps.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                // Already moving on the first frame, so it answers the click at once and lands softly.
                if (IsVisible && !_isClosing) _openSpring.SetTarget(1.0, injectVelocity: OpenKick);
            }), DispatcherPriority.Render);
        }
    }

    public void ReleaseCachedIcons()
    {
        foreach (var app in _allApps) app.UnloadIcon();
        foreach (var f in _recentFiles) f.UnloadIcon();
        foreach (var f in _userFiles) f.UnloadIcon();
        _resultsList.ItemsSource = null;
        _catalogLoaded = false;
        _catalogLoading = false;
    }

    private async Task RefreshWeatherAsync()
    {
        try
        {
            var snap = await WeatherWidgetService.GetWeatherAsync(_options.WeatherCity).ConfigureAwait(false);
            if (snap == null) return;
            var (label, _) = WeatherWidgetService.DescribeWmoCode(snap.WeatherCode, snap.IsDay);
            await Dispatcher.InvokeAsync(() =>
            {
                _weatherPillText.Text = $"{Math.Round(snap.TemperatureC)}° · {label}";
            });
        }
        catch { }
    }

    private async Task SeekAsync(TimeSpan target)
    {
        _seekTo = target;
        _seekAt = DateTime.UtcNow;
        _mediaPosition = target;
        if (!await Task.Run(() => WindowsMediaSessionReader.TrySeek(target))) _seekTo = null; // refused: show where it really is
    }

    private ImageSource? AppIcon(string appId)
    {
        if (appId != _iconAppId)
        {
            _iconAppId = appId;
            _appIcon = appId.Length == 0 ? null : NativeStockIconExtractor.GetShellItemIcon("shell:AppsFolder\\" + appId, 128);
        }
        return _appIcon;
    }

    /// <summary>Draws the bar where the pointer is and returns that place as a share of the track.</summary>
    private double ShowSeek(double x)
    {
        double share = Math.Max(0, Math.Min(1, x / Math.Max(1, _mediaProgTrack.ActualWidth)));
        SetBar(share);
        return share;
    }

    private void SetBar(double share)
    {
        _mediaProgressFill.Width = _mediaProgTrack.ActualWidth * share;
        ((TranslateTransform)_seekDot.RenderTransform).X = _mediaProgressFill.Width - _seekDot.Width / 2;
        _seekDot.Visibility = _mediaDuration > TimeSpan.Zero ? Visibility.Visible : Visibility.Hidden;
    }

    /// <summary>
    /// A player can report the old place for a moment after a jump. Show where it was sent until it catches up,
    /// or until it has had long enough that the old place must be the truth.
    /// </summary>
    public static TimeSpan ShownPosition(TimeSpan reported, TimeSpan? seekTo, TimeSpan since, bool playing)
    {
        if (seekTo is not TimeSpan target || since > TimeSpan.FromSeconds(5)) return reported;
        TimeSpan expected = playing ? target + since : target;
        return Math.Abs((reported - expected).TotalSeconds) < 3 ? reported : expected;
    }

    // The little bars beside "Now Playing" bounce while something plays and rest when it does not.
    private void MoveBars(bool playing)
    {
        playing &= !AuraMotion.ShouldReduceMotion;
        if (playing == _eqMoving) return; // the card refreshes every second; restarting would stutter
        _eqMoving = playing;
        for (int i = 0; i < _eqBars.Children.Count; i++)
        {
            var bar = (Border)_eqBars.Children[i];
            DoubleAnimation? bounce = null;
            if (playing)
            {
                // Uneven speeds keep the four from moving as one. Tallest point is the 10px the row allows.
                bounce = new DoubleAnimation(2.4 / bar.Height, 10 / bar.Height, TimeSpan.FromMilliseconds(new[] { 430, 310, 370, 270 }[i]))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                };
                Timeline.SetDesiredFrameRate(bounce, 30);
            }
            ((ScaleTransform)bar.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, bounce);
        }
    }

    private async Task RefreshMediaAsync()
    {
        try
        {
            var snap = await WindowsMediaSessionReader.GetCurrentSessionAsync().ConfigureAwait(false);
            await Dispatcher.InvokeAsync(() =>
            {
                // Some players give no title; show those by name while they play, and keep them when paused.
                bool show = snap.HasSession && (!string.IsNullOrWhiteSpace(snap.Title) || snap.IsPlaying || snap.SourceApp == _mediaShownSource);
                _mediaShownSource = show ? snap.SourceApp : null;
                _mediaDuration = show ? snap.Duration : TimeSpan.Zero;
                MoveBars(show && snap.IsPlaying && IsVisible);
                if (!show)
                {
                    _mediaTitleText.Text = "Idle";
                    _mediaArtistText.Text = "No active media";
                    SetBar(0);
                    _mediaArtImage.Source = null;
                    _lastMediaTrackKey = string.Empty; // or the same song would come back without its picture
                    _mediaPlayGlyph.Data = Geometry.Parse("M 3,2 L 10,6 L 3,10 Z");
                    return;
                }

                _canSkipNext = snap.CanSkipNext;
                _canSkipPrevious = snap.CanSkipPrevious;
                if (snap.SourceAppId != _artAppId)
                {
                    // Another player: its predecessor's picture does not belong to it.
                    _artAppId = snap.SourceAppId;
                    _mediaArtImage.Source = null;
                }
                _mediaTitleText.Text = string.IsNullOrWhiteSpace(snap.Title) ? snap.SourceApp : snap.Title;
                _mediaArtistText.Text = string.IsNullOrWhiteSpace(snap.Artist) ? snap.SourceApp : snap.Artist;
                _mediaPlayGlyph.Data = snap.IsPlaying
                    ? Geometry.Parse("M 2.5,2 H 5 V 10 H 2.5 Z M 7,2 H 9.5 V 10 H 7 Z")
                    : Geometry.Parse("M 3,2 L 10,6 L 3,10 Z");

                if (snap.Duration.TotalSeconds > 0)
                {
                    TimeSpan position = ShownPosition(snap.Position, _seekTo, DateTime.UtcNow - _seekAt, snap.IsPlaying);
                    double frac = Math.Max(0, Math.Min(1, position.TotalSeconds / snap.Duration.TotalSeconds));
                    _mediaPosition = position;
                    if (!_seeking) SetBar(frac);
                }
                else SetBar(0);
                // A picture that failed to read once is kept while the song is the same.
                if (snap.ThumbnailBytes == null && snap.TrackKey != _lastMediaTrackKey) { _mediaArtImage.Source = null; _artBytes = null; }
                if (_mediaArtImage.Source == null && (snap.ThumbnailBytes == null || snap.ThumbnailBytes.Length == 0))
                    _mediaArtImage.Source = AppIcon(snap.SourceAppId);

                if (snap.ThumbnailBytes is { Length: > 0 } art && (_mediaArtImage.Source == null || _artBytes == null || !art.SequenceEqual(_artBytes)))
                {
                    _lastMediaTrackKey = snap.TrackKey;
                    _artBytes = art;
                    try
                    {
                        using var ms = new MemoryStream(snap.ThumbnailBytes, writable: false);
                        var bi = new BitmapImage();
                        bi.BeginInit();
                        bi.StreamSource = ms;
                        bi.DecodePixelWidth = 128;
                        bi.CacheOption = BitmapCacheOption.OnLoad;
                        bi.EndInit();
                        bi.Freeze();
                        _mediaArtImage.Source = bi;
                    }
                    catch { }
                }
            });
        }
        catch { }
    }

    private void UpdateRightPaneView(IReadOnlyList<RecentFileEntry>? extraIndexedFiles = null)
    {
        string q = _searchBox.Text ?? string.Empty;
        bool searching = !string.IsNullOrWhiteSpace(q);
        bool filteredCat = !string.Equals(_activeCategory, "All", StringComparison.OrdinalIgnoreCase);

        if (!searching && !_showingAllApps && !filteredCat)
        {
            _defaultRightView.Visibility = Visibility.Visible;
            _searchResultsView.Visibility = Visibility.Collapsed;
            return;
        }

        _defaultRightView.Visibility = Visibility.Collapsed;
        _searchResultsView.Visibility = Visibility.Visible;

        bool isLiveAppend = extraIndexedFiles != null && extraIndexedFiles.Count > 0;
        if (!isLiveAppend)
        {
            _scrollSpring.Stop();
            _resultsScrollViewer?.ScrollToTop();
        }

        if (_showingAllApps && !searching && !filteredCat)
        {
            _resultsHeading.Text = $"All apps ({_allApps.Count})";
            var allItems = _allApps.Select(a => new StartMenuSearchItem
            {
                Title = a.Name,
                Subtitle = "App",
                TargetPath = a.ShortcutPath,
                Kind = "App",
                AppEntry = a
            }).ToList();
            _resultsList.ItemsSource = allItems;
            if (allItems.Count > 0) _resultsList.SelectedIndex = 0;
            HydrateResultIconsAsync(allItems, Interlocked.Increment(ref _iconHydrateGen));
            return;
        }

        List<RecentFileEntry> mergedFiles = _userFiles;
        if (isLiveAppend)
        {
            mergedFiles = _userFiles.Concat(extraIndexedFiles!).ToList();
        }

        int cap = searching ? 120 : int.MaxValue;
        var hits = StartMenuAppCatalog.SearchAll(q, _activeCategory, _allApps, _recentFiles, mergedFiles, maxResults: cap);
        _resultsHeading.Text = searching
            ? (hits.Count == 0 ? "No matches found" : $"Results ({hits.Count})")
            : $"{_activeCategory} ({hits.Count})";
        // Late results for the same search must not drop the highlight, or Enter would do nothing.
        string resultsQuery = _activeCategory + "|" + q;
        string? keep = resultsQuery == _resultsQuery ? (_resultsList.SelectedItem as StartMenuSearchItem)?.TargetPath : null;
        _resultsQuery = resultsQuery;
        _resultsList.ItemsSource = hits;
        if (hits.Count > 0)
        {
            _resultsList.SelectedIndex = Math.Max(0, keep == null ? 0 : hits.FindIndex(h => h.TargetPath == keep));
            if (_resultsList.SelectedIndex > 0) _resultsList.ScrollIntoView(_resultsList.SelectedItem);
        }
        HydrateResultIconsAsync(hits, Interlocked.Increment(ref _iconHydrateGen));
    }

    private void EnsureResultsScrollViewerHooked()
    {
        if (_scrollHooked) return;
        _resultsScrollViewer = FindVisualChild<ScrollViewer>(_resultsList);
        if (_resultsScrollViewer == null) return;
        _scrollHooked = true;
        _resultsScrollViewer.ScrollChanged += (_, _) =>
        {
            if (_resultsScrollViewer != null) HydrateVisibleResultIcons(_resultsScrollViewer);
        };
    }

    private void OnResultsPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        EnsureResultsScrollViewerHooked();
        var sv = _resultsScrollViewer;
        if (sv == null || sv.ScrollableHeight <= 0) return;

        if (Math.Abs(e.Delta) < 120)
        {
            // Precision touchpad micro-deltas: scroll 1:1 immediately with zero artificial spring lag.
            _scrollSpring.Stop();
            double next = Math.Max(0.0, Math.Min(sv.ScrollableHeight, sv.VerticalOffset - e.Delta * 0.48));
            sv.ScrollToVerticalOffset(next);
        }
        else
        {
            // Discrete mouse wheel notch: critically damped pixel glide.
            double baseOffset = _scrollSpring.IsRunning ? _scrollSpring.Target : sv.VerticalOffset;
            if (!_scrollSpring.IsRunning) _scrollSpring.SnapTo(sv.VerticalOffset);
            double target = Math.Max(0.0, Math.Min(sv.ScrollableHeight, baseOffset - Math.Sign(e.Delta) * 108.0));
            _scrollSpring.SetTarget(target);
        }
        e.Handled = true;
    }

    private void HydrateVisibleResultIcons(ScrollViewer sv)
    {
        if (_resultsList.ItemsSource is not IReadOnlyList<StartMenuSearchItem> items || items.Count == 0) return;
        int first = Math.Max(0, (int)Math.Floor(sv.VerticalOffset / 46.0));
        var slice = items.Skip(first).Take(14).Where(it => it.NeedsAsyncIconLoad).ToList();
        if (slice.Count == 0) return;
        int gen = Interlocked.Increment(ref _iconHydrateGen);
        HydrateResultIconsAsync(slice, gen);
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T typed) return typed;
            var nested = FindVisualChild<T>(child);
            if (nested != null) return nested;
        }
        return null;
    }

    private void HydrateResultIconsAsync(IReadOnlyList<StartMenuSearchItem> items, int gen)
    {
        var pending = items.Where(it => it.NeedsAsyncIconLoad).Take(12).ToList();
        if (pending.Count == 0) return;

        Task.Run(() =>
        {
            for (int i = 0; i < pending.Count; i++)
            {
                if (gen != _iconHydrateGen) return;
                var item = pending[i];
                if (item.ResolveIconOnBackgroundThread())
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (gen == _iconHydrateGen) item.NotifyIconUpdated();
                    }), DispatcherPriority.Background);
                }
            }
        });
    }

    private void TriggerLiveWindowsIndexSearch()
    {
        string q = (_searchBox.Text ?? string.Empty).Trim();
        if (q.Length < 2) return;
        if (!_activeCategory.Equals("All", StringComparison.OrdinalIgnoreCase) &&
            !_activeCategory.Equals("Files", StringComparison.OrdinalIgnoreCase))
            return;

        int gen = Interlocked.Increment(ref _searchGen);
        Task.Run(() =>
        {
            var indexed = StartMenuAppCatalog.QueryWindowsSearchIndex(q, 30);
            if (indexed.Count == 0) return;

            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (gen != _searchGen || !IsVisible) return;
                if (!string.Equals((_searchBox.Text ?? string.Empty).Trim(), q, StringComparison.Ordinal)) return;
                UpdateRightPaneView(indexed);
            }));
        });
    }

    private void RebuildCategoryPills()
    {
        _categoryPillsPanel.Children.Clear();
        var mutedBrush = FrozenBrush(_inkSecondary);
        var activePillInk = FrozenBrush(_isDark
            ? Color.FromRgb(
                (byte)Math.Min(255, Math.Round(_accentColor.R + (255 - _accentColor.R) * 0.55)),
                (byte)Math.Min(255, Math.Round(_accentColor.G + (255 - _accentColor.G) * 0.55)),
                (byte)Math.Min(255, Math.Round(_accentColor.B + (255 - _accentColor.B) * 0.55)))
            : _accentColor);

        foreach (string cat in new[] { "All", "Apps", "Files", "Settings" })
        {
            string captured = cat;
            bool active = string.Equals(_activeCategory, cat, StringComparison.OrdinalIgnoreCase);
            var pill = new Border
            {
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(14, 5, 14, 5),
                Margin = new Thickness(0, 0, 8, 0),
                BorderThickness = new Thickness(1),
                BorderBrush = active ? FrozenBrush(Color.FromArgb(145, _accentColor.R, _accentColor.G, _accentColor.B)) : _cardRimBrush,
                Background = active ? _accentSoftBrush : Brushes.Transparent,
                Cursor = Cursors.Hand,
                Child = new TextBlock
                {
                    Text = cat,
                    FontSize = 11.5,
                    FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = active ? activePillInk : mutedBrush
                }
            };
            pill.MouseEnter += (_, _) => { if (!active) pill.Background = _hoverBrush; };
            pill.MouseLeave += (_, _) => { if (!active) pill.Background = Brushes.Transparent; };
            pill.MouseLeftButtonUp += (_, _) =>
            {
                _activeCategory = captured;
                _showingAllApps = false;
                RebuildCategoryPills();
                UpdateRightPaneView();
            };
            _categoryPillsPanel.Children.Add(pill);
        }
    }

    private void RebuildQuickLinks()
    {
        _quickLinksGrid.Children.Clear();
        var inkBrush = FrozenBrush(_inkPrimary);
        var mutedBrush = FrozenBrush(_inkSecondary);
        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var links = new (string Label, string Target, string Icon)[]
        {
            ("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "M 3,3 H 9 L 11,5 H 15 V 15 H 3 Z"),
            ("Downloads", System.IO.Path.Combine(user, "Downloads"), "M 9,3 V 11 M 5.5,8 L 9,11.5 L 12.5,8 M 3,14.5 H 15"),
            ("Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "M 2.5,4 H 15.5 V 14 H 2.5 Z M 2.5,12 L 6.5,8.5 L 10,11.5 L 12.5,9.5 L 15.5,12"),
            ("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "M 2.5,3.5 H 15.5 V 12.5 H 2.5 Z M 6,15 H 12 M 9,12.5 V 15"),
            ("This PC", "shell:MyComputerFolder", "M 3,3 H 15 V 11 H 3 Z M 7,14 H 11"),
            ("Settings", "ms-settings:", SettingsGearPath)
        };

        for (int i = 0; i < links.Length; i++)
        {
            var (label, target, iconData) = links[i];
            string t = target;
            var btn = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = Brushes.Transparent,
                Padding = new Thickness(8, 7, 6, 7),
                Margin = new Thickness(0, 0, i % 2 == 0 ? 4 : 0, 2),
                Cursor = Cursors.Hand
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(iconData),
                Stroke = mutedBrush,
                StrokeThickness = 1.35,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Width = 13,
                Height = 13,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            row.Children.Add(new TextBlock { Text = label, FontSize = 11.5, Foreground = inkBrush, TextTrimming = TextTrimming.CharacterEllipsis });
            btn.Child = row;
            btn.MouseEnter += (_, _) => btn.Background = _hoverBrush;
            btn.MouseLeave += (_, _) => btn.Background = Brushes.Transparent;
            btn.MouseLeftButtonUp += (_, _) => { Hide(); LaunchTarget(t, null); };
            _quickLinksGrid.Children.Add(btn);
        }
    }

    private void RebuildTasksUI()
    {
        _tasksListPanel.Children.Clear();
        var inkBrush = FrozenBrush(_inkPrimary);
        var mutedBrush = FrozenBrush(_inkSecondary);
        var accentBrush = FrozenBrush(_accentColor);

        // Room for four: the newest open ones first. The To-do widget shows the whole list.
        foreach (var item in _tasks.OrderByDescending(t => t.Done).Skip(Math.Max(0, _tasks.Count - 4)))
        {
            var row = new Grid { Margin = new Thickness(4, 3, 2, 3), Cursor = Cursors.Hand };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            row.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 2,6.5 L 5,9.5 L 10.5,3"),
                Stroke = item.Done ? accentBrush : mutedBrush,
                StrokeThickness = 1.6,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Width = 11,
                Height = 11,
                Opacity = item.Done ? 1.0 : 0.45,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            });

            var tb = new TextBlock
            {
                Text = item.Text,
                FontSize = 11.5,
                Foreground = item.Done ? mutedBrush : inkBrush,
                TextDecorations = item.Done ? TextDecorations.Strikethrough : null,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(tb, 1);
            row.Children.Add(tb);

            row.MouseLeftButtonUp += (_, _) =>
            {
                item.Done = !item.Done;
                DailyData.SaveTasks();
            };

            var ctx = new ContextMenu();
            var del = new MenuItem { Header = "Remove task" };
            del.Click += (_, _) =>
            {
                _tasks.Remove(item);
                DailyData.SaveTasks();
            };
            ctx.Items.Add(del);
            row.ContextMenu = ctx;

            _tasksListPanel.Children.Add(row);
        }
    }

    private void RebuildPinnedGrid()
    {
        _pinnedGrid.Children.Clear();
        var inkBrush = FrozenBrush(_inkPrimary);
        int maxPinned = _pinnedColumns * 3;
        int hidden = _pinnedApps.Count - maxPinned;
        _pinnedHeading.Text = hidden > 0 ? $"Pinned · {hidden} more don't fit" : "Pinned";

        foreach (var app in _pinnedApps.Take(maxPinned))
        {
            var captured = app;
            var tile = new Border
            {
                Width = 112,
                CornerRadius = new CornerRadius(13),
                Padding = new Thickness(8, 12, 8, 11),
                Margin = new Thickness(0, 0, 4, 4),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand
            };
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            BitmapSource? icon = ResolvePinnedIcon(app.TargetPath);
            if (icon != null)
            {
                var img = new Image { Source = icon, Width = 34, Height = 34, HorizontalAlignment = HorizontalAlignment.Center };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                sp.Children.Add(img);
            }
            sp.Children.Add(new TextBlock
            {
                Text = app.Name,
                FontSize = 11.5,
                Foreground = inkBrush,
                Margin = new Thickness(0, 8, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 96
            });
            tile.Child = sp;
            AttachPressFeedback(tile);
            tile.MouseEnter += (_, _) => tile.Background = _hoverBrush;
            tile.MouseLeave += (_, _) => tile.Background = Brushes.Transparent;
            tile.MouseLeftButtonUp += (_, _) =>
            {
                if (WantsAdmin) { RunAsAdmin(captured.TargetPath, captured.Arguments); return; }
                HideImmediate();
                LaunchTarget(captured.TargetPath, captured.Arguments);
            };

            var ctx = new ContextMenu();
            var unpinItem = new MenuItem { Header = $"Unpin {captured.Name}" };
            unpinItem.Click += (_, _) =>
            {
                _pinnedApps.RemoveAll(p => string.Equals(p.TargetPath, captured.TargetPath, StringComparison.OrdinalIgnoreCase) &&
                                           string.Equals(p.Name, captured.Name, StringComparison.OrdinalIgnoreCase));
                RebuildPinnedGrid();
                _onPinnedAppsChanged?.Invoke(_pinnedApps.Select(a => a.Clone()).ToList());
            };
            ctx.Items.Add(unpinItem);
            AddAppActions(ctx, captured.TargetPath, captured.Arguments, canUninstall: true);
            tile.ContextMenu = ctx;

            _pinnedGrid.Children.Add(tile);
        }
    }

    private void RebuildRecentGrid()
    {
        _recentGrid.Children.Clear();
        var inkBrush = FrozenBrush(_inkPrimary);
        var mutedBrush = FrozenBrush(_inkSecondary);
        var list = _recentFiles.Take(3).ToList();

        if (list.Count == 0)
        {
            _recentSection.Visibility = _catalogLoaded ? Visibility.Collapsed : Visibility.Visible;
            return;
        }
        _recentSection.Visibility = Visibility.Visible;

        for (int i = 0; i < list.Count; i++)
        {
            var captured = list[i];
            var card = new Border
            {
                CornerRadius = new CornerRadius(13),
                BorderThickness = new Thickness(1),
                BorderBrush = _cardRimBrush,
                Background = _cardFillBrush,
                Padding = new Thickness(12, 11, 12, 11),
                Margin = new Thickness(0, 0, i < 2 ? 10 : 0, 0),
                Cursor = Cursors.Hand
            };
            var stack = new StackPanel();

            var img = new Image { Source = captured.Icon, Width = 26, Height = 26, HorizontalAlignment = HorizontalAlignment.Left };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            stack.Children.Add(img);

            stack.Children.Add(new TextBlock
            {
                Text = captured.Name,
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                Foreground = inkBrush,
                Margin = new Thickness(0, 10, 0, 2),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            stack.Children.Add(new TextBlock { Text = captured.TimeAgo, FontSize = 10, Foreground = mutedBrush });

            card.Child = stack;
            AttachPressFeedback(card);
            card.MouseEnter += (_, _) => card.Background = _hoverBrush;
            card.MouseLeave += (_, _) => card.Background = _cardFillBrush;
            card.MouseLeftButtonUp += (_, _) =>
            {
                HideImmediate();
                LaunchTarget(captured.TargetPath, null);
            };
            _recentGrid.Children.Add(card);
        }
    }

    private void OnResultsContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (_resultsList.SelectedItem is not StartMenuSearchItem item || item.Kind == "Calculator")
        {
            e.Handled = true;
            return;
        }

        string target = item.TargetPath;
        bool alreadyPinned = _pinnedApps.Any(p => string.Equals(p.Name, item.Title, StringComparison.OrdinalIgnoreCase));
        var menu = new ContextMenu();

        if (item.Kind == "App")
        {
            var pinItem = new MenuItem { Header = alreadyPinned ? $"Unpin {item.Title}" : $"Pin {item.Title} to Start & Dock" };
            pinItem.Click += (_, _) =>
            {
                if (alreadyPinned)
                {
                    _pinnedApps.RemoveAll(p => string.Equals(p.Name, item.Title, StringComparison.OrdinalIgnoreCase));
                }
                else
                {
                    _pinnedApps.Add(new AuraDockAppItem { Name = item.Title, TargetPath = target });
                }
                RebuildPinnedGrid();
                _onPinnedAppsChanged?.Invoke(_pinnedApps.Select(a => a.Clone()).ToList());
            };
            menu.Items.Add(pinItem);
        }

        AddAppActions(menu, target, item.Arguments, canUninstall: item.Kind == "App");

        if (menu.Items.Count == 0) { e.Handled = true; return; }
        _resultsList.ContextMenu = menu;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_outerHost.CacheMode != null && !_isClosing) _outerHost.CacheMode = null;
        if (e.Key == Key.Escape)
        {
            if (_powerConfirmPill.Visibility == Visibility.Visible) HidePowerConfirm();
            else DismissAnimated();
            e.Handled = true;
        }
        else if (e.Key == Key.Down && _searchResultsView.Visibility == Visibility.Visible)
        {
            if (_resultsList.Items.Count > 0)
            {
                _resultsList.SelectedIndex = Math.Min(_resultsList.Items.Count - 1, _resultsList.SelectedIndex + 1);
                _resultsList.ScrollIntoView(_resultsList.SelectedItem);
            }
            e.Handled = true;
        }
        else if (e.Key == Key.Up && _searchResultsView.Visibility == Visibility.Visible)
        {
            if (_resultsList.Items.Count > 0)
            {
                _resultsList.SelectedIndex = Math.Max(0, _resultsList.SelectedIndex - 1);
                _resultsList.ScrollIntoView(_resultsList.SelectedItem);
            }
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && _searchResultsView.Visibility == Visibility.Visible && !_newTaskBox.IsFocused)
        {
            ExecuteSelectedResult();
            e.Handled = true;
        }
    }

    private void ExecuteSelectedResult()
    {
        if (_resultsList.SelectedItem is not StartMenuSearchItem item) return;
        if (item.Kind == "Calculator" && item.TargetPath.StartsWith("clipboard:", StringComparison.Ordinal))
        {
            try { Clipboard.SetText(item.TargetPath.Substring("clipboard:".Length)); } catch { }
            Hide();
            return;
        }
        if (string.Equals(item.TargetPath, "zeroaura://open", StringComparison.OrdinalIgnoreCase))
        {
            Hide();
            _onOpenPersonalization?.Invoke();
            return;
        }
        if (WantsAdmin && item.Kind == "App") { RunAsAdmin(item.TargetPath, item.Arguments); return; }
        Hide();
        LaunchTarget(item.TargetPath, item.Arguments);
    }

    private Border MakeSidebarCard()
    {
        var b = new Border
        {
            CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 9, 14, 9),
            Margin = new Thickness(0, 0, 0, 8)
        };
        _sideCards.Add(b);
        return b;
    }

    private Border MakeIconButton(string pathData, string tooltip, Action onClick)
    {
        var path = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(pathData),
            StrokeThickness = 1.5,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Width = 14,
            Height = 14,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        _actionIconPaths.Add(path);

        var btn = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(1, 0, 1, 0),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            ToolTip = tooltip,
            Child = path
        };
        btn.MouseEnter += (_, _) => btn.Background = _hoverBrush;
        btn.MouseLeave += (_, _) => btn.Background = Brushes.Transparent;
        btn.MouseLeftButtonUp += (_, _) => onClick();
        return btn;
    }

    private Border MakeShellIconButton(BitmapSource? icon, string fallbackPathData, string tooltip, Action onClick)
    {
        if (icon == null) return MakeIconButton(fallbackPathData, tooltip, onClick);
        var img = new Image
        {
            Source = icon,
            Width = 18,
            Height = 18,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var btn = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(1, 0, 1, 0),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            ToolTip = tooltip,
            Child = img
        };
        btn.MouseEnter += (_, _) => btn.Background = _hoverBrush;
        btn.MouseLeave += (_, _) => btn.Background = Brushes.Transparent;
        btn.MouseLeftButtonUp += (_, _) => onClick();
        return btn;
    }

    private Border WrapSmallMediaBtn(UIElement glyph, string tooltip, Action onClick)
    {
        var b = new Border
        {
            Width = 21, // three of them share the row with the song title
            Height = 26,
            CornerRadius = new CornerRadius(13),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            ToolTip = tooltip,
            Child = glyph
        };
        b.MouseEnter += (_, _) => b.Background = _hoverBrush;
        b.MouseLeave += (_, _) => b.Background = Brushes.Transparent;
        b.MouseLeftButtonUp += (_, e) => { onClick(); e.Handled = true; };
        return b;
    }

    private DataTemplate BuildSearchResultTemplate()
    {
        var tpl = new DataTemplate(typeof(StartMenuSearchItem));
        var grid = new FrameworkElementFactory(typeof(Grid));
        grid.SetValue(HeightProperty, 46.0);
        grid.SetValue(MarginProperty, new Thickness(10, 0, 10, 0));
        var c0 = new FrameworkElementFactory(typeof(ColumnDefinition));
        c0.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
        var c1 = new FrameworkElementFactory(typeof(ColumnDefinition));
        c1.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
        var c2 = new FrameworkElementFactory(typeof(ColumnDefinition));
        c2.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
        grid.AppendChild(c0);
        grid.AppendChild(c1);
        grid.AppendChild(c2);

        var img = new FrameworkElementFactory(typeof(Image));
        img.SetBinding(Image.SourceProperty, new System.Windows.Data.Binding("Icon"));
        img.SetValue(WidthProperty, 24.0);
        img.SetValue(HeightProperty, 24.0);
        img.SetValue(MarginProperty, new Thickness(0, 0, 12, 0));
        img.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        grid.AppendChild(img);

        var stack = new FrameworkElementFactory(typeof(StackPanel));
        stack.SetValue(Grid.ColumnProperty, 1);
        stack.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);

        var title = new FrameworkElementFactory(typeof(TextBlock));
        title.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Title"));
        title.SetValue(TextBlock.FontSizeProperty, 13.0);
        title.SetValue(TextBlock.FontWeightProperty, FontWeights.Medium);
        title.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        stack.AppendChild(title);

        var sub = new FrameworkElementFactory(typeof(TextBlock));
        sub.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Subtitle"));
        sub.SetValue(TextBlock.FontSizeProperty, 10.5);
        sub.SetValue(OpacityProperty, 0.72);
        sub.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        stack.AppendChild(sub);
        grid.AppendChild(stack);

        var badge = new FrameworkElementFactory(typeof(TextBlock));
        badge.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Kind"));
        badge.SetValue(Grid.ColumnProperty, 2);
        badge.SetValue(TextBlock.FontSizeProperty, 10.5);
        badge.SetValue(OpacityProperty, 0.56);
        badge.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        badge.SetValue(MarginProperty, new Thickness(10, 0, 2, 0));
        grid.AppendChild(badge);

        tpl.VisualTree = grid;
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
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
        bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        bd.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        tpl.VisualTree = bd;

        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, _hoverBrush, "RowBd"));
        tpl.Triggers.Add(hover);

        var sel = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        sel.Setters.Add(new Setter(Border.BackgroundProperty, _accentSoftBrush, "RowBd"));
        tpl.Triggers.Add(sel);

        style.Setters.Add(new Setter(TemplateProperty, tpl));
        return style;
    }

    private static string BuildGreeting(string user)
    {
        int hr = DateTime.Now.Hour;
        string part = hr < 12 ? "Good morning" : (hr < 18 ? "Good afternoon" : "Good evening");
        return $"{part}, {user}";
    }

    private static BitmapSource? TryLoadWindowsAccountPicture()
    {
        try
        {
            var sb = new System.Text.StringBuilder(520);
            GetUserTilePath(null, 0x80000000u, sb, sb.Capacity);
            string path = sb.ToString();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;

            var fi = new FileInfo(path);
            if (fi.Length == 0) return null;

            // Skip Windows' generic blank silhouette placeholder so our crisp initials badge shows instead.
            string defaultBmp = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "Microsoft", "User Account Pictures", "user.bmp");
            if (File.Exists(defaultBmp) && fi.Length == new FileInfo(defaultBmp).Length)
            {
                return null;
            }

            byte[] bytes = File.ReadAllBytes(path);
            using var ms = new MemoryStream(bytes, writable: false);
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.StreamSource = ms;
            bi.DecodePixelWidth = 80;
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch
        {
            return null;
        }
    }

    private static string GetUserInitials(string userName)
    {
        var parts = userName.Split(new[] { ' ', '.', '_', '-' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2) return char.ToUpperInvariant(parts[0][0]).ToString() + char.ToUpperInvariant(parts[1][0]);
        return userName.Length >= 1 ? char.ToUpperInvariant(userName[0]).ToString() : "U";
    }

    private static bool WantsAdmin => Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift);

    private const string TerminalApp = AppsFolder + "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App";
    private const string AppsFolder = @"shell:AppsFolder\";

    private void AddAppActions(ContextMenu menu, string target, string? args, bool canUninstall)
    {
        void Add(string header, Action action)
        {
            var entry = new MenuItem { Header = header };
            entry.Click += (_, _) => action();
            menu.Items.Add(entry);
        }

        if (target.Equals("wt.exe", StringComparison.OrdinalIgnoreCase)) target = TerminalApp;
        string? program = null;
        try { program = StartMenuAppCatalog.ProgramPath(target); } catch { }
        bool isStoreApp = target.StartsWith(AppsFolder, StringComparison.OrdinalIgnoreCase) && target.IndexOf('!') > 0;
        bool canElevate = isStoreApp
            ? target.IndexOf("Terminal", StringComparison.OrdinalIgnoreCase) >= 0 || target.IndexOf("PowerShell", StringComparison.OrdinalIgnoreCase) >= 0
            : program != null && System.IO.Path.GetExtension(program).ToLowerInvariant() is ".exe" or ".bat" or ".cmd" or ".msc";

        if (canElevate) Add("Run as administrator", () => RunAsAdmin(target, args));

        string? location = program ?? (target.IndexOf(@":\") == 1 && Directory.Exists(target) ? target : null);
        if (location != null)
        {
            Add("Open file location", () =>
            {
                Hide();
                try { Process.Start(SystemPrograms.StartInfo("explorer.exe", $"/select,\"{location}\"")); } catch { }
            });
        }

        if (canUninstall && (isStoreApp || (program != null && !SystemPrograms.IsPartOfWindows(program))))
        {
            // Like the Windows Start menu, this opens Windows' own list, where the user picks Uninstall.
            Add("Uninstall…", () => { Hide(); LaunchTarget("ms-settings:appsfeatures", null); });
        }
    }

    /// <summary>The menu stays up until Windows has asked: a request from a hidden app waits unseen in the taskbar.</summary>
    private void RunAsAdmin(string target, string? args)
    {
        var thread = new System.Threading.Thread(() =>
        {
            try
            {
                var info = SystemPrograms.StartInfo(target, args);
                info.Verb = "runas";
                Process.Start(info);
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { } // The user said no.
            catch { LaunchTarget(target, args); } // Most Store apps cannot run as administrator.
            Dispatcher.BeginInvoke(new Action(() => { if (IsVisible) HideImmediate(); }));
        });
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
    }

    private static void LaunchTarget(string target, string? args)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(target)) return;
            if (target.StartsWith(@"shell:AppsFolder\", StringComparison.OrdinalIgnoreCase))
            {
                Process.Start(SystemPrograms.StartInfo("explorer.exe", target));
                return;
            }
            Process.Start(SystemPrograms.StartInfo(target, args));
        }
        catch (Exception ex) { SystemPrograms.ReportLaunchFailure(target, ex); }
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

    private static SolidColorBrush FrozenBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static void AttachPressFeedback(Border el)
    {
        var sc = new ScaleTransform(1.0, 1.0);
        el.RenderTransformOrigin = new Point(0.5, 0.5);
        el.RenderTransform = sc;
        el.MouseLeftButtonDown += (_, _) =>
        {
            if (AuraMotion.ShouldReduceMotion) return;
            sc.ScaleX = 0.97;
            sc.ScaleY = 0.97;
        };
        el.MouseLeftButtonUp += (_, _) =>
        {
            sc.ScaleX = 1.0;
            sc.ScaleY = 1.0;
        };
        el.MouseLeave += (_, _) =>
        {
            sc.ScaleX = 1.0;
            sc.ScaleY = 1.0;
        };
    }

    /// <summary>
    /// Small labels, a step brighter over dark glass so they stay sharp over vivid wallpapers.
    /// Over a backdrop that fights the text they move closer to the main text color.
    /// </summary>
    private Color MutedInk(bool strong)
    {
        double t = strong ? 0.78 : _isDark ? 0.32 : 0.0;
        double to = _isDark ? 255.0 : 0.0;
        byte Mix(byte c) => (byte)Math.Round(c + (to - c) * t);
        return Color.FromRgb(Mix(_rawInkSecondary.R), Mix(_rawInkSecondary.G), Mix(_rawInkSecondary.B));
    }

    /// <summary>
    /// Tints the glass just enough to read the text over what is behind the menu right now, and only where it is
    /// needed: a bright sky is toned down while the dark sea below stays clear. Over a wallpaper that
    /// already suits the theme nothing changes. Returns true when the small labels need their other color.
    /// </summary>
    private bool FitTintToBackdrop()
    {
        if (_reducedTransparency) { _readabilityTint.Background = null; return false; }
        if (_backdropImage.Source is not BitmapSource shot || _glassTintLayer.Background is not GradientBrush glass) return false;

        const int cols = 16, rows = 10;
        var cells = AverageCells(shot, cols, rows);
        Color tint = _isDark ? Color.FromRgb(0x0A, 0x10, 0x1C) : Colors.White;
        // Cards add a little white of their own over the glass.
        AuraRgb card = _isDark ? new AuraRgb(26, 255, 255, 255) : new AuraRgb(0, 255, 255, 255);

        double[] Needed(Color ink)
        {
            var need = new double[cells.Length];
            for (int i = 0; i < cells.Length; i++)
            {
                Color g = ColorAt(glass, ((i % cols + 0.5) / cols + (i / cols + 0.5) / rows) * 0.5);
                need[i] = ContrastMath.TintForContrast(cells[i], Rgb(tint), Rgb(ink), 4.5, Rgb(g), card);
            }
            return need;
        }

        bool before = _brightBackdrop;
        // A bright icon or two must not change the whole menu.
        _brightBackdrop = Needed(MutedInk(false)).Count(n => n > 0.0) > cells.Length / 12;
        _readabilityTint.Background = _brightBackdrop ? TintMap(Needed(MutedInk(true)), cols, rows, tint) : null;
        return before != _brightBackdrop;
    }

    /// <summary>One soft-edged pixel per cell, stretched over the menu.</summary>
    private static Brush TintMap(double[] need, int cols, int rows, Color tint)
    {
        var px = new byte[need.Length * 4];
        for (int i = 0; i < need.Length; i++)
        {
            double sum = 0; int n = 0;
            for (int y = Math.Max(0, i / cols - 1); y <= Math.Min(rows - 1, i / cols + 1); y++)
            {
                for (int x = Math.Max(0, i % cols - 1); x <= Math.Min(cols - 1, i % cols + 1); x++, n++) sum += need[y * cols + x];
            }
            px[i * 4] = tint.B; px[i * 4 + 1] = tint.G; px[i * 4 + 2] = tint.R;
            px[i * 4 + 3] = (byte)Math.Round(255 * Math.Max(need[i], sum / n));
        }
        var map = BitmapSource.Create(cols, rows, 96, 96, PixelFormats.Bgra32, null, px, cols * 4);
        // Half a pixel in on every side, or the stretched edge fades out.
        var brush = new ImageBrush(map) { Stretch = Stretch.Fill, Viewbox = new Rect(0.5 / cols, 0.5 / rows, 1.0 - 1.0 / cols, 1.0 - 1.0 / rows) };
        brush.Freeze();
        return brush;
    }

    private static AuraRgb Rgb(Color c) => new(c.A, c.R, c.G, c.B);

    private static AuraRgb[] AverageCells(BitmapSource shot, int cols, int rows)
    {
        var bmp = new FormatConvertedBitmap(shot, PixelFormats.Bgr32, null, 0);
        int w = bmp.PixelWidth, h = bmp.PixelHeight;
        var px = new byte[w * h * 4];
        bmp.CopyPixels(px, w * 4, 0);
        var cells = new AuraRgb[cols * rows];
        for (int i = 0; i < cells.Length; i++)
        {
            int x0 = i % cols * w / cols, x1 = Math.Max(x0 + 1, (i % cols + 1) * w / cols);
            int y0 = i / cols * h / rows, y1 = Math.Max(y0 + 1, (i / cols + 1) * h / rows);
            long r = 0, g = 0, b = 0, n = 0;
            for (int y = y0; y < y1 && y < h; y++)
            {
                for (int x = x0; x < x1 && x < w; x++, n++)
                {
                    int p = (y * w + x) * 4;
                    b += px[p]; g += px[p + 1]; r += px[p + 2];
                }
            }
            n = Math.Max(1, n);
            cells[i] = new AuraRgb(255, (byte)(r / n), (byte)(g / n), (byte)(b / n));
        }
        return cells;
    }

    private static Color ColorAt(GradientBrush brush, double at)
    {
        GradientStop a = brush.GradientStops[0];
        foreach (GradientStop b in brush.GradientStops)
        {
            if (b.Offset >= at)
            {
                double t = b.Offset > a.Offset ? (at - a.Offset) / (b.Offset - a.Offset) : 0.0;
                byte Mix(byte x, byte y) => (byte)Math.Round(x + (y - x) * t);
                return Color.FromArgb(Mix(a.Color.A, b.Color.A), Mix(a.Color.R, b.Color.R), Mix(a.Color.G, b.Color.G), Mix(a.Color.B, b.Color.B));
            }
            a = b;
        }
        return a.Color;
    }

    private static Brush MakeGlassFill(bool isDark, Color surface, bool reducedTransparency, double opacity = 0.88)
    {
        if (reducedTransparency) return FrozenBrush(Color.FromArgb(246, surface.R, surface.G, surface.B));
        // Drives the live Opacity slider (15%..100%) visibly over the real 1/4-res Gaussian blurred backdrop.
        double t = Math.Max(0.0, Math.Min(1.0, (opacity - 0.15) / 0.85));
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        if (isDark)
        {
            byte topA = (byte)Math.Round(40 + t * 144);
            byte midA = (byte)Math.Round(10 + t * 44);
            byte botA = (byte)Math.Round(60 + t * 154);
            b.GradientStops.Add(new GradientStop(Color.FromArgb(topA, 0x14, 0x1E, 0x2E), 0.0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(midA, 0x7A, 0xA4, 0xDC), 0.28));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(botA, 0x0A, 0x10, 0x1C), 1.0));
        }
        else
        {
            byte topA = (byte)Math.Round(60 + t * 145);
            byte botA = (byte)Math.Round(78 + t * 145);
            b.GradientStops.Add(new GradientStop(Color.FromArgb(topA, 255, 255, 255), 0.0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(botA, 0xE6, 0xEE, 0xF9), 1.0));
        }
        b.Freeze();
        return b;
    }

    private static LinearGradientBrush MakeGlassRim(bool isDark) => isDark ? SharedGlassRimDark : SharedGlassRimLight;

    private static LinearGradientBrush CreateGlassRim(bool isDark)
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        if (isDark)
        {
            b.GradientStops.Add(new GradientStop(Color.FromArgb(92, 255, 255, 255), 0.0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(24, 255, 255, 255), 0.5));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(46, 255, 255, 255), 1.0));
        }
        else
        {
            b.GradientStops.Add(new GradientStop(Color.FromArgb(230, 255, 255, 255), 0.0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(72, 145, 160, 185), 1.0));
        }
        b.Freeze();
        return b;
    }

    private static DropShadowEffect MakeSoftShadow(bool isDark) => isDark ? SharedShadowDark : SharedShadowLight;

    private static DropShadowEffect CreateSoftShadow(bool isDark)
    {
        var eff = new DropShadowEffect
        {
            Color = isDark ? Colors.Black : Color.FromRgb(0x18, 0x22, 0x35),
            BlurRadius = 34,
            ShadowDepth = 10,
            Direction = 270,
            Opacity = isDark ? 0.48 : 0.20,
            RenderingBias = RenderingBias.Performance
        };
        eff.Freeze();
        return eff;
    }

    /// <summary>
    /// Renders a 1:1 visual snapshot of the airy 26px-rounded Start Menu above the Floating Dock.
    /// </summary>
    public static void RenderStartMenuCloseup(string outPath, bool isDark, Color accentColor, string? wallpaperPath = null)
    {
        const int width = 1040;
        const int height = 700;
        const double previewW = 824.0;
        const double previewH = 588.0;
        var surface = isDark ? Color.FromRgb(0x14, 0x18, 0x22) : Color.FromRgb(0xF6, 0xF8, 0xFC);
        var ink = isDark ? Color.FromRgb(0xF5, 0xF7, 0xFB) : Color.FromRgb(0x0F, 0x17, 0x2A);
        var muted = isDark ? Color.FromRgb(0xA9, 0xB5, 0xC9) : Color.FromRgb(0x47, 0x55, 0x69);
        var cardBg = FrozenBrush(Color.FromArgb(isDark ? (byte)12 : (byte)125, 255, 255, 255));
        var cardRim = FrozenBrush(Color.FromArgb(isDark ? (byte)20 : (byte)44, isDark ? (byte)255 : (byte)148, isDark ? (byte)255 : (byte)163, isDark ? (byte)255 : (byte)184));
        var divBrush = FrozenBrush(Color.FromArgb(isDark ? (byte)28 : (byte)24, isDark ? (byte)255 : (byte)15, isDark ? (byte)255 : (byte)23, isDark ? (byte)255 : (byte)42));
        var accentSoft = FrozenBrush(Color.FromArgb(46, accentColor.R, accentColor.G, accentColor.B));

        var root = new Canvas { Width = width, Height = height };
        if (!string.IsNullOrWhiteSpace(wallpaperPath) && File.Exists(wallpaperPath))
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.UriSource = new Uri(wallpaperPath, UriKind.Absolute);
            bi.DecodePixelWidth = 1280;
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.EndInit();
            bi.Freeze();
            root.Children.Add(new Image { Source = bi, Width = width, Height = height, Stretch = Stretch.UniformToFill });
            root.Children.Add(new Rectangle { Width = width, Height = height, Fill = FrozenBrush(Color.FromArgb(isDark ? (byte)54 : (byte)24, 8, 12, 20)) });

            // Simulate live 1/4-res Liquid Glass Gaussian blur + rounded clip matching live 18px Start Menu
            var blurLayer = new Border
            {
                Width = previewW,
                Height = previewH,
                Clip = new RectangleGeometry(new Rect(0, 0, previewW, previewH), CornerRadiusPx, CornerRadiusPx),
                Child = new Image
                {
                    Source = bi,
                    Width = width,
                    Height = height,
                    Stretch = Stretch.UniformToFill,
                    Margin = new Thickness(-(width - previewW) * 0.5, -18, 0, 0),
                    Effect = SharedGlassBlur
                }
            };
            Canvas.SetLeft(blurLayer, (width - previewW) * 0.5);
            Canvas.SetTop(blurLayer, 18);
            root.Children.Add(blurLayer);
        }

        var card = new Border
        {
            Width = previewW,
            Height = previewH,
            CornerRadius = new CornerRadius(CornerRadiusPx),
            BorderThickness = new Thickness(1),
            BorderBrush = MakeGlassRim(isDark),
            Background = MakeGlassFill(isDark, surface, false, 0.77),
            ClipToBounds = true
        };

        var mainGrid = new Grid();
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var panes = new Grid();
        panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(266) });
        panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var side = new Border
        {
            Background = FrozenBrush(Color.FromArgb(isDark ? (byte)26 : (byte)28, isDark ? (byte)10 : (byte)222, isDark ? (byte)14 : (byte)229, isDark ? (byte)24 : (byte)244)),
            BorderBrush = FrozenBrush(Color.FromArgb(isDark ? (byte)24 : (byte)26, isDark ? (byte)255 : (byte)15, isDark ? (byte)255 : (byte)23, isDark ? (byte)255 : (byte)42)),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(24, 22, 20, 16)
        };
        var sideStack = new StackPanel();
        var prof = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 18) };
        prof.Children.Add(new Border
        {
            Width = 40, Height = 40, CornerRadius = new CornerRadius(20),
            Background = accentSoft, Margin = new Thickness(0, 0, 12, 0),
            Child = new TextBlock { Text = "C", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = FrozenBrush(accentColor), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        });
        var gs = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        gs.Children.Add(new TextBlock { Text = "Good evening, carol", FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = FrozenBrush(ink) });
        gs.Children.Add(new TextBlock { Text = "ZERO AURA", FontSize = 11, Foreground = FrozenBrush(muted), Opacity = 0.8 });
        prof.Children.Add(gs);
        sideStack.Children.Add(prof);

        Border MakeCard(string heading, string line1, string line2, string badge)
        {
            var inner = new StackPanel();
            var hd = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            hd.Children.Add(new TextBlock { Text = heading, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = FrozenBrush(muted) });
            if (!string.IsNullOrEmpty(badge))
                hd.Children.Add(new Border { CornerRadius = new CornerRadius(11), Padding = new Thickness(8, 2.5, 8, 2.5), Background = FrozenBrush(Color.FromArgb(24, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Right, Child = new TextBlock { Text = badge, FontSize = 10, Foreground = FrozenBrush(ink) } });
            inner.Children.Add(hd);
            inner.Children.Add(new TextBlock { Text = line1, FontSize = 12.5, FontWeight = FontWeights.Medium, Foreground = FrozenBrush(ink) });
            inner.Children.Add(new TextBlock { Text = line2, FontSize = 10.5, Foreground = FrozenBrush(muted), Margin = new Thickness(0, 1, 0, 0) });
            return new Border { CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), BorderBrush = cardRim, Background = cardBg, Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 0, 0, 12), Child = inner };
        }
        sideStack.Children.Add(MakeCard("Today", DateTime.Now.ToString("dddd, MMM d"), DateTime.Now.ToString("HH:mm"), "19° · Clear"));
        sideStack.Children.Add(MakeCard("Now Playing", "Midnight Reflections", "Ambient Sessions", "SMTC"));

        sideStack.Children.Add(new TextBlock { Text = "Places", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = FrozenBrush(muted), Margin = new Thickness(8, 6, 0, 6) });
        var qg = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 14) };
        string[] qlabels = { "Documents", "Downloads", "Pictures", "Desktop", "This PC", "Settings" };
        for (int i = 0; i < qlabels.Length; i++)
        {
            qg.Children.Add(new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 7, 6, 7), Margin = new Thickness(0, 0, i % 2 == 0 ? 4 : 0, 2), Child = new TextBlock { Text = qlabels[i], FontSize = 11.5, Foreground = FrozenBrush(ink) } });
        }
        sideStack.Children.Add(qg);

        sideStack.Children.Add(new TextBlock { Text = "Tasks", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = FrozenBrush(muted), Margin = new Thickness(8, 0, 0, 6) });
        sideStack.Children.Add(new TextBlock { Text = "+  Add a task", FontSize = 11.5, Foreground = FrozenBrush(muted), Margin = new Thickness(8, 3, 0, 0) });
        side.Child = sideStack;
        panes.Children.Add(side);

        var right = new StackPanel { Margin = new Thickness(28, 22, 28, 16) };
        right.Children.Add(new Border
        {
            Height = 40, CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(1), BorderBrush = cardRim, Background = cardBg,
            Padding = new Thickness(15, 0, 12, 0), Margin = new Thickness(0, 0, 0, 14),
            Child = new TextBlock { Text = "Search apps or files...", FontSize = 13.5, Foreground = FrozenBrush(muted), VerticalAlignment = VerticalAlignment.Center }
        });
        var pills = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 18) };
        foreach (string c in new[] { "All", "Apps", "Files", "Settings" })
        {
            bool act = c == "All";
            pills.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 0, 8, 0),
                BorderThickness = new Thickness(1), BorderBrush = act ? FrozenBrush(Color.FromArgb(145, accentColor.R, accentColor.G, accentColor.B)) : cardRim,
                Background = act ? accentSoft : Brushes.Transparent,
                Child = new TextBlock { Text = c, FontSize = 11.5, FontWeight = act ? FontWeights.SemiBold : FontWeights.Normal, Foreground = act ? FrozenBrush(accentColor) : FrozenBrush(muted) }
            });
        }
        right.Children.Add(pills);

        var pHead = new Grid { Margin = new Thickness(4, 0, 2, 12) };
        pHead.Children.Add(new TextBlock { Text = "Pinned", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = FrozenBrush(muted) });
        pHead.Children.Add(new TextBlock { Text = "All apps  →", FontSize = 11.5, Foreground = FrozenBrush(muted), HorizontalAlignment = HorizontalAlignment.Right });
        right.Children.Add(pHead);

        var pinGrid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 22) };
        foreach (var (name, key) in new[]
        {
            ("File Explorer", "explorer"), ("Settings", "settings"), ("Terminal", "wt.exe"), ("Browser", "network"),
            ("This PC", "this-pc"), ("Gallery", "gallery"), ("Control", "control-panel"), ("Security", "uac-shield")
        })
        {
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(4, 12, 4, 11) };
            var ic = key == "wt.exe" ? ResolvePinnedIcon("wt.exe") : NativeStockIconExtractor.GetStockIcon(key);
            if (ic != null) sp.Children.Add(new Image { Source = ic, Width = 34, Height = 34, HorizontalAlignment = HorizontalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = name, FontSize = 11.5, Foreground = FrozenBrush(ink), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Center });
            pinGrid.Children.Add(sp);
        }
        right.Children.Add(pinGrid);

        var rHead = new Grid { Margin = new Thickness(4, 0, 2, 10) };
        rHead.Children.Add(new TextBlock { Text = "Recent Activity", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = FrozenBrush(muted) });
        rHead.Children.Add(new TextBlock { Text = "See all  →", FontSize = 11.5, Foreground = FrozenBrush(muted), HorizontalAlignment = HorizontalAlignment.Right });
        right.Children.Add(rHead);

        var recGrid = new UniformGrid { Columns = 3 };
        var recs = new[]
        {
            ("Design System.md", "15m ago", "file-text"), ("Roadmap.pdf", "1h ago", "file-pdf"), ("App.xaml.cs", "3h ago", "file-code")
        };
        for (int i = 0; i < recs.Length; i++)
        {
            var (rn, rt, rk) = recs[i];
            var stack = new StackPanel();
            var ic = NativeStockIconExtractor.GetStockIcon(rk);
            if (ic != null) stack.Children.Add(new Image { Source = ic, Width = 26, Height = 26, HorizontalAlignment = HorizontalAlignment.Left });
            stack.Children.Add(new TextBlock { Text = rn, FontSize = 11.5, FontWeight = FontWeights.Medium, Foreground = FrozenBrush(ink), Margin = new Thickness(0, 10, 0, 2), TextTrimming = TextTrimming.CharacterEllipsis });
            stack.Children.Add(new TextBlock { Text = rt, FontSize = 10, Foreground = FrozenBrush(muted) });
            recGrid.Children.Add(new Border { CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(1), BorderBrush = cardRim, Background = cardBg, Padding = new Thickness(12, 11, 12, 11), Margin = new Thickness(0, 0, i < 2 ? 10 : 0, 0), Child = stack });
        }
        right.Children.Add(recGrid);
        Grid.SetColumn(right, 1);
        panes.Children.Add(right);
        mainGrid.Children.Add(panes);

        var ft = new Border { BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = FrozenBrush(Color.FromArgb(isDark ? (byte)24 : (byte)26, isDark ? (byte)255 : (byte)15, isDark ? (byte)255 : (byte)23, isDark ? (byte)255 : (byte)42)), Padding = new Thickness(24, 12, 24, 12) };
        var fg = new Grid();
        var fl = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var explorerFooterIc = NativeStockIconExtractor.GetStockIcon("explorer");
        if (explorerFooterIc != null) fl.Children.Add(new Image { Source = explorerFooterIc, Width = 18, Height = 18, Margin = new Thickness(0, 0, 16, 0) });
        var terminalFooterIc = ResolvePinnedIcon("wt.exe");
        if (terminalFooterIc != null) fl.Children.Add(new Image { Source = terminalFooterIc, Width = 18, Height = 18, Margin = new Thickness(0, 0, 16, 0) });
        fl.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse(SettingsGearPath), Stroke = FrozenBrush(ink), StrokeThickness = 1.5, Width = 14, Height = 14, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center });
        fg.Children.Add(fl);
        var fr = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        foreach (string p in new[] { "M 13.5,3.2 A 6.8,6.8 0 1 0 16.8,13.5 A 5.4,5.4 0 1 1 13.5,3.2 Z", "M 16,10 A 6,6 0 1 1 14.2,5.8", "M 10,2.5 V 9 M 5.8,4.6 A 6.4,6.4 0 1 0 14.2,4.6", "M 10,3.5 A 3,3 0 1 0 10,9.5 A 3,3 0 1 0 10,3.5 M 4.5,16.5 C 4.5,13 7,11.5 10,11.5 C 13,11.5 15.5,13 15.5,16.5" })
            fr.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse(p), Stroke = FrozenBrush(ink), StrokeThickness = 1.5, Width = 14, Height = 14, Stretch = Stretch.Uniform, Margin = new Thickness(16, 0, 0, 0) });
        fg.Children.Add(fr);
        ft.Child = fg;
        Grid.SetRow(ft, 1);
        mainGrid.Children.Add(ft);

        card.Child = mainGrid;
        Canvas.SetLeft(card, (width - previewW) * 0.5);
        Canvas.SetTop(card, 18);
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
