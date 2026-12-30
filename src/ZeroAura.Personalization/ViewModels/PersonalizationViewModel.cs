using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using ZeroAura.Core.Design;
using ZeroAura.Core.Models;
using ZeroAura.Personalization.Helpers;
using ZeroAura.ThemeEngine.Models;
using ZeroAura.ThemeEngine.Services;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.Personalization.ViewModels;

public sealed class ThemeCardViewModel : ObservableObject
{
    private readonly string _previewPath;
    private BitmapImage? _previewImage;
    private bool _isSelected;
    private bool _isApplied;

    public ThemeCardViewModel(AuraThemeManifest manifest, string assetsRoot)
    {
        Manifest = manifest;
        _previewPath = Path.Combine(assetsRoot, manifest.Assets.PreviewImage.Replace('/', Path.DirectorySeparatorChar));
        WallpaperFullPath = Path.Combine(assetsRoot, manifest.Assets.DesktopWallpaperLaptop.Replace('/', Path.DirectorySeparatorChar));
        Wallpaper4KPath = Path.Combine(assetsRoot, manifest.Assets.DesktopWallpaper4K.Replace('/', Path.DirectorySeparatorChar));

        CanvasBrush = FreezeBrush(manifest.Palette.Canvas);
        SurfaceBrush = FreezeBrush(manifest.Palette.Surface);
        AccentBrush = FreezeBrush(manifest.Palette.AccentPrimary);
    }

    public AuraThemeManifest Manifest { get; }
    public string Id => Manifest.Id;
    public string Name => Manifest.Name;
    public string Description => Manifest.Description;
    public string AppearanceMode => Manifest.AppearanceMode;
    public BitmapImage? PreviewImage
    {
        get
        {
            _previewImage ??= AssetLocator.LoadBitmap(_previewPath, 480);
            return _previewImage;
        }
    }
    public void UnloadPreview()
    {
        if (_previewImage == null) return;
        _previewImage = null;
        OnPropertyChanged(nameof(PreviewImage));
    }
    public string WallpaperFullPath { get; }
    public string Wallpaper4KPath { get; }
    public SolidColorBrush CanvasBrush { get; }
    public SolidColorBrush SurfaceBrush { get; }
    public SolidColorBrush AccentBrush { get; }
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
    public bool IsApplied { get => _isApplied; set => SetProperty(ref _isApplied, value); }

    private static SolidColorBrush FreezeBrush(string hex)
    {
        var obj = ColorConverter.ConvertFromString(hex);
        var b = new SolidColorBrush(obj is Color c ? c : Colors.Gray);
        b.Freeze();
        return b;
    }
}

public sealed class AccentSwatchViewModel : ObservableObject
{
    private bool _isSelected;
    public AccentSwatchViewModel(string id, string name, string lightHex, string darkHex)
    {
        Id = id; Name = name; LightHex = lightHex; DarkHex = darkHex;
        LightBrush = Freeze(lightHex); DarkBrush = Freeze(darkHex);
    }
    public string Id { get; }
    public string Name { get; }
    public string LightHex { get; }
    public string DarkHex { get; }
    public SolidColorBrush LightBrush { get; }
    public SolidColorBrush DarkBrush { get; }
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
    private static SolidColorBrush Freeze(string hex)
    {
        var obj = ColorConverter.ConvertFromString(hex);
        var b = new SolidColorBrush(obj is Color c ? c : Colors.SteelBlue);
        b.Freeze(); return b;
    }
}

public sealed class IconTintSwatchViewModel : ObservableObject
{
    private bool _isSelected;
    public IconTintSwatchViewModel(string id, string name, string hex)
    {
        Id = id; Name = name; Hex = hex;
        SwatchBrush = string.Equals(hex, "Default", StringComparison.OrdinalIgnoreCase)
            ? FreezeLinear()
            : FreezeSolid(hex);
    }
    public string Id { get; }
    public string Name { get; }
    public string Hex { get; }
    public Brush SwatchBrush { get; }
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }

    private static Brush FreezeSolid(string hex)
    {
        var obj = ColorConverter.ConvertFromString(hex);
        var b = new SolidColorBrush(obj is Color c ? c : Colors.SteelBlue);
        b.Freeze(); return b;
    }

    private static Brush FreezeLinear()
    {
        var b = new LinearGradientBrush(Color.FromRgb(0x66, 0x90, 0xBE), Color.FromRgb(0x31, 0x4E, 0x70), 45);
        b.Freeze(); return b;
    }
}

public sealed class WallpaperItemViewModel : ObservableObject
{
    private BitmapImage? _thumbnail;
    private bool _isSelected;
    public WallpaperItemViewModel(WallpaperEntry entry, string assetsRoot)
    {
        Entry = entry;
        FullPath4K = Path.Combine(assetsRoot, entry.Path4K.Replace('/', Path.DirectorySeparatorChar));
        FullPathLaptop = Path.Combine(assetsRoot, entry.PathLaptop.Replace('/', Path.DirectorySeparatorChar));
        ThumbnailPath = Path.Combine(assetsRoot, entry.ThumbnailPath.Replace('/', Path.DirectorySeparatorChar));
    }
    public WallpaperEntry Entry { get; }
    public string Id => Entry.Id;
    public string Name => Entry.Name;
    public string Category => Entry.Category;
    public string Description => Entry.Description;
    public bool IsLockScreen => Entry.IsLockScreen;
    public bool IsLocal => Entry.Category == LocalCategory;
    public const string LocalCategory = "Mine";
    public string FullPath4K { get; }
    public string FullPathLaptop { get; }
    public string ThumbnailPath { get; }
    public BitmapImage? Thumbnail
    {
        get
        {
            _thumbnail ??= AssetLocator.LoadBitmap(ThumbnailPath, 360);
            return _thumbnail;
        }
    }
    public void UnloadThumbnail()
    {
        if (_thumbnail == null) return;
        _thumbnail = null;
        OnPropertyChanged(nameof(Thumbnail));
    }
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
}

public sealed class IconPreviewItemViewModel : ObservableObject
{
    private BitmapSource? _image;
    private AuraIconMode _activeMode = AuraIconMode.ZeroAura;
    private string? _activeTint = "Default";
    private string? _activePzDir;

    public IconPreviewItemViewModel(IconEntry entry, string icoPath)
    {
        Key = entry.Key;
        Category = entry.Category;
        Description = entry.Description;
        IcoPath = icoPath;
        DisplayLabel = FormatShortIconLabel(entry.Key);
    }

    public string Key { get; }
    public string DisplayLabel { get; }
    public string Category { get; }
    public string Description { get; }
    public string IcoPath { get; }
    public BitmapSource? Image
    {
        get
        {
            if (_image == null)
            {
                _image = ComputeBitmap(_activeMode, _activeTint, _activePzDir);
            }
            return _image;
        }
        private set => SetProperty(ref _image, value);
    }

    public void SetModeParams(AuraIconMode mode, string? tintHex, string? projectZeroIconsDir, bool renderNow)
    {
        _activeMode = mode;
        _activeTint = tintHex;
        _activePzDir = projectZeroIconsDir;
        if (renderNow)
        {
            Image = ComputeBitmap(mode, tintHex, projectZeroIconsDir);
        }
        else
        {
            _image = null;
        }
    }

    public void UnloadImage()
    {
        if (_image == null) return;
        _image = null;
        OnPropertyChanged(nameof(Image));
    }

    public void RefreshForMode(AuraIconMode mode, string? tintHex, string? projectZeroIconsDir)
    {
        SetModeParams(mode, tintHex, projectZeroIconsDir, renderNow: true);
    }

    private BitmapSource? ComputeBitmap(AuraIconMode mode, string? tintHex, string? projectZeroIconsDir)
    {
        if (mode == AuraIconMode.WindowsDefault)
        {
            return NativeStockIconExtractor.GetStockIcon(Key) ?? IconTintApplier.RenderPreviewBitmap(IcoPath, "Default", 64);
        }

        if (mode == AuraIconMode.Mixed)
        {
            if (string.Equals(Category, "File", StringComparison.OrdinalIgnoreCase))
            {
                return NativeStockIconExtractor.GetStockIcon(Key) ?? IconTintApplier.RenderPreviewBitmap(IcoPath, "Default", 64);
            }
            return IconTintApplier.RenderPreviewBitmap(IcoPath, tintHex, 64);
        }

        if (mode == AuraIconMode.ProjectZeroSync)
        {
            if (!string.IsNullOrWhiteSpace(projectZeroIconsDir) && Directory.Exists(projectZeroIconsDir))
            {
                string fileName = Path.GetFileName(IcoPath);
                string pzPath = Path.Combine(projectZeroIconsDir, fileName);
                if (File.Exists(pzPath))
                {
                    return IconTintApplier.RenderPreviewBitmap(pzPath, tintHex, 64);
                }
            }
            return NativeStockIconExtractor.GetStockIcon(Key) ?? IconTintApplier.RenderPreviewBitmap(IcoPath, "Default", 64);
        }

        return IconTintApplier.RenderPreviewBitmap(IcoPath, tintHex, 64);
    }

    public void RefreshTint(string? tintHex) => RefreshForMode(AuraIconMode.ZeroAura, tintHex, null);

    private static string FormatShortIconLabel(string key) => key switch
    {
        "recycle-empty" => "bin empty",
        "recycle-full" => "bin full",
        "control-panel" => "control",
        "shortcut-overlay" => "shortcut",
        "uac-shield" => "uac shield",
        "folder-desktop" => "desktop",
        "folder-documents" => "documents",
        "folder-downloads" => "downloads",
        "folder-pictures" => "pictures",
        "folder-music" => "music",
        "folder-videos" => "videos",
        "folder-favorites" => "favorites",
        "drive-network" => "net drive",
        "drive-fixed" => "fixed disk",
        "drive-os" => "os drive",
        "drive-usb" => "usb drive",
        _ => key.Replace("file-", "").Replace('-', ' ')
    };
}

public sealed class SoundEventViewModel
{
    public SoundEventViewModel(SoundEventEntry entry, string fullWavPath)
    {
        WindowsEvent = entry.WindowsEvent;
        DisplayName = entry.DisplayName;
        DurationLabel = $"{entry.DurationMs} ms";
        FullWavPath = fullWavPath;
    }
    public string WindowsEvent { get; }
    public string DisplayName { get; }
    public string DurationLabel { get; }
    public string FullWavPath { get; }
}

public sealed class SnapshotItemViewModel
{
    public SnapshotItemViewModel(RestorationSnapshot snapshot)
    {
        SnapshotId = snapshot.SnapshotId;
        ThemeId = snapshot.ThemeId;
        Description = SnapshotNames.For(snapshot);
        Summary = $"{snapshot.RegistryBackups.Count} settings, {snapshot.InstalledFiles.Count} files";
        CreatedDisplay = DateTimeOffset.TryParse(snapshot.CreatedUtc, out var dt)
            ? dt.ToLocalTime().ToString("MMM d, HH:mm:ss")
            : snapshot.CreatedUtc;
    }
    public string SnapshotId { get; }
    public string ThemeId { get; }
    public string Description { get; }
    public string Summary { get; }
    public string CreatedDisplay { get; }
}

public sealed class PresetCardViewModel : ObservableObject
{
    private BitmapImage? _previewImage;

    public PresetCardViewModel(PresetEntry entry)
    {
        Entry = entry;
        AccentBrush = Freeze(entry.Manifest.AccentHex);
        string tintLabel = string.Equals(entry.Manifest.IconTintHex, "Default", StringComparison.OrdinalIgnoreCase)
            ? "default tint"
            : $"{entry.Manifest.IconTintHex} tint";
        string tbLabel = entry.Manifest.Taskbar?.Style switch
        {
            nameof(AuraTaskbarStyle.FloatingDock) => "Floating dock",
            nameof(AuraTaskbarStyle.Classic) => "Classic taskbar",
            _ => "Centered taskbar"
        };
        string cursorLabel = entry.Manifest.CursorScheme switch
        {
            "W11ConceptDark" => "dark cursor",
            "W11ConceptLight" => "light cursor",
            _ => "Windows cursor"
        };
        SpecLine = $"{entry.Manifest.AppearanceMode}, {tintLabel}, {cursorLabel}, {tbLabel}";
    }

    public PresetEntry Entry { get; }
    public AuraPresetManifest Manifest => Entry.Manifest;
    public string Name => Manifest.Name;
    public string Author => string.IsNullOrWhiteSpace(Manifest.Author) ? "Community" : Manifest.Author;
    public string Description => Manifest.Description;
    public string ArchivePath => Entry.ArchivePath;
    public bool IsPersonal => string.Equals(Manifest.Source, "Personal", StringComparison.OrdinalIgnoreCase);
    public BitmapImage? PreviewImage
    {
        get
        {
            _previewImage ??= AssetLocator.LoadBitmapFromBytes(Entry.PreviewBytes, 720);
            return _previewImage;
        }
    }
    public void UnloadPreview()
    {
        if (_previewImage == null) return;
        _previewImage = null;
        OnPropertyChanged(nameof(PreviewImage));
    }
    public SolidColorBrush AccentBrush { get; }
    public string SpecLine { get; }

    private static SolidColorBrush Freeze(string hex)
    {
        try
        {
            var obj = ColorConverter.ConvertFromString(hex);
            var b = new SolidColorBrush(obj is Color c ? c : Colors.SteelBlue);
            b.Freeze(); return b;
        }
        catch { return Brushes.SteelBlue; }
    }
}

public sealed class PersonalizationViewModel : ObservableObject
{
    private bool _listsDeferred;
    private readonly ThemeTransactionManager _manager;
    private readonly ThemeCatalogService _catalog;
    private readonly ProjectZeroSyncService _sync;
    private readonly SnapshotRepository _snapshots;
    private readonly AuraDiagnosticsLogger _logger;
    private readonly AuraPaths _paths;
    private readonly PresetService _presets;

    private readonly List<WallpaperItemViewModel> _allWallpapers = new();
    private readonly LocalWallpaperStore _localWallpapers;
    private AppUpdater.Release? _availableUpdate;
    private bool _isUpdating;
    private string _updateText = "Check for updates";

    private int _selectedNavIndex;
    private ProjectZeroHarmonyStatus _harmony = new();
    private ThemeCardViewModel? _selectedTheme;
    private string _appliedThemeId = string.Empty;
    private AuraAppearanceMode _selectedAppearanceMode = AuraAppearanceMode.Dark;
    private bool _enableWindowsTransparency = true;
    private AuraBackdropMode _selectedBackdropMode = AuraBackdropMode.Mica;
    private string _selectedAccentHex = "#82ACD9";
    private string _customAccentHex = "#82ACD9";
    private bool _reducedMotion;
    private bool _reducedTransparency;
    private string _selectedWallpaperCategory = "All";
    private WallpaperItemViewModel? _selectedWallpaper;
    private string _customWallpaperPath = string.Empty;
    private AuraWallpaperTransition _selectedTransition = AuraWallpaperTransition.Grow;
    private bool _animateDesktopOnWallpaperSwitch = true;
    private AuraIconMode _selectedIconMode = AuraIconMode.ZeroAura;
    private string _selectedIconTintHex = "Default";
    private string _customIconTintHex = "Default";
    private bool _restartExplorerForIcons;
    private AuraUserState _applied = new();
    private bool _showAllSnapshots;
    private const int SnapshotsShown = 3;
    private string _selectedCursorScheme = "WindowsDefault";
    private string _selectedFontFamily = "Segoe UI Variable Display, Segoe UI";
    private bool _enableSounds = true;
    private AuraTaskbarStyle _selectedTaskbarStyle = AuraTaskbarStyle.MinimalTranslucent;
    private bool _taskbarHideSearch = true;
    private bool _taskbarHideTaskView = true;
    private bool _taskbarHideWidgets = true;
    private bool _floatingDockEnabled;
    private bool _autoHideNativeTaskbar = true;
    private bool _launchAtStartup = true;
    private bool _keepRunningInTray = true;
    private bool _autoPauseInGames = true;
    private bool _customStartMenuEnabled;
    private bool _startMenuHookWinKey = true;
    private string _startMenuLayout = "Balanced";
    private double _startMenuOpacity = 0.88;
    private bool _startMenuShowQuickFolders = true;
    private bool _startMenuShowAllApps = true;
    private bool _isInitializing = true;
    private bool _applyLockScreenBranding;
    private string _widgetOpacityPercentText = "88";
    private AuraWidgetConfig _widgetConfig = new();
    private string _selectedPresetTab = "Community";
    private string _newPresetName = string.Empty;
    private string _newPresetAuthor = string.Empty;
    private string _newPresetDescription = string.Empty;
    private bool _isBusy;
    private int _progressPercent;
    private string _progressLabel = string.Empty;
    private string _dryRunPreviewText = string.Empty;
    private bool _isConfirmingReset;
    private string _toastMessage = string.Empty;
    private bool _toastIsError;
    private bool _isToastVisible;
    private string _currentHeroWallpaperPath = string.Empty;

    public event Action<string, bool, bool>? ThemeVisualSwapRequested;
    public event Action<string, AuraWallpaperTransition, Point>? PreviewWallpaperRequested;
    public event Action<string, string, AuraWallpaperTransition, Point>? ReplayWallpaperRequested;
    public event Action<string?, string, AuraWallpaperTransition, Point, Func<Task>>? DesktopWallpaperTransitionRequested;
    public event Action<string, bool>? ToastRequested;
    public event Action<string>? FontFamilyChanged;
    public event Action<AuraWidgetConfig>? WidgetsChanged;
    public event Action<bool, bool>? FloatingDockChanged;
    public event Action<bool>? AutoPauseInGamesChanged;
    public event Action<bool>? CustomStartMenuChanged;
    public event Action? StartMenuConfigChanged;
    public event Action<IList<AuraDockAppItem>>? PinnedDockAppsChanged;
    public event Action<string>? LiveAccentPreviewRequested;

    public PersonalizationViewModel(
        ThemeTransactionManager manager,
        ThemeCatalogService catalog,
        ProjectZeroSyncService sync,
        SnapshotRepository snapshots,
        AuraDiagnosticsLogger logger,
        AuraPaths paths,
        PresetService presets,
        bool deferLists = false)
    {
        _manager = manager;
        _catalog = catalog;
        _sync = sync;
        _snapshots = snapshots;
        _logger = logger;
        _paths = paths;
        _presets = presets;
        _listsDeferred = deferLists;

        SyncLiveStateCommand = new RelayCommand(RefreshHarmonyAndState);
        OpenProjectZeroControlCommand = new RelayCommand(LaunchProjectZeroControl, () => CanLaunchProjectZeroControl);
        PreviewThemeCommand = new RelayCommand<ThemeCardViewModel>(t => { if (t != null) SelectAndPreviewTheme(t, new Point(0.5, 0.5)); });
        ApplySelectedThemeCommand = new RelayCommand(() => ApplyFullTheme(SelectedTheme), () => !IsBusy && SelectedTheme != null);
        QuickToggleLightDarkCommand = new RelayCommand(QuickToggleLightDark, () => !IsBusy);
        NextWallpaperCommand = new RelayCommand(CycleNextWallpaper, () => !IsBusy && _allWallpapers.Count > 1);
        SelectAccentCommand = new RelayCommand<AccentSwatchViewModel>(SelectAccentPreset);
        ApplyAppearanceCommand = new RelayCommand(ApplyAppearanceOnly, () => !IsBusy);
        ApplyCursorsCommand = new RelayCommand(ApplyCursorsOnly, () => !IsBusy);
        _localWallpapers = new LocalWallpaperStore(_paths.UserWallpapersDir);
        BrowseCustomWallpaperCommand = new RelayCommand(BrowseCustomWallpaper);
        RemoveLocalWallpaperCommand = new RelayCommand<WallpaperItemViewModel>(RemoveLocalWallpaper);
        NewPresetCommand = new RelayCommand(() => SelectedPresetTab = "Personal");
        UpdateCommand = new RelayCommand(CheckOrInstallUpdate, () => !_isUpdating);
        SelectWallpaperCommand = new RelayCommand<WallpaperItemViewModel>(w => { if (w != null) SelectAndPreviewWallpaper(w, new Point(0.5, 0.5)); });
        ApplySelectedWallpaperCommand = new RelayCommand(() => ApplyWallpaperOnly(new Point(0.5, 0.5)), () => !IsBusy);
        SelectTransitionCommand = new RelayCommand<string>(SelectTransitionByName);
        ReplayWallpaperTransitionCommand = new RelayCommand(ReplayWallpaperTransition);
        LaunchFirstRunWizardCommand = new RelayCommand(LaunchFirstRunWizard);
        SelectIconModeCommand = new RelayCommand<string>(SelectIconModeByName);
        SelectIconTintCommand = new RelayCommand<IconTintSwatchViewModel>(SelectIconTintPreset);
        MatchAccentToIconTintCommand = new RelayCommand(() => SelectedIconTintHex = SelectedAccentHex);
        ApplyIconModeCommand = new RelayCommand(ApplyIconsOnly, () => !IsBusy);
        RestartAsAdminCommand = new RelayCommand(RestartAsAdministrator);
        AuditionSoundCommand = new RelayCommand<SoundEventViewModel>(s => { if (s != null) AssetLocator.PlaySoundWav(s.FullWavPath); });
        ApplySoundSettingsCommand = new RelayCommand(ApplySoundsOnly, () => !IsBusy);
        SelectTaskbarStyleCommand = new RelayCommand<string>(SelectTaskbarStyleByName);
        ApplyTaskbarStyleCommand = new RelayCommand(ApplyTaskbarOnly, () => !IsBusy);
        ResetWidgetPositionsCommand = new RelayCommand(ResetWidgetPositions);
        ToggleWidgetByKeyCommand = new RelayCommand<string>(ToggleWidgetByKey);
        AddDockAppCommand = new RelayCommand(AddDockAppFromDialog);
        RemoveDockAppCommand = new RelayCommand<AuraDockAppItem>(RemoveDockApp);
        ResetDockAppsCommand = new RelayCommand(ResetDockAppsToDefaults);
        SyncWindowsDockAppsCommand = new RelayCommand(SyncWindowsDockApps);
        SavePersonalPresetCommand = new RelayCommand(SaveCurrentAsPersonalPreset, () => !string.IsNullOrWhiteSpace(NewPresetName));
        ImportPresetCommand = new RelayCommand(ImportPresetFromFile);
        ApplyPresetCommand = new RelayCommand<PresetCardViewModel>(ApplyPresetCard, p => p != null && !IsBusy);
        ExportPresetCommand = new RelayCommand<PresetCardViewModel>(ExportPresetCard);
        ClonePresetToPersonalCommand = new RelayCommand<PresetCardViewModel>(CloneCommunityPreset);
        DeletePresetCommand = new RelayCommand<PresetCardViewModel>(DeletePersonalPreset);
        PreviewDryRunCommand = new RelayCommand(RunDryRunPreview, () => SelectedTheme != null);
        RestoreLatestSnapshotCommand = new RelayCommand(RestoreLatest, () => !IsBusy && Snapshots.Count > 0);
        RestoreSnapshotCommand = new RelayCommand<SnapshotItemViewModel>(s => { if (s != null) RestoreSpecific(s.SnapshotId); });
        RequestResetConfirmCommand = new RelayCommand(() => IsConfirmingReset = true);
        CancelResetConfirmCommand = new RelayCommand(() => IsConfirmingReset = false);
        ConfirmResetDefaultsCommand = new RelayCommand(ResetToDefaults, () => !IsBusy);
        OpenLogsFolderCommand = new RelayCommand(OpenLogsFolder);
        RefreshSnapshotsCommand = new RelayCommand(RefreshSnapshots);
        ToggleSnapshotsCommand = new RelayCommand(() => { _showAllSnapshots = !_showAllSnapshots; RaiseSnapshotProps(); });

        LoadCatalogsAndState();
    }

    public ObservableCollection<ThemeCardViewModel> Themes { get; } = new();
    public ObservableCollection<AccentSwatchViewModel> AccentPresets { get; } = new();
    public ObservableCollection<IconTintSwatchViewModel> IconTintPresets { get; } = new();
    public ObservableCollection<WallpaperItemViewModel> FilteredWallpapers { get; } = new();
    public ObservableCollection<IconPreviewItemViewModel> IconPreviews { get; } = new();
    public ObservableCollection<SoundEventViewModel> SoundEvents { get; } = new();
    public ObservableCollection<SnapshotItemViewModel> Snapshots { get; } = new();
    public IEnumerable<SnapshotItemViewModel> VisibleSnapshots => (_showAllSnapshots ? Snapshots : Snapshots.Take(SnapshotsShown)).ToList();
    public bool HasMoreSnapshots => Snapshots.Count > SnapshotsShown;
    public string SnapshotToggleText => _showAllSnapshots ? "Show less" : $"Show all {Snapshots.Count}";
    public RelayCommand ToggleSnapshotsCommand { get; }
    public ObservableCollection<PresetCardViewModel> PersonalPresets { get; } = new();
    public ObservableCollection<PresetCardViewModel> CommunityPresets { get; } = new();
    public ObservableCollection<AuraDockAppItem> PinnedDockApps { get; } = new();
    public ObservableCollection<string> DiagnosticsLogLines { get; } = new();

    public IReadOnlyList<string> FontChoices { get; } =
    [
        "Segoe UI Variable Display, Segoe UI",
        "Segoe UI Variable Text, Segoe UI",
        "Segoe UI",
        "Bahnschrift",
        "Cascadia Mono, Consolas"
    ];

    public RelayCommand SyncLiveStateCommand { get; }
    public RelayCommand OpenProjectZeroControlCommand { get; }
    public RelayCommand<ThemeCardViewModel> PreviewThemeCommand { get; }
    public RelayCommand ApplySelectedThemeCommand { get; }
    public RelayCommand QuickToggleLightDarkCommand { get; }
    public RelayCommand NextWallpaperCommand { get; }
    public RelayCommand<AccentSwatchViewModel> SelectAccentCommand { get; }
    public RelayCommand ApplyAppearanceCommand { get; }
    public RelayCommand ApplyCursorsCommand { get; }
    public RelayCommand BrowseCustomWallpaperCommand { get; }
    public RelayCommand<WallpaperItemViewModel> RemoveLocalWallpaperCommand { get; }
    public RelayCommand NewPresetCommand { get; }
    public RelayCommand UpdateCommand { get; }
    public event Action? QuitForUpdateRequested;
    private static Version CurrentVersion => AppUpdater.ParseVersion(System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString());
    public string AppVersionText => $"v{CurrentVersion}";
    public string UpdateText { get => _updateText; private set => SetProperty(ref _updateText, value); }
    public RelayCommand<WallpaperItemViewModel> SelectWallpaperCommand { get; }
    public RelayCommand ApplySelectedWallpaperCommand { get; }
    public RelayCommand<string> SelectTransitionCommand { get; }
    public RelayCommand ReplayWallpaperTransitionCommand { get; }
    public RelayCommand LaunchFirstRunWizardCommand { get; }
    public RelayCommand<string> SelectIconModeCommand { get; }
    public RelayCommand<IconTintSwatchViewModel> SelectIconTintCommand { get; }
    public RelayCommand MatchAccentToIconTintCommand { get; }
    public RelayCommand ApplyIconModeCommand { get; }
    public RelayCommand RestartAsAdminCommand { get; }
    public RelayCommand<SoundEventViewModel> AuditionSoundCommand { get; }
    public RelayCommand ApplySoundSettingsCommand { get; }
    public RelayCommand<string> SelectTaskbarStyleCommand { get; }
    public RelayCommand ApplyTaskbarStyleCommand { get; }
    public RelayCommand ResetWidgetPositionsCommand { get; }
    public RelayCommand<string> ToggleWidgetByKeyCommand { get; }
    public RelayCommand AddDockAppCommand { get; }
    public RelayCommand<AuraDockAppItem> RemoveDockAppCommand { get; }
    public RelayCommand ResetDockAppsCommand { get; }
    public RelayCommand SyncWindowsDockAppsCommand { get; }
    public RelayCommand SavePersonalPresetCommand { get; }
    public RelayCommand ImportPresetCommand { get; }
    public RelayCommand<PresetCardViewModel> ApplyPresetCommand { get; }
    public RelayCommand<PresetCardViewModel> ExportPresetCommand { get; }
    public RelayCommand<PresetCardViewModel> ClonePresetToPersonalCommand { get; }
    public RelayCommand<PresetCardViewModel> DeletePresetCommand { get; }
    public RelayCommand PreviewDryRunCommand { get; }
    public RelayCommand RestoreLatestSnapshotCommand { get; }
    public RelayCommand<SnapshotItemViewModel> RestoreSnapshotCommand { get; }
    public RelayCommand RequestResetConfirmCommand { get; }
    public RelayCommand CancelResetConfirmCommand { get; }
    public RelayCommand ConfirmResetDefaultsCommand { get; }
    public RelayCommand OpenLogsFolderCommand { get; }
    public RelayCommand RefreshSnapshotsCommand { get; }

    public int SelectedNavIndex
    {
        get => _selectedNavIndex;
        set
        {
            if (SetProperty(ref _selectedNavIndex, value))
            {
                EnsureActiveTabResourcesLoaded();
                PersistPrefs();
            }
        }
    }

    public void EnsureActiveTabResourcesLoaded()
    {
        if (_selectedNavIndex == 1) foreach (var t in Themes) _ = t.PreviewImage;
        else if (_selectedNavIndex == 2)
        {
            foreach (var p in CommunityPresets) _ = p.PreviewImage;
            foreach (var p in PersonalPresets) _ = p.PreviewImage;
        }
        else if (_selectedNavIndex == 4) foreach (var w in FilteredWallpapers) _ = w.Thumbnail;
        else if (_selectedNavIndex == 5) foreach (var ic in IconPreviews) _ = ic.Image;
    }

    public void ReleaseCachedPreviews()
    {
        foreach (var t in Themes) t.UnloadPreview();
        foreach (var p in CommunityPresets) p.UnloadPreview();
        foreach (var p in PersonalPresets) p.UnloadPreview();
        foreach (var w in _allWallpapers) w.UnloadThumbnail();
        foreach (var l in LiveWallpapers) l.UnloadThumbnail();
        foreach (var ic in IconPreviews) ic.UnloadImage();
    }

    public ProjectZeroHarmonyStatus Harmony
    {
        get => _harmony;
        private set
        {
            if (SetProperty(ref _harmony, value))
            {
                OnPropertyChanged(nameof(IsProjectZeroInstalled));
                OnPropertyChanged(nameof(CanLaunchProjectZeroControl));
                OnPropertyChanged(nameof(ProjectZeroBadgeText));
                OnPropertyChanged(nameof(ProjectZeroDetailText));
                OnPropertyChanged(nameof(WindowsVersionText));
                OnPropertyChanged(nameof(LiveSystemSummary));
                OnPropertyChanged(nameof(IsNotElevated));
                OpenProjectZeroControlCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsProjectZeroInstalled => Harmony.IsProjectZeroInstalled;
    public bool IsNotElevated => !Harmony.IsElevated;
    public bool CanLaunchProjectZeroControl => Harmony.IsProjectZeroInstalled && File.Exists(Harmony.ProjectZeroControlExePath);
    public string ProjectZeroBadgeText => IsProjectZeroInstalled ? $"Project Zero v{Harmony.ProjectZeroVersion}" : "Standalone Windows 11";
    public string ProjectZeroDetailText => IsProjectZeroInstalled
        ? (Harmony.HasProjectZeroIcons ? $"Control detected, {Harmony.ActiveIconOwner} icons active" : "Control detected, ready to sync")
        : "Per-user personalization mode.";
    public string WindowsVersionText => $"Windows 11 {Harmony.WindowsEdition}, build {Harmony.WindowsBuild}";
    public string LiveSystemSummary
    {
        get
        {
            string icons = Harmony.ActiveIconOwner switch
            {
                "WindowsDefault" => "Windows default",
                "ProjectZero" => "Project Zero",
                "ZeroAura" => "Zero Aura",
                _ => Harmony.ActiveIconOwner
            };
            string tb = string.IsNullOrWhiteSpace(Harmony.TaskbarAlignment) ? "centered" : Harmony.TaskbarAlignment.ToLowerInvariant();
            return $"System {(Harmony.IsDarkMode ? "dark" : "light")} mode, {icons} icons, {tb} taskbar";
        }
    }

    public ThemeCardViewModel? SelectedTheme
    {
        get => _selectedTheme;
        private set
        {
            if (SetProperty(ref _selectedTheme, value))
            {
                OnPropertyChanged(nameof(ActiveThemeTitle));
                OnPropertyChanged(nameof(ActiveThemeDescription));
                ApplySelectedThemeCommand.RaiseCanExecuteChanged();
                PreviewDryRunCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string AppliedThemeId
    {
        get => _appliedThemeId;
        private set
        {
            if (SetProperty(ref _appliedThemeId, value))
            {
                foreach (var t in Themes) t.IsApplied = string.Equals(t.Id, value, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    public string ActiveThemeTitle => SelectedTheme?.Name ?? "Aura Dark";
    public string ActiveThemeDescription => SelectedTheme?.Description ?? "Deep graphite canvas with muted ice-blue accents.";
    public string CurrentHeroWallpaperPath => _currentHeroWallpaperPath;

    public AuraAppearanceMode SelectedAppearanceMode
    {
        get => _selectedAppearanceMode;
        set
        {
            if (SetProperty(ref _selectedAppearanceMode, value))
            {
                OnPropertyChanged(nameof(AccentContrastReadout));
            }
        }
    }

    public bool EnableWindowsTransparency { get => _enableWindowsTransparency; set => SetProperty(ref _enableWindowsTransparency, value); }
    public AuraBackdropMode SelectedBackdropMode { get => _selectedBackdropMode; set => SetProperty(ref _selectedBackdropMode, value); }

    public string SelectedAccentHex
    {
        get => _selectedAccentHex;
        set
        {
            if (SetProperty(ref _selectedAccentHex, value))
            {
                _customAccentHex = value;
                OnPropertyChanged(nameof(CustomAccentHex));
                SyncAccentSwatches();
                OnPropertyChanged(nameof(SelectedAccentBrush));
                OnPropertyChanged(nameof(AccentContrastReadout));
                LiveAccentPreviewRequested?.Invoke(value);
            }
        }
    }

    public string CustomAccentHex
    {
        get => _customAccentHex;
        set
        {
            if (SetProperty(ref _customAccentHex, value))
            {
                string trimmed = (value ?? string.Empty).Trim();
                if (AuraIconTintEngine.TryParseTintHex(trimmed, out _, out _, out _, out _, out _))
                {
                    _selectedAccentHex = trimmed.StartsWith("#") ? trimmed.ToUpperInvariant() : "#" + trimmed.ToUpperInvariant();
                    OnPropertyChanged(nameof(SelectedAccentHex));
                    OnPropertyChanged(nameof(SelectedAccentBrush));
                    OnPropertyChanged(nameof(AccentContrastReadout));
                    SyncAccentSwatches();
                }
            }
        }
    }

    private void SyncAccentSwatches()
    {
        foreach (var s in AccentPresets)
        {
            s.IsSelected = string.Equals(s.DarkHex, SelectedAccentHex, StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(s.LightHex, SelectedAccentHex, StringComparison.OrdinalIgnoreCase);
        }
    }

    public SolidColorBrush SelectedAccentBrush
    {
        get
        {
            if (AuraIconTintEngine.TryParseTintHex(SelectedAccentHex, out _, out _, out byte r, out byte g, out byte b))
            {
                var br = new SolidColorBrush(Color.FromRgb(r, g, b));
                br.Freeze(); return br;
            }
            return Brushes.SteelBlue;
        }
    }

    public string AccentContrastReadout
    {
        get
        {
            bool isLight = SelectedAppearanceMode == AuraAppearanceMode.Light;
            string ink = isLight ? "#FFFFFF" : "#0F1217";
            double ratio = ContrastMath.ContrastRatio(ink, SelectedAccentHex);
            return $"{ratio:F1}:1 contrast on {(isLight ? "light" : "dark")} CTA";
        }
    }

    public bool ReducedMotion
    {
        get => _reducedMotion;
        set
        {
            if (SetProperty(ref _reducedMotion, value))
            {
                AuraMotion.ReducedMotionEnabled = value;
                ThemeVisualSwapRequested?.Invoke(SelectedTheme?.Id ?? "aura-dark", ReducedTransparency, value);
                PersistPrefs();
            }
        }
    }

    public bool ReducedTransparency
    {
        get => _reducedTransparency;
        set
        {
            if (SetProperty(ref _reducedTransparency, value))
            {
                ThemeVisualSwapRequested?.Invoke(SelectedTheme?.Id ?? "aura-dark", value, ReducedMotion);
                PersistPrefs();
            }
        }
    }

    public string SelectedWallpaperCategory
    {
        get => _selectedWallpaperCategory;
        set { if (SetProperty(ref _selectedWallpaperCategory, value)) ApplyWallpaperFilter(); }
    }

    public WallpaperItemViewModel? SelectedWallpaper
    {
        get => _selectedWallpaper;
        private set
        {
            if (SetProperty(ref _selectedWallpaper, value))
            {
                OnPropertyChanged(nameof(SelectedWallpaperName));
                OnPropertyChanged(nameof(SelectedWallpaperDetail));
            }
        }
    }

    public string SelectedWallpaperName => _pickedLive != null ? _pickedLive.Name : !string.IsNullOrWhiteSpace(CustomWallpaperPath)
        ? Path.GetFileName(CustomWallpaperPath) : (SelectedWallpaper?.Name ?? "Obsidian Veil");
    public string SelectedWallpaperDetail => _pickedLive != null ? "Live wallpaper. Press Set wallpaper to play it." : !string.IsNullOrWhiteSpace(CustomWallpaperPath)
        ? "Custom image file" : (SelectedWallpaper?.Description ?? "Deep slate atmosphere.");

    public string CustomWallpaperPath
    {
        get => _customWallpaperPath;
        set
        {
            if (SetProperty(ref _customWallpaperPath, value))
            {
                OnPropertyChanged(nameof(SelectedWallpaperName));
                OnPropertyChanged(nameof(SelectedWallpaperDetail));
            }
        }
    }

    public AuraWallpaperTransition SelectedTransition
    {
        get => _selectedTransition;
        set
        {
            if (SetProperty(ref _selectedTransition, value))
            {
                OnPropertyChanged(nameof(SelectedTransitionName));
                PersistPrefs();
            }
        }
    }

    public string SelectedTransitionName
    {
        get => SelectedTransition.ToString();
        set
        {
            if (Enum.TryParse<AuraWallpaperTransition>(value, true, out var tr) && tr != _selectedTransition)
            {
                SelectedTransition = tr;
                if (SelectedWallpaper != null) PreviewWallpaperRequested?.Invoke(SelectedWallpaper.FullPathLaptop, tr, new Point(0.5, 0.5));
            }
        }
    }
    public bool AnimateDesktopOnWallpaperSwitch { get => _animateDesktopOnWallpaperSwitch; set => SetProperty(ref _animateDesktopOnWallpaperSwitch, value); }
    public AuraIconMode SelectedIconMode
    {
        get => _selectedIconMode;
        set
        {
            if (SetProperty(ref _selectedIconMode, value))
            {
                OnPropertyChanged(nameof(IsIconTintAvailable));
                OnPropertyChanged(nameof(IconPreviewModeCaption));
                OnPropertyChanged(nameof(ActiveCursorAndIconSummaryText));
                RefreshIconPreviewGrid();
                PersistPrefs();
            }
        }
    }

    public bool IsIconTintAvailable =>
        SelectedIconMode == AuraIconMode.ZeroAura ||
        SelectedIconMode == AuraIconMode.Mixed ||
        (SelectedIconMode == AuraIconMode.ProjectZeroSync && Harmony.HasProjectZeroIcons);

    public string IconPreviewModeCaption => SelectedIconMode switch
    {
        AuraIconMode.WindowsDefault => "Showing authentic Windows 11 stock icons extracted directly from imageres.dll and shell32.dll.",
        AuraIconMode.Mixed => "Showing Zero Aura sculpted folders and shell icons paired with native Windows 11 file icons.",
        AuraIconMode.ProjectZeroSync => Harmony.HasProjectZeroIcons
            ? "Showing installed Project Zero Titanium-Slate icons with live anodized tint preview."
            : "Project Zero is not installed on this PC, so Windows 11 stock icons are shown here. Select Zero Aura or Mixed to preview custom icons.",
        _ => "Showing all 34 Zero Aura sculpted anodized icons with live color tint preview."
    };

    public string SelectedIconTintHex
    {
        get => _selectedIconTintHex;
        set
        {
            string normalized = string.IsNullOrWhiteSpace(value) ? "Default" : value.Trim();
            if (SetProperty(ref _selectedIconTintHex, normalized))
            {
                _customIconTintHex = normalized;
                OnPropertyChanged(nameof(CustomIconTintHex));
                foreach (var s in IconTintPresets) s.IsSelected = string.Equals(s.Hex, normalized, StringComparison.OrdinalIgnoreCase);
                RefreshIconPreviewTint();
                PersistPrefs();
            }
        }
    }

    public string CustomIconTintHex
    {
        get => _customIconTintHex;
        set
        {
            if (SetProperty(ref _customIconTintHex, value))
            {
                string trimmed = (value ?? string.Empty).Trim();
                if (string.Equals(trimmed, "Default", StringComparison.OrdinalIgnoreCase) ||
                    AuraIconTintEngine.TryParseTintHex(trimmed, out _, out _, out _, out _, out _))
                {
                    _selectedIconTintHex = string.Equals(trimmed, "Default", StringComparison.OrdinalIgnoreCase)
                        ? "Default"
                        : (trimmed.StartsWith("#") ? trimmed.ToUpperInvariant() : "#" + trimmed.ToUpperInvariant());
                    OnPropertyChanged(nameof(SelectedIconTintHex));
                    foreach (var s in IconTintPresets) s.IsSelected = string.Equals(s.Hex, _selectedIconTintHex, StringComparison.OrdinalIgnoreCase);
                    RefreshIconPreviewTint();
                }
            }
        }
    }

    public bool RestartExplorerForIcons { get => _restartExplorerForIcons; set => SetProperty(ref _restartExplorerForIcons, value); }
    public string SelectedCursorScheme
    {
        get => _selectedCursorScheme;
        set
        {
            if (SetProperty(ref _selectedCursorScheme, value))
            {
                OnPropertyChanged(nameof(ActiveCursorAndIconSummaryText));
                PersistPrefs();
            }
        }
    }

    public string SelectedFontFamily
    {
        get => _selectedFontFamily;
        set
        {
            if (SetProperty(ref _selectedFontFamily, value))
            {
                _widgetConfig.FontFamily = value;
                FontFamilyChanged?.Invoke(value);
                WidgetsChanged?.Invoke(_widgetConfig);
                PersistPrefs();
            }
        }
    }

    public bool EnableSounds
    {
        get => _enableSounds;
        set
        {
            if (SetProperty(ref _enableSounds, value))
            {
                PersistPrefs();
            }
        }
    }

    public AuraTaskbarStyle SelectedTaskbarStyle
    {
        get => _selectedTaskbarStyle;
        set
        {
            if (SetProperty(ref _selectedTaskbarStyle, value))
            {
                if (!_isInitializing)
                {
                    bool wantDock = value == AuraTaskbarStyle.FloatingDock;
                    if (_floatingDockEnabled != wantDock)
                    {
                        _floatingDockEnabled = wantDock;
                        OnPropertyChanged(nameof(FloatingDockEnabled));
                        FloatingDockChanged?.Invoke(wantDock, _autoHideNativeTaskbar);
                    }
                    OnPropertyChanged(nameof(ActiveDockSummaryText));
                    PersistPrefs();
                }
            }
        }
    }

    public bool TaskbarHideSearch
    {
        get => _taskbarHideSearch;
        set
        {
            if (SetProperty(ref _taskbarHideSearch, value)) PersistPrefs();
        }
    }

    public bool TaskbarHideTaskView
    {
        get => _taskbarHideTaskView;
        set
        {
            if (SetProperty(ref _taskbarHideTaskView, value)) PersistPrefs();
        }
    }

    public bool TaskbarHideWidgets
    {
        get => _taskbarHideWidgets;
        set
        {
            if (SetProperty(ref _taskbarHideWidgets, value)) PersistPrefs();
        }
    }

    public bool FloatingDockEnabled
    {
        get => _floatingDockEnabled;
        set
        {
            if (SetProperty(ref _floatingDockEnabled, value))
            {
                _applied.FloatingDockEnabled = value; // takes effect at once, without an apply
                if (!_isInitializing)
                {
                    if (value && _selectedTaskbarStyle != AuraTaskbarStyle.FloatingDock)
                    {
                        _selectedTaskbarStyle = AuraTaskbarStyle.FloatingDock;
                        OnPropertyChanged(nameof(SelectedTaskbarStyle));
                    }
                    else if (!value && _selectedTaskbarStyle == AuraTaskbarStyle.FloatingDock)
                    {
                        _selectedTaskbarStyle = AuraTaskbarStyle.MinimalTranslucent;
                        OnPropertyChanged(nameof(SelectedTaskbarStyle));
                    }
                }
                FloatingDockChanged?.Invoke(value, _autoHideNativeTaskbar);
                OnPropertyChanged(nameof(ActiveDockSummaryText));
                PersistPrefs();
            }
        }
    }

    public bool AutoHideNativeTaskbar
    {
        get => _autoHideNativeTaskbar;
        set
        {
            if (SetProperty(ref _autoHideNativeTaskbar, value))
            {
                _applied.ReplaceNativeTaskbar = value;
                if (_floatingDockEnabled) FloatingDockChanged?.Invoke(true, value);
                PersistPrefs();
            }
        }
    }

    private bool _dockHideWhenCovered = true;
    public bool DockHideWhenCovered
    {
        get => _dockHideWhenCovered;
        set
        {
            if (SetProperty(ref _dockHideWhenCovered, value))
            {
                if (_floatingDockEnabled) FloatingDockChanged?.Invoke(true, _autoHideNativeTaskbar);
                PersistPrefs();
            }
        }
    }

    private string _liveWallpaperPath = string.Empty;
    private bool _liveWallpaperPluggedOnly;
    public event Action? LiveWallpaperChanged;
    public string LiveWallpaperPath
    {
        get => _liveWallpaperPath;
        private set
        {
            if (!SetProperty(ref _liveWallpaperPath, value)) return;
            OnPropertyChanged(nameof(HasLiveWallpaper));
            OnPropertyChanged(nameof(LiveWallpaperStatus));
            LiveWallpaperChanged?.Invoke();
            PersistPrefs();
        }
    }
    public bool HasLiveWallpaper => _liveWallpaperPath.Length > 0;
    public string LiveWallpaperStatus => HasLiveWallpaper
        ? "Playing " + Path.GetFileNameWithoutExtension(_liveWallpaperPath) + ", muted. It pauses while windows cover the desktop."
        : "Play a video behind your desktop icons, muted and looping.";
    public bool HasBattery => ZeroAura.UI.Shared.Controls.LiveWallpaper.HasBattery;
    public bool LiveWallpaperPluggedOnly
    {
        get => _liveWallpaperPluggedOnly;
        set
        {
            if (!SetProperty(ref _liveWallpaperPluggedOnly, value)) return;
            LiveWallpaperChanged?.Invoke();
            PersistPrefs();
        }
    }
    public ObservableCollection<LiveWallpaperItem> LiveWallpapers { get; } = new();
    private LiveWallpaperItem? _pickedLive;
    private string UserVideosDir => Path.Combine(_paths.UserWallpapersDir, "Live");

    public RelayCommand AddLiveWallpapersCommand => new(AddLiveWallpapers);
    public RelayCommand<LiveWallpaperItem> SelectLiveWallpaperCommand => new(item => { if (item != null) SelectLive(item, new Point(0.5, 0.5)); });
    public RelayCommand<LiveWallpaperItem> RemoveLiveWallpaperCommand => new(item => { if (item != null) RemoveLive(item); });
    public RelayCommand StopLiveWallpaperCommand => new(StopLiveWallpaper);

    private void LoadLiveWallpapers()
    {
        LiveWallpapers.Clear();
        foreach (var (dir, mine) in new[] { (Path.Combine(_catalog.AssetsRoot, "live"), false), (UserVideosDir, true) })
        {
            if (!Directory.Exists(dir)) continue;
            foreach (string file in Directory.GetFiles(dir).Where(LiveWallpaperItem.IsVideo).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                LiveWallpapers.Add(new LiveWallpaperItem(file, mine));
        }
    }

    private void PickLive(LiveWallpaperItem? item)
    {
        _pickedLive = item;
        foreach (var l in LiveWallpapers) l.IsSelected = ReferenceEquals(l, item);
        OnPropertyChanged(nameof(SelectedWallpaperName));
        OnPropertyChanged(nameof(SelectedWallpaperDetail));
    }

    public void SelectLive(LiveWallpaperItem item, Point origin)
    {
        foreach (var w in _allWallpapers) w.IsSelected = false;
        PickLive(item);
        PreviewWallpaperRequested?.Invoke(item.PosterPath, SelectedTransition, origin);
    }

    /// <summary>What the desktop shows now: a playing video's still picture, or the Windows wallpaper.</summary>
    private string? OnScreenPicture()
    {
        string poster = HasLiveWallpaper ? LiveWallpaperItem.PosterFor(LiveWallpaperPath) : string.Empty;
        return File.Exists(poster) ? poster
            : ZeroAura.UI.Shared.Controls.DesktopWallpaperTransitionWindow.ResolveLiveWallpaperPath(Harmony.CurrentWallpaperPath);
    }

    private void PlayLive(string video, string poster, Point origin)
    {
        if (string.Equals(video, LiveWallpaperPath, StringComparison.OrdinalIgnoreCase)) return;
        string? previous = OnScreenPicture();
        if (!AnimateDesktopOnWallpaperSwitch || ReducedMotion || string.IsNullOrWhiteSpace(previous) || !File.Exists(poster))
        {
            LiveWallpaperPath = video;
            return;
        }
        // The video starts once the reveal of its picture is done, so it cannot cover the animation.
        DesktopWallpaperTransitionRequested?.Invoke(previous, poster, SelectedTransition, origin, async () =>
        {
            await Task.Delay(ZeroAura.UI.Shared.Controls.DesktopWallpaperTransitionWindow.RevealTime + TimeSpan.FromMilliseconds(100));
            LiveWallpaperPath = video;
            await Task.Delay(600);
        });
    }

    private async void AddLiveWallpapers()
    {
        var dlg = new OpenFileDialog { Title = "Add your own live wallpapers", Filter = "Videos (*.mp4;*.m4v;*.mov;*.wmv)|*.mp4;*.m4v;*.mov;*.wmv", Multiselect = true };
        if (dlg.ShowDialog() != true) return;
        LiveWallpaperItem? added = null;
        foreach (string source in dlg.FileNames)
        {
            string target = string.Empty;
            try
            {
                Directory.CreateDirectory(UserVideosDir);
                string name = Path.GetFileNameWithoutExtension(source), ext = Path.GetExtension(source);
                target = Path.Combine(UserVideosDir, name + ext);
                // The poster shares the name, so two videos may not differ only by extension.
                for (int n = 2; File.Exists(LiveWallpaperItem.PosterFor(target)); n++) target = Path.Combine(UserVideosDir, $"{name} ({n}){ext}");
                await Task.Run(() => File.Copy(source, target, true));
                await LiveWallpaperItem.SavePosterAsync(target);
                added = new LiveWallpaperItem(target, true);
                LiveWallpapers.Add(added);
            }
            catch (Exception ex)
            {
                try { if (target.Length > 0) File.Delete(target); } catch { }
                ShowToast($"Could not add {Path.GetFileName(source)}: {ex.Message}", true);
            }
        }
        if (added != null) SelectLive(added, new Point(0.5, 0.5));
    }

    private void RemoveLive(LiveWallpaperItem item)
    {
        if (!item.IsMine) return;
        if (string.Equals(item.Path, LiveWallpaperPath, StringComparison.OrdinalIgnoreCase)) StopLiveWallpaper();
        if (ReferenceEquals(item, _pickedLive)) PickLive(null);
        LiveWallpapers.Remove(item);
        try { File.Delete(item.Path); File.Delete(item.PosterPath); }
        catch (Exception ex) { ShowToast($"Could not delete {item.Name}: {ex.Message}", true); }
    }

    private void StopLiveWallpaper() => LiveWallpaperPath = string.Empty;

    public void ReportLiveWallpaperFailure(string why)
    {
        StopLiveWallpaper();
        ShowToast("Video wallpaper stopped: " + why, true);
    }

    public bool LaunchAtStartup
    {
        get => _launchAtStartup;
        set
        {
            if (SetProperty(ref _launchAtStartup, value))
            {
                if (!_isInitializing) ApplyStartupRegistry(value);
                PersistPrefs();
            }
        }
    }

    public bool KeepRunningInTray
    {
        get => _keepRunningInTray;
        set
        {
            if (SetProperty(ref _keepRunningInTray, value)) PersistPrefs();
        }
    }

    public bool AutoPauseInGames
    {
        get => _autoPauseInGames;
        set
        {
            if (SetProperty(ref _autoPauseInGames, value))
            {
                DesktopOcclusionMonitor.Shared.AutoPauseInGames = value;
                AutoPauseInGamesChanged?.Invoke(value);
                PersistPrefs();
            }
        }
    }

    public bool CustomStartMenuEnabled
    {
        get => _customStartMenuEnabled;
        set
        {
            if (SetProperty(ref _customStartMenuEnabled, value))
            {
                CustomStartMenuChanged?.Invoke(value);
                StartMenuConfigChanged?.Invoke();
                OnPropertyChanged(nameof(ActiveDockSummaryText));
                PersistPrefs();
            }
        }
    }

    public bool StartMenuHookWinKey
    {
        get => _startMenuHookWinKey;
        set
        {
            if (SetProperty(ref _startMenuHookWinKey, value))
            {
                StartMenuConfigChanged?.Invoke();
                PersistPrefs();
            }
        }
    }

    public string StartMenuLayout
    {
        get => _startMenuLayout;
        set
        {
            string normalized = value switch
            {
                "Compact" or "Expanded" => value,
                _ => "Balanced"
            };
            if (SetProperty(ref _startMenuLayout, normalized))
            {
                StartMenuConfigChanged?.Invoke();
                PersistPrefs();
            }
        }
    }

    public double StartMenuOpacity
    {
        get => _startMenuOpacity;
        set
        {
            double clamped = Math.Max(0.15, Math.Min(1.0, Math.Round(value, 2)));
            if (SetProperty(ref _startMenuOpacity, clamped))
            {
                OnPropertyChanged(nameof(StartMenuOpacityPercentText));
                StartMenuConfigChanged?.Invoke();
                PersistPrefs();
            }
        }
    }

    public string StartMenuOpacityPercentText => $"{Math.Round(_startMenuOpacity * 100)}%";

    public bool StartMenuShowQuickFolders
    {
        get => _startMenuShowQuickFolders;
        set
        {
            if (SetProperty(ref _startMenuShowQuickFolders, value))
            {
                StartMenuConfigChanged?.Invoke();
                PersistPrefs();
            }
        }
    }

    public bool StartMenuShowAllApps
    {
        get => _startMenuShowAllApps;
        set
        {
            if (SetProperty(ref _startMenuShowAllApps, value))
            {
                StartMenuConfigChanged?.Invoke();
                PersistPrefs();
            }
        }
    }

    public string ActiveDockSummaryText
    {
        get
        {
            string tb = SelectedTaskbarStyle switch
            {
                AuraTaskbarStyle.FloatingDock => "Floating dock layout",
                AuraTaskbarStyle.Classic => "Classic Windows taskbar",
                _ => "Minimal centered taskbar"
            };
            string dock = FloatingDockEnabled ? "Dock on" : "Dock off";
            string start = CustomStartMenuEnabled ? "Custom Start Menu" : "Native Start Menu";
            return $"{tb}, {dock}, {start}";
        }
    }

    public string ActiveCursorAndIconSummaryText
    {
        get
        {
            string cur = SelectedCursorScheme switch
            {
                "W11ConceptDark" => "W11 Concept Dark",
                "W11ConceptLight" => "W11 Concept Light",
                _ => "Windows Default"
            };
            string ic = SelectedIconMode switch
            {
                AuraIconMode.ZeroAura => "Zero Aura",
                AuraIconMode.Mixed => "Mixed",
                AuraIconMode.ProjectZeroSync => "Project Zero",
                _ => "Windows Default"
            };
            return $"{ic} icons, {cur} cursors";
        }
    }

    private static string NormalizeCursorScheme(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "WindowsDefault";
        string s = raw!.Trim();
        if (s.Equals("W11ConceptDark", StringComparison.OrdinalIgnoreCase) || s.Equals("W11 Concept Dark", StringComparison.OrdinalIgnoreCase) || s.Equals("AuraDark", StringComparison.OrdinalIgnoreCase))
            return "W11ConceptDark";
        if (s.Equals("W11ConceptLight", StringComparison.OrdinalIgnoreCase) || s.Equals("W11 Concept Light", StringComparison.OrdinalIgnoreCase) || s.Equals("AuraLight", StringComparison.OrdinalIgnoreCase))
            return "W11ConceptLight";
        return "WindowsDefault";
    }

    public bool ApplyLockScreenBranding
    {
        get => _applyLockScreenBranding;
        set
        {
            if (SetProperty(ref _applyLockScreenBranding, value)) PersistPrefs();
        }
    }

    public bool WidgetsEnabled
    {
        get => _widgetConfig.Enabled;
        set
        {
            if (_widgetConfig.Enabled != value)
            {
                _widgetConfig.Enabled = value;
                OnPropertyChanged();
                WidgetsChanged?.Invoke(_widgetConfig);
                PersistPrefs();
            }
        }
    }

    public bool WidgetShowAnalogClock
    {
        get => _widgetConfig.ShowAnalogClock;
        set
        {
            if (_widgetConfig.ShowAnalogClock != value)
            {
                _widgetConfig.ShowAnalogClock = value;
                OnPropertyChanged();
                WidgetsChanged?.Invoke(_widgetConfig);
                PersistPrefs();
            }
        }
    }

    public bool WidgetShowClock
    {
        get => _widgetConfig.ShowClock;
        set
        {
            if (_widgetConfig.ShowClock != value)
            {
                _widgetConfig.ShowClock = value;
                OnPropertyChanged();
                WidgetsChanged?.Invoke(_widgetConfig);
                PersistPrefs();
            }
        }
    }

    public bool WidgetShowStats
    {
        get => _widgetConfig.ShowSystemStats;
        set
        {
            if (_widgetConfig.ShowSystemStats != value)
            {
                _widgetConfig.ShowSystemStats = value;
                OnPropertyChanged();
                WidgetsChanged?.Invoke(_widgetConfig);
                PersistPrefs();
            }
        }
    }

    public bool WidgetShowCalendar
    {
        get => _widgetConfig.ShowCalendar;
        set
        {
            if (_widgetConfig.ShowCalendar != value)
            {
                _widgetConfig.ShowCalendar = value;
                OnPropertyChanged();
                WidgetsChanged?.Invoke(_widgetConfig);
                PersistPrefs();
            }
        }
    }

    public bool WidgetShowBattery
    {
        get => _widgetConfig.ShowBattery;
        set
        {
            if (_widgetConfig.ShowBattery != value)
            {
                _widgetConfig.ShowBattery = value;
                OnPropertyChanged();
                WidgetsChanged?.Invoke(_widgetConfig);
                PersistPrefs();
            }
        }
    }

    public bool WidgetShowFocusTimer
    {
        get => _widgetConfig.ShowFocusTimer;
        set
        {
            if (_widgetConfig.ShowFocusTimer != value)
            {
                _widgetConfig.ShowFocusTimer = value;
                OnPropertyChanged();
                WidgetsChanged?.Invoke(_widgetConfig);
                PersistPrefs();
            }
        }
    }

    public bool WidgetShowNotes
    {
        get => _widgetConfig.ShowNotes;
        set
        {
            if (_widgetConfig.ShowNotes != value)
            {
                _widgetConfig.ShowNotes = value;
                OnPropertyChanged();
                WidgetsChanged?.Invoke(_widgetConfig);
                PersistPrefs();
            }
        }
    }

    public bool WidgetShowMediaPlayer
    {
        get => _widgetConfig.ShowMediaPlayer;
        set
        {
            if (_widgetConfig.ShowMediaPlayer != value)
            {
                _widgetConfig.ShowMediaPlayer = value;
                OnPropertyChanged();
                WidgetsChanged?.Invoke(_widgetConfig);
                PersistPrefs();
            }
        }
    }

    public bool WidgetShowWeather
    {
        get => _widgetConfig.ShowWeather;
        set
        {
            if (_widgetConfig.ShowWeather != value)
            {
                _widgetConfig.ShowWeather = value;
                OnPropertyChanged();
                WidgetsChanged?.Invoke(_widgetConfig);
                PersistPrefs();
            }
        }
    }

    public void UpdateWeatherCity(string city)
    {
        _widgetConfig.WeatherCity = (city ?? string.Empty).Trim();
        PersistPrefs();
    }

    public void UpdateWidgetOpacityOverride(ZeroAura.UI.Shared.Controls.AuraDesktopWidgetWindow.WidgetKind kind, double? opacity)
    {
        _widgetConfig.WidgetOpacities ??= new Dictionary<string, double>();
        string key = kind.ToString();
        if (opacity.HasValue)
        {
            _widgetConfig.WidgetOpacities[key] = Math.Max(0.0, Math.Min(1.0, opacity.Value));
        }
        else
        {
            _widgetConfig.WidgetOpacities.Remove(key);
        }
        WidgetsChanged?.Invoke(_widgetConfig);
        PersistPrefs();
    }

    public double WidgetOpacity
    {
        get => _widgetConfig.Opacity;
        set
        {
            double clamped = Math.Max(0.0, Math.Min(1.0, value));
            if (Math.Abs(_widgetConfig.Opacity - clamped) > 0.002)
            {
                _widgetConfig.Opacity = clamped;
                _widgetOpacityPercentText = Math.Round(clamped * 100).ToString();
                OnPropertyChanged();
                OnPropertyChanged(nameof(WidgetOpacityLabel));
                OnPropertyChanged(nameof(WidgetOpacityPercentText));
                WidgetsChanged?.Invoke(_widgetConfig);
                PersistPrefs();
            }
        }
    }

    public string WidgetOpacityPercentText
    {
        get => _widgetOpacityPercentText;
        set
        {
            string cleaned = (value ?? string.Empty).Replace("%", string.Empty).Trim();
            if (int.TryParse(cleaned, out int pct))
            {
                int clamped = Math.Max(0, Math.Min(100, pct));
                WidgetOpacity = clamped / 100.0;
                _widgetOpacityPercentText = clamped.ToString();
                OnPropertyChanged();
            }
            else
            {
                _widgetOpacityPercentText = Math.Round(_widgetConfig.Opacity * 100).ToString();
                OnPropertyChanged();
            }
        }
    }

    public void NudgeWidgetOpacity(int deltaPercent)
    {
        int current = (int)Math.Round(_widgetConfig.Opacity * 100);
        WidgetOpacityPercentText = (current + deltaPercent).ToString();
    }

    public string WidgetOpacityLabel => $"{Math.Round(_widgetConfig.Opacity * 100)}%";

    public string WidgetStatusText
    {
        get
        {
            if (!_widgetConfig.Enabled) return "Widgets off";
            return DesktopOcclusionMonitor.Shared.AnyWidgetVisible ? "Active on desktop" : "Auto-paused while covered";
        }
    }

    public string LiveMemoryFootprintText
    {
        get
        {
            try
            {
                using var proc = Process.GetCurrentProcess();
                double mb = proc.WorkingSet64 / (1024.0 * 1024.0);
                return $"{mb:F0} MB RAM";
            }
            catch { return string.Empty; }
        }
    }

    public bool WidgetShowStorage
    {
        get => _widgetConfig.ShowStorage;
        set
        {
            if (_widgetConfig.ShowStorage != value)
            {
                _widgetConfig.ShowStorage = value;
                OnPropertyChanged();
                WidgetsChanged?.Invoke(_widgetConfig);
                PersistPrefs();
            }
        }
    }

    public bool WidgetShowNetwork
    {
        get => _widgetConfig.ShowNetwork;
        set
        {
            if (_widgetConfig.ShowNetwork != value)
            {
                _widgetConfig.ShowNetwork = value;
                OnPropertyChanged();
                WidgetsChanged?.Invoke(_widgetConfig);
                PersistPrefs();
            }
        }
    }

    public bool WidgetShowProgress
    {
        get => _widgetConfig.ShowProgress;
        set
        {
            if (_widgetConfig.ShowProgress != value)
            {
                _widgetConfig.ShowProgress = value;
                OnPropertyChanged();
                WidgetsChanged?.Invoke(_widgetConfig);
                PersistPrefs();
            }
        }
    }

    public bool WidgetShowTasks { get => _widgetConfig.IsShown("Tasks"); set => ShowMoreWidget("Tasks", value); }
    public bool WidgetShowWorldClock { get => _widgetConfig.IsShown("WorldClock"); set => ShowMoreWidget("WorldClock", value); }
    public bool WidgetShowCountdown { get => _widgetConfig.IsShown("Countdown"); set => ShowMoreWidget("Countdown", value); }
    public bool WidgetShowHabits { get => _widgetConfig.IsShown("Habits"); set => ShowMoreWidget("Habits", value); }
    public bool WidgetShowSunMoon { get => _widgetConfig.IsShown("SunMoon"); set => ShowMoreWidget("SunMoon", value); }
    public bool WidgetShowBreathe { get => _widgetConfig.IsShown("Breathe"); set => ShowMoreWidget("Breathe", value); }

    private void ShowMoreWidget(string kind, bool shown)
    {
        if (_widgetConfig.IsShown(kind) == shown) return;
        _widgetConfig.SetShown(kind, shown);
        OnPropertyChanged("WidgetShow" + kind);
        WidgetsChanged?.Invoke(_widgetConfig);
        PersistPrefs();
    }

    public void NotifyWidgetVisibilityChanged()
    {
        OnPropertyChanged(nameof(WidgetStatusText));
        OnPropertyChanged(nameof(LiveMemoryFootprintText));
    }

    public void RemoveWidgetKind(ZeroAura.UI.Shared.Controls.AuraDesktopWidgetWindow.WidgetKind kind)
    {
        switch (kind)
        {
            case ZeroAura.UI.Shared.Controls.AuraDesktopWidgetWindow.WidgetKind.AnalogClock: WidgetShowAnalogClock = false; break;
            case ZeroAura.UI.Shared.Controls.AuraDesktopWidgetWindow.WidgetKind.DigitalClock: WidgetShowClock = false; break;
            case ZeroAura.UI.Shared.Controls.AuraDesktopWidgetWindow.WidgetKind.SystemStats: WidgetShowStats = false; break;
            case ZeroAura.UI.Shared.Controls.AuraDesktopWidgetWindow.WidgetKind.Calendar: WidgetShowCalendar = false; break;
            case ZeroAura.UI.Shared.Controls.AuraDesktopWidgetWindow.WidgetKind.Battery: WidgetShowBattery = false; break;
            case ZeroAura.UI.Shared.Controls.AuraDesktopWidgetWindow.WidgetKind.FocusTimer: WidgetShowFocusTimer = false; break;
            case ZeroAura.UI.Shared.Controls.AuraDesktopWidgetWindow.WidgetKind.QuickNotes: WidgetShowNotes = false; break;
            case ZeroAura.UI.Shared.Controls.AuraDesktopWidgetWindow.WidgetKind.MediaPlayer: WidgetShowMediaPlayer = false; break;
            case ZeroAura.UI.Shared.Controls.AuraDesktopWidgetWindow.WidgetKind.Weather: WidgetShowWeather = false; break;
            case ZeroAura.UI.Shared.Controls.AuraDesktopWidgetWindow.WidgetKind.Storage: WidgetShowStorage = false; break;
            case ZeroAura.UI.Shared.Controls.AuraDesktopWidgetWindow.WidgetKind.Network: WidgetShowNetwork = false; break;
            case ZeroAura.UI.Shared.Controls.AuraDesktopWidgetWindow.WidgetKind.Progress: WidgetShowProgress = false; break;
            default: ShowMoreWidget(kind.ToString(), false); break;
        }
    }

    public void ResetWidgetPositionsPublic() => ResetWidgetPositions();

    private void ToggleWidgetByKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        bool enableFirst = !_widgetConfig.Enabled;
        switch (key)
        {
            case "AnalogClock": WidgetShowAnalogClock = enableFirst || !WidgetShowAnalogClock; break;
            case "DigitalClock": WidgetShowClock = enableFirst || !WidgetShowClock; break;
            case "SystemStats": WidgetShowStats = enableFirst || !WidgetShowStats; break;
            case "Calendar": WidgetShowCalendar = enableFirst || !WidgetShowCalendar; break;
            case "Battery": WidgetShowBattery = enableFirst || !WidgetShowBattery; break;
            case "FocusTimer": WidgetShowFocusTimer = enableFirst || !WidgetShowFocusTimer; break;
            case "QuickNotes": WidgetShowNotes = enableFirst || !WidgetShowNotes; break;
            case "MediaPlayer": WidgetShowMediaPlayer = enableFirst || !WidgetShowMediaPlayer; break;
            case "Weather": WidgetShowWeather = enableFirst || !WidgetShowWeather; break;
            case "Storage": WidgetShowStorage = enableFirst || !WidgetShowStorage; break;
            case "Network": WidgetShowNetwork = enableFirst || !WidgetShowNetwork; break;
            case "Progress": WidgetShowProgress = enableFirst || !WidgetShowProgress; break;
            default: if (AuraWidgetConfig.MoreKinds.ContainsKey(key!)) ShowMoreWidget(key!, enableFirst || !_widgetConfig.IsShown(key!)); break;
        }
        if (enableFirst) WidgetsEnabled = true;
    }

    private void AddDockAppFromDialog()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Pin app to Floating Dock",
            Filter = "Applications & Shortcuts (*.exe;*.lnk)|*.exe;*.lnk|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog() != true || !File.Exists(dlg.FileName)) return;
        string name = Path.GetFileNameWithoutExtension(dlg.FileName);
        if (PinnedDockApps.Any(a => string.Equals(a.TargetPath, dlg.FileName, StringComparison.OrdinalIgnoreCase))) return;
        PinnedDockApps.Add(new AuraDockAppItem { Name = name, TargetPath = dlg.FileName });
        OnDockAppsModified();
    }

    private void RemoveDockApp(AuraDockAppItem? item)
    {
        if (item == null) return;
        PinnedDockApps.Remove(item);
        OnDockAppsModified();
    }

    private void ResetDockAppsToDefaults()
    {
        PinnedDockApps.Clear();
        foreach (var d in AuraTaskbarConfig.CreateDefaultPinnedApps()) PinnedDockApps.Add(d);
        OnDockAppsModified();
    }

    private void SyncWindowsDockApps()
    {
        var winPins = ZeroAura.UI.Shared.Helpers.WindowsTaskbarPinWatcher.ReadAllWindowsPinnedApps();
        int addedCount = 0;
        foreach (var item in winPins)
        {
            string key = GetDockMatchKey(item.TargetPath);
            bool exists = PinnedDockApps.Any(p =>
                string.Equals(p.TargetPath, item.TargetPath, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(key) && string.Equals(GetDockMatchKey(p.TargetPath), key, StringComparison.OrdinalIgnoreCase)));
            if (exists) continue;
            PinnedDockApps.Add(item.Clone());
            addedCount++;
        }

        if (addedCount > 0)
        {
            OnDockAppsModified();
            ShowToast($"Synced {addedCount} app(s) from Windows taskbar", false);
        }
        else
        {
            ShowToast("Dock is already synced with Windows taskbar", false);
        }
    }

    private static string GetDockMatchKey(string? target)
    {
        if (string.IsNullOrWhiteSpace(target)) return string.Empty;
        string t = target!.Trim();
        if (t.Equals("ms-settings:", StringComparison.OrdinalIgnoreCase)) return "systemsettings";
        if (t.StartsWith(@"shell:AppsFolder\", StringComparison.OrdinalIgnoreCase))
        {
            string aumid = t.Substring(@"shell:AppsFolder\".Length);
            int bang = aumid.IndexOf('!');
            return (bang >= 0 ? aumid.Substring(0, bang) : aumid).ToLowerInvariant();
        }
        try
        {
            if (t.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(t))
            {
                string? resolved = ZeroAura.UI.Shared.Helpers.NativeStockIconExtractor.ResolveShortcutTargetPath(t);
                if (!string.IsNullOrWhiteSpace(resolved))
                {
                    return Path.GetFileNameWithoutExtension(resolved).ToLowerInvariant();
                }
            }
            return Path.GetFileNameWithoutExtension(t).ToLowerInvariant();
        }
        catch { return string.Empty; }
    }

    public void UpdatePinnedDockAppsFromDock(List<AuraDockAppItem> apps)
    {
        PinnedDockApps.Clear();
        foreach (var a in apps) PinnedDockApps.Add(a);
        PersistPrefs();
    }

    private void OnDockAppsModified()
    {
        PinnedDockAppsChanged?.Invoke(PinnedDockApps.Select(a => a.Clone()).ToList());
        PersistPrefs();
    }

    public AuraWidgetConfig WidgetConfig => _widgetConfig;
    public void UpdateWidgetPosition(ZeroAura.UI.Shared.Controls.AuraDesktopWidgetWindow.WidgetKind kind, double x, double y)
    {
        ZeroAura.UI.Shared.Controls.AuraDesktopWidgetWindow.SetPosition(_widgetConfig, kind, x, y);
        // Dropped on top of another widget: it goes to the closest free place instead.
        if (ZeroAura.UI.Shared.Controls.AuraDesktopWidgetWindow.SeparateFaces(_widgetConfig, k => k == kind)) WidgetsChanged?.Invoke(_widgetConfig);
        PersistPrefs();
    }

    public string SelectedPresetTab { get => _selectedPresetTab; set => SetProperty(ref _selectedPresetTab, value); }
    public string NewPresetName
    {
        get => _newPresetName;
        set { if (SetProperty(ref _newPresetName, value)) SavePersonalPresetCommand.RaiseCanExecuteChanged(); }
    }
    public string NewPresetAuthor { get => _newPresetAuthor; set => SetProperty(ref _newPresetAuthor, value); }
    public string NewPresetDescription { get => _newPresetDescription; set => SetProperty(ref _newPresetDescription, value); }
    public bool HasNoPersonalPresets => PersonalPresets.Count == 0;
    public bool HasNoCommunityPresets => CommunityPresets.Count == 0;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                ApplySelectedThemeCommand.RaiseCanExecuteChanged();
                QuickToggleLightDarkCommand.RaiseCanExecuteChanged();
                ApplyAppearanceCommand.RaiseCanExecuteChanged();
                ApplyCursorsCommand.RaiseCanExecuteChanged();
                ApplySelectedWallpaperCommand.RaiseCanExecuteChanged();
                ApplyIconModeCommand.RaiseCanExecuteChanged();
                ApplySoundSettingsCommand.RaiseCanExecuteChanged();
                ApplyTaskbarStyleCommand.RaiseCanExecuteChanged();
                RestoreLatestSnapshotCommand.RaiseCanExecuteChanged();
                ConfirmResetDefaultsCommand.RaiseCanExecuteChanged();
                ApplyPresetCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public int ProgressPercent { get => _progressPercent; private set => SetProperty(ref _progressPercent, value); }
    public string ProgressLabel { get => _progressLabel; private set => SetProperty(ref _progressLabel, value); }
    public string DryRunPreviewText { get => _dryRunPreviewText; private set => SetProperty(ref _dryRunPreviewText, value); }
    public bool IsConfirmingReset { get => _isConfirmingReset; set => SetProperty(ref _isConfirmingReset, value); }
    public string ToastMessage { get => _toastMessage; private set => SetProperty(ref _toastMessage, value); }
    public bool ToastIsError { get => _toastIsError; private set => SetProperty(ref _toastIsError, value); }
    public bool IsToastVisible { get => _isToastVisible; set => SetProperty(ref _isToastVisible, value); }
    public int SnapshotCount => Snapshots.Count;
    public bool HasNoSnapshots => Snapshots.Count == 0;
    public bool HasNoLogs => DiagnosticsLogLines.Count == 0;

    public void SelectAndPreviewTheme(ThemeCardViewModel theme, Point normalizedOrigin)
    {
        foreach (var t in Themes) t.IsSelected = ReferenceEquals(t, theme);
        SelectedTheme = theme;
        _selectedAppearanceMode = Enum.TryParse<AuraAppearanceMode>(theme.AppearanceMode, true, out var m) ? m : AuraAppearanceMode.Dark;
        OnPropertyChanged(nameof(SelectedAppearanceMode));
        SelectedAccentHex = theme.Manifest.Palette.AccentPrimary;
        _currentHeroWallpaperPath = theme.WallpaperFullPath;
        OnPropertyChanged(nameof(CurrentHeroWallpaperPath));
        ThemeVisualSwapRequested?.Invoke(theme.Id, ReducedTransparency, ReducedMotion);
        PreviewWallpaperRequested?.Invoke(theme.WallpaperFullPath, SelectedTransition, normalizedOrigin);
    }

    public void SelectAndPreviewWallpaper(WallpaperItemViewModel item, Point normalizedOrigin)
    {
        PickLive(null);
        foreach (var w in _allWallpapers) w.IsSelected = ReferenceEquals(w, item);
        CustomWallpaperPath = string.Empty;
        SelectedWallpaper = item;
        _currentHeroWallpaperPath = item.FullPathLaptop;
        OnPropertyChanged(nameof(CurrentHeroWallpaperPath));
        PreviewWallpaperRequested?.Invoke(item.FullPathLaptop, SelectedTransition, normalizedOrigin);
        PersistPrefs();
    }

    public void ApplyWallpaperOnly(Point normalizedOrigin)
    {
        if (_pickedLive != null) { PlayLive(_pickedLive.Path, _pickedLive.PosterPath, normalizedOrigin); return; }
        var theme = SelectedTheme?.Manifest ?? Themes.FirstOrDefault()?.Manifest;
        if (theme == null) return;
        string targetPath = !string.IsNullOrWhiteSpace(CustomWallpaperPath)
            ? CustomWallpaperPath
            : (SelectedWallpaper?.FullPath4K ?? Path.Combine(_catalog.AssetsRoot, theme.Assets.DesktopWallpaper4K.Replace('/', Path.DirectorySeparatorChar)));

        var opts = new ThemeApplyOptions
        {
            Description = $"Changed wallpaper to {SelectedWallpaperName}",
            ApplyAppearance = false, ApplyWallpaper = true, WallpaperPathOverride = targetPath,
            ApplyLockScreen = ApplyLockScreenBranding, ApplyIcons = false, ApplySounds = false, ApplyTaskbarPreferences = false
        };

        string? previousPath = OnScreenPicture();
        if (AnimateDesktopOnWallpaperSwitch && !ReducedMotion &&
            !string.IsNullOrWhiteSpace(previousPath) &&
            !string.Equals(previousPath, targetPath, StringComparison.OrdinalIgnoreCase))
        {
            DesktopWallpaperTransitionRequested?.Invoke(previousPath, targetPath, SelectedTransition, normalizedOrigin,
                () => RunTransactionAsync(theme, opts, "Wallpaper updated"));
        }
        else
        {
            RunTransactionAsync(theme, opts, "Wallpaper updated");
        }
    }

    private void LoadCatalogsAndState()
    {
        foreach (var item in _catalog.LoadAllThemes().Themes) Themes.Add(new ThemeCardViewModel(item.Manifest, _catalog.AssetsRoot));
        foreach (var p in AuraPalettes.AccentPresets) AccentPresets.Add(new AccentSwatchViewModel(p.Id, p.Name, p.LightAccent, p.DarkAccent));
        foreach (var tp in AuraIconTintEngine.Presets) IconTintPresets.Add(new IconTintSwatchViewModel(tp.Id, tp.Name, tp.Hex));

        var wallCat = _catalog.LoadWallpaperCatalog();
        if (wallCat != null)
        {
            foreach (var entry in wallCat.Wallpapers) _allWallpapers.Add(new WallpaperItemViewModel(entry, _catalog.AssetsRoot));
        }
        foreach (string path in _localWallpapers.List()) _allWallpapers.Add(MakeLocalWallpaper(path));
        ApplyWallpaperFilter();

        var iconCat = _catalog.LoadIconPackManifest();
        if (iconCat != null)
        {
            string iconDir = Path.Combine(_catalog.AssetsRoot, "icons", "aura-default");
            foreach (var icon in iconCat.Icons) IconPreviews.Add(new IconPreviewItemViewModel(icon, Path.Combine(iconDir, icon.FileName)));
        }

        var soundCat = _catalog.LoadSoundPackManifest();
        if (soundCat != null)
        {
            string soundDir = Path.Combine(_catalog.AssetsRoot, "sounds");
            foreach (var ev in soundCat.Events) SoundEvents.Add(new SoundEventViewModel(ev, Path.Combine(soundDir, ev.FileName)));
        }

        var state = _manager.LoadUserState();
        _applied = _manager.LoadUserState();
        _reducedMotion = state.ReducedMotion;
        _reducedTransparency = state.ReducedTransparency;
        AuraMotion.ReducedMotionEnabled = _reducedMotion;
        if (Enum.TryParse<AuraWallpaperTransition>(state.WallpaperTransition, true, out var tr)) _selectedTransition = tr;
        if (Enum.TryParse<AuraIconMode>(state.ActiveIconMode, true, out var im)) _selectedIconMode = im;
        if (Enum.TryParse<AuraTaskbarStyle>(state.ActiveTaskbarStyle, true, out var tb)) _selectedTaskbarStyle = tb;
        _selectedIconTintHex = string.IsNullOrWhiteSpace(state.ActiveIconTintHex) ? "Default" : state.ActiveIconTintHex;
        _customIconTintHex = _selectedIconTintHex;
        _selectedCursorScheme = NormalizeCursorScheme(state.ActiveCursorScheme);
        _selectedFontFamily = string.IsNullOrWhiteSpace(state.PreferredFontFamily) ? FontChoices[0] : state.PreferredFontFamily;
        _taskbarHideSearch = state.TaskbarHideSearch;
        _taskbarHideTaskView = state.TaskbarHideTaskView;
        _taskbarHideWidgets = state.TaskbarHideWidgets;
        _floatingDockEnabled = state.FloatingDockEnabled;
        _autoHideNativeTaskbar = state.ReplaceNativeTaskbar ?? true;
        _keepRunningInTray = state.KeepRunningInTray ?? true;
        _autoPauseInGames = state.AutoPauseInGames ?? true;
        _dockHideWhenCovered = state.DockHideWhenCovered ?? true;
        _liveWallpaperPath = state.LiveWallpaperPath ?? string.Empty;
        _liveWallpaperPluggedOnly = state.LiveWallpaperPluggedOnly ?? false;
        _selectedNavIndex = state.LastPage is >= 0 and <= 6 ? state.LastPage : 0;
        _customStartMenuEnabled = state.CustomStartMenuEnabled;
        _startMenuHookWinKey = state.StartMenuHookWinKey ?? true;
        _startMenuLayout = state.StartMenuLayout is "Compact" or "Expanded" ? state.StartMenuLayout : "Balanced";
        _startMenuOpacity = state.StartMenuOpacity.HasValue ? Math.Max(0.15, Math.Min(1.0, state.StartMenuOpacity.Value)) : 0.88;
        _startMenuShowQuickFolders = state.StartMenuShowQuickFolders ?? true;
        _startMenuShowAllApps = state.StartMenuShowAllApps ?? true;
        DesktopOcclusionMonitor.Shared.AutoPauseInGames = _autoPauseInGames;
        _launchAtStartup = IsStartupRegistryEnabled();
        _enableSounds = state.ActiveSoundScheme is not ("Muted" or ".None");
        PinnedDockApps.Clear();
        var savedApps = (state.PinnedDockApps != null && state.PinnedDockApps.Count > 0)
            ? state.PinnedDockApps
            : AuraTaskbarConfig.CreateDefaultPinnedApps();
        foreach (var a in savedApps) PinnedDockApps.Add(a.Clone());
        _widgetConfig = state.Widgets ?? new AuraWidgetConfig();
        _widgetOpacityPercentText = Math.Round(_widgetConfig.Opacity * 100).ToString();
        _isInitializing = false;
        LoadLiveWallpapers();

        foreach (var s in IconTintPresets) s.IsSelected = string.Equals(s.Hex, _selectedIconTintHex, StringComparison.OrdinalIgnoreCase);

        RefreshHarmonyAndState();
        RefreshIconPreviewGrid(renderNow: false);

        var initialTheme = Themes.FirstOrDefault(t => string.Equals(t.Id, state.ActiveThemeId, StringComparison.OrdinalIgnoreCase))
            ?? Themes.FirstOrDefault(t => t.Id == "aura-dark") ?? Themes.FirstOrDefault();

        AppliedThemeId = initialTheme?.Id ?? "aura-dark";
        if (initialTheme != null)
        {
            foreach (var t in Themes) t.IsSelected = ReferenceEquals(t, initialTheme);
            SelectedTheme = initialTheme;
            if (Enum.TryParse<AuraAppearanceMode>(state.ActiveAppearanceMode, true, out var mode)) SelectedAppearanceMode = mode;
            SelectedAccentHex = string.IsNullOrWhiteSpace(state.ActiveAccentHex) ? initialTheme.Manifest.Palette.AccentPrimary : state.ActiveAccentHex;
            SyncAccentSwatches();
            _currentHeroWallpaperPath = initialTheme.WallpaperFullPath;

            SelectSavedWallpaper(state, initialTheme);
        }

        if (!_listsDeferred) LoadLists();
    }

    private void SelectSavedWallpaper(AuraUserState state, ThemeCardViewModel initialTheme)
    {
            CustomWallpaperPath = string.Empty;
            WallpaperItemViewModel? matchingWall = null;
            if (!string.IsNullOrWhiteSpace(state.ActiveWallpaperPath))
            {
                matchingWall = _allWallpapers.FirstOrDefault(w =>
                    string.Equals(w.FullPath4K, state.ActiveWallpaperPath, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(w.FullPathLaptop, state.ActiveWallpaperPath, StringComparison.OrdinalIgnoreCase));
                if (matchingWall == null && File.Exists(state.ActiveWallpaperPath))
                {
                    CustomWallpaperPath = state.ActiveWallpaperPath;
                    _currentHeroWallpaperPath = state.ActiveWallpaperPath;
                }
            }
            matchingWall ??= _allWallpapers.FirstOrDefault(w =>
                string.Equals(w.FullPath4K, initialTheme.Wallpaper4KPath, StringComparison.OrdinalIgnoreCase));
            if (matchingWall != null)
            {
                foreach (var w in _allWallpapers) w.IsSelected = ReferenceEquals(w, matchingWall);
                SelectedWallpaper = matchingWall;
                if (string.IsNullOrWhiteSpace(CustomWallpaperPath))
                {
                    _currentHeroWallpaperPath = matchingWall.FullPathLaptop;
                }
            }
    }

    /// <summary>After a restore: brings the app, widgets and dock in line with the restored settings.</summary>
    private void ShowRestoredState()
    {
        var st = _manager.LoadUserState();
        _applied = _manager.LoadUserState();
        var theme = Themes.FirstOrDefault(t => string.Equals(t.Id, st.ActiveThemeId, StringComparison.OrdinalIgnoreCase))
            ?? Themes.FirstOrDefault(t => t.Id == (st.ActiveAppearanceMode == nameof(AuraAppearanceMode.Light) ? "aura-light" : "aura-dark"));
        if (theme == null) return;

        _isInitializing = true; // the setters below must not save half of it, or switch the dock
        try
        {
            _widgetConfig = st.Widgets ?? new AuraWidgetConfig();
            _widgetOpacityPercentText = Math.Round(_widgetConfig.Opacity * 100).ToString();
            PinnedDockApps.Clear();
            foreach (var a in st.PinnedDockApps ?? new List<AuraDockAppItem>()) PinnedDockApps.Add(a.Clone());
            _floatingDockEnabled = st.FloatingDockEnabled;
            _autoHideNativeTaskbar = st.ReplaceNativeTaskbar ?? true;
            ReducedMotion = st.ReducedMotion;
            ReducedTransparency = st.ReducedTransparency;
            foreach (var t in Themes) t.IsSelected = ReferenceEquals(t, theme);
            SelectedTheme = theme;
            AppliedThemeId = st.ActiveThemeId;
            if (Enum.TryParse<AuraAppearanceMode>(st.ActiveAppearanceMode, true, out var mode)) SelectedAppearanceMode = mode;
            SelectedAccentHex = string.IsNullOrWhiteSpace(st.ActiveAccentHex) ? theme.Manifest.Palette.AccentPrimary : st.ActiveAccentHex;
            if (Enum.TryParse<AuraIconMode>(st.ActiveIconMode, true, out var im)) SelectedIconMode = im;
            SelectedIconTintHex = st.ActiveIconTintHex;
            if (Enum.TryParse<AuraTaskbarStyle>(st.ActiveTaskbarStyle, true, out var tb)) SelectedTaskbarStyle = tb;
            if (Enum.TryParse<AuraWallpaperTransition>(st.WallpaperTransition, true, out var tr)) SelectedTransition = tr;
            TaskbarHideSearch = st.TaskbarHideSearch;
            TaskbarHideTaskView = st.TaskbarHideTaskView;
            TaskbarHideWidgets = st.TaskbarHideWidgets;
            SelectedCursorScheme = NormalizeCursorScheme(st.ActiveCursorScheme);
            EnableSounds = st.ActiveSoundScheme is not ("Muted" or ".None" or ".Default");
            if (!string.IsNullOrWhiteSpace(st.PreferredFontFamily)) SelectedFontFamily = st.PreferredFontFamily;
            SelectSavedWallpaper(st, theme);
        }
        finally { _isInitializing = false; }

        OnPropertyChanged(string.Empty);
        ThemeVisualSwapRequested?.Invoke(theme.Id, ReducedTransparency, ReducedMotion);
        LiveAccentPreviewRequested?.Invoke(SelectedAccentHex);
        PreviewWallpaperRequested?.Invoke(_currentHeroWallpaperPath, SelectedTransition, new Point(0.5, 0.5));
        WidgetsChanged?.Invoke(_widgetConfig);
        PinnedDockAppsChanged?.Invoke(PinnedDockApps.Select(a => a.Clone()).ToList());
        FloatingDockChanged?.Invoke(_floatingDockEnabled, _autoHideNativeTaskbar);
    }

    private void LoadLists()
    {
        RefreshPresets();
        RefreshSnapshots();
        RefreshLogs();
    }

    /// <summary>Reads presets, snapshots and logs if a start in the tray skipped them. Call before showing the window.</summary>
    public void EnsureListsLoaded()
    {
        if (!_listsDeferred) return;
        _listsDeferred = false;
        LoadLists();
    }

    private void RefreshIconPreviewTint() => RefreshIconPreviewGrid(renderNow: _selectedNavIndex == 5);

    private void RefreshIconPreviewGrid(bool renderNow = true)
    {
        string tint = SelectedIconTintHex;
        AuraIconMode mode = SelectedIconMode;
        string? pzDir = Harmony.HasProjectZeroIcons ? _paths.ProjectZeroIconsDir : null;
        foreach (var icon in IconPreviews)
        {
            icon.SetModeParams(mode, tint, pzDir, renderNow);
        }
    }

    private void RefreshPresets()
    {
        PersonalPresets.Clear();
        foreach (var p in _presets.LoadPersonalPresets()) PersonalPresets.Add(new PresetCardViewModel(p));
        CommunityPresets.Clear();
        foreach (var p in _presets.LoadCommunityPresets()) CommunityPresets.Add(new PresetCardViewModel(p));
        OnPropertyChanged(nameof(HasNoPersonalPresets));
        OnPropertyChanged(nameof(HasNoCommunityPresets));
    }

    private void RefreshHarmonyAndState()
    {
        Harmony = _sync.InspectHarmonyStatus();
        EnableWindowsTransparency = Harmony.IsTransparencyEnabled;
        if (Harmony.ActiveIconOwner == "ProjectZero" && _manager.LoadUserState().LastSnapshotId.Length == 0) SelectedIconMode = AuraIconMode.ProjectZeroSync;
    }

    private void ApplyWallpaperFilter()
    {
        FilteredWallpapers.Clear();
        IEnumerable<WallpaperItemViewModel> q = _allWallpapers;
        if (!string.Equals(SelectedWallpaperCategory, "All", StringComparison.OrdinalIgnoreCase))
            q = q.Where(w => string.Equals(w.Category, SelectedWallpaperCategory, StringComparison.OrdinalIgnoreCase));
        foreach (var item in q) FilteredWallpapers.Add(item);
    }

    private void SelectAccentPreset(AccentSwatchViewModel? swatch)
    {
        if (swatch == null) return;
        SelectedAccentHex = SelectedAppearanceMode == AuraAppearanceMode.Light ? swatch.LightHex : swatch.DarkHex;
    }

    private void SelectIconTintPreset(IconTintSwatchViewModel? swatch)
    {
        if (swatch != null) SelectedIconTintHex = swatch.Hex;
    }

    private void SelectTransitionByName(string? name)
    {
        if (Enum.TryParse<AuraWallpaperTransition>(name, true, out var tr))
        {
            SelectedTransition = tr;
            if (SelectedWallpaper != null) PreviewWallpaperRequested?.Invoke(SelectedWallpaper.FullPathLaptop, tr, new Point(0.5, 0.5));
        }
    }

    private void SelectIconModeByName(string? name) { if (Enum.TryParse<AuraIconMode>(name, true, out var m)) SelectedIconMode = m; }
    private void SelectTaskbarStyleByName(string? name) { if (Enum.TryParse<AuraTaskbarStyle>(name, true, out var s)) SelectedTaskbarStyle = s; }

    private void QuickToggleLightDark()
    {
        string targetId = Harmony.IsDarkMode ? "aura-light" : "aura-dark";
        var target = Themes.FirstOrDefault(t => t.Id == targetId);
        if (target == null) return;
        SelectAndPreviewTheme(target, new Point(0.5, 0.5));
        ApplyFullTheme(target);
    }

    private AuraTaskbarConfig BuildTaskbarConfig() => new()
    {
        Style = SelectedTaskbarStyle.ToString(),
        AlignCenter = SelectedTaskbarStyle != AuraTaskbarStyle.Classic,
        HideSearch = TaskbarHideSearch,
        HideTaskView = TaskbarHideTaskView,
        HideWidgets = TaskbarHideWidgets,
        FloatingDockEnabled = FloatingDockEnabled,
        AutoHideNativeTaskbar = AutoHideNativeTaskbar,
        PinnedApps = PinnedDockApps.Select(a => a.Clone()).ToList()
    };

    private void CycleNextWallpaper()
    {
        var desktopWalls = _allWallpapers.Where(w => !w.IsLockScreen).ToList();
        if (desktopWalls.Count == 0) return;
        int idx = SelectedWallpaper != null ? desktopWalls.IndexOf(SelectedWallpaper) : -1;
        var next = desktopWalls[(idx + 1) % desktopWalls.Count];
        SelectAndPreviewWallpaper(next, new Point(0.5, 0.5));
        ApplyWallpaperOnly(new Point(0.5, 0.5));
    }

    private void ApplyFullTheme(ThemeCardViewModel? themeCard)
    {
        if (themeCard == null) return;
        var opts = new ThemeApplyOptions
        {
            Description = $"Applied theme {themeCard.Name}",
            ApplyAppearance = true, AppearanceModeOverride = SelectedAppearanceMode, AccentHexOverride = SelectedAccentHex,
            EnableTransparencyOverride = EnableWindowsTransparency, ApplyWallpaper = true, ApplyLockScreen = ApplyLockScreenBranding,
            ApplyIcons = true, IconModeOverride = SelectedIconMode, IconTintHexOverride = SelectedIconTintHex,
            // Restarting Explorer blacks out the desktop, so only the Icons and Taskbar pages do that.
            RestartExplorerForIcons = false, RestartExplorerForTaskbar = false, ApplySounds = true, DisableAllSounds = !EnableSounds,
            ApplyTaskbarPreferences = true, TaskbarStyleOverride = SelectedTaskbarStyle, TaskbarConfigOverride = BuildTaskbarConfig(),
            ApplyCursors = !string.Equals(SelectedCursorScheme, "WindowsDefault", StringComparison.OrdinalIgnoreCase),
            CursorSchemeOverride = SelectedCursorScheme, FontFamilyOverride = SelectedFontFamily
        };
        string? previousPath = ZeroAura.UI.Shared.Controls.DesktopWallpaperTransitionWindow.ResolveLiveWallpaperPath(Harmony.CurrentWallpaperPath);
        if (AnimateDesktopOnWallpaperSwitch && !ReducedMotion &&
            !string.IsNullOrWhiteSpace(previousPath) &&
            File.Exists(themeCard.Wallpaper4KPath))
        {
            DesktopWallpaperTransitionRequested?.Invoke(
                previousPath,
                themeCard.Wallpaper4KPath,
                SelectedTransition,
                new Point(0.5, 0.5),
                () => RunTransactionAsync(themeCard.Manifest, opts, $"{themeCard.Name} applied"));
        }
        else
        {
            RunTransactionAsync(themeCard.Manifest, opts, $"{themeCard.Name} applied");
        }
    }

    private void ApplyAppearanceOnly()
    {
        var theme = SelectedTheme?.Manifest; if (theme == null) return;
        RunTransactionAsync(theme, new ThemeApplyOptions
        {
            Description = $"Changed colors to {SelectedAppearanceMode}, {SelectedAccentHex}",
            ApplyAppearance = true, AppearanceModeOverride = SelectedAppearanceMode, AccentHexOverride = SelectedAccentHex,
            EnableTransparencyOverride = EnableWindowsTransparency, ApplyWallpaper = false, ApplyIcons = false, ApplySounds = false, ApplyTaskbarPreferences = false
        }, "Appearance updated");
    }

    private void ApplyCursorsOnly()
    {
        var theme = SelectedTheme?.Manifest; if (theme == null) return;
        RunTransactionAsync(theme, new ThemeApplyOptions
        {
            Description = $"Changed cursor to {SnapshotNames.Readable(SelectedCursorScheme)}",
            ApplyAppearance = false, ApplyWallpaper = false, ApplyIcons = false, ApplySounds = false,
            ApplyTaskbarPreferences = false, ApplyCursors = true, CursorSchemeOverride = SelectedCursorScheme
        }, $"Cursors updated ({SelectedCursorScheme})");
    }

    private void ApplyIconsOnly()
    {
        var theme = SelectedTheme?.Manifest; if (theme == null) return;
        var mode = SelectedIconMode;
        var opts = new ThemeApplyOptions
        {
            Description = $"Changed icons to {SnapshotNames.Readable(mode.ToString())}",
            ApplyAppearance = false, ApplyWallpaper = false, ApplyIcons = true, IconModeOverride = mode,
            // Without admin rights the helper below does the one restart; two would black out the desktop twice.
            IconTintHexOverride = SelectedIconTintHex,
            RestartExplorerForIcons = RestartExplorerForIcons && new ZeroAura.ThemeEngine.Platform.WindowsShellNotifier().IsProcessElevated(),
            ApplySounds = false, ApplyTaskbarPreferences = false
        };
        bool leftover = !RestartExplorerForIcons && mode == AuraIconMode.WindowsDefault &&
            ZeroAura.ThemeEngine.Appliers.IconPackApplier.HasOwnedShellIcons(new ZeroAura.ThemeEngine.Platform.WindowsRegistryStore());
        string done = leftover
            ? "Icons updated. Plain folders and drives still use ZERO AURA icons: turn on 'Folders and drives too' and apply again."
            : $"Icons updated ({mode})";
        RunTransactionAsync(theme, opts, done, afterSuccess: RestartExplorerForIcons ? () => TryApplyShellIconsElevated(mode, theme) : null);
    }

    private void TryApplyShellIconsElevated(AuraIconMode mode, AuraThemeManifest theme)
    {
        if (mode == AuraIconMode.ProjectZeroSync) return;
        if (new ZeroAura.ThemeEngine.Platform.WindowsShellNotifier().IsProcessElevated()) return;

        try
        {
            string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return;

            string args;
            if (mode == AuraIconMode.WindowsDefault)
            {
                args = "--clear-shell-icons";
            }
            else
            {
                string sourceDir = _catalog.ResolveAssetPath(theme.Assets.IconPackDirectory);
                string packFolder = string.IsNullOrWhiteSpace(sourceDir) ? "aura-default" : Path.GetFileName(sourceDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (string.IsNullOrWhiteSpace(packFolder)) packFolder = "aura-default";
                string targetIconsDir = Path.Combine(_paths.InstalledIconsDir, packFolder);
                if (!Directory.Exists(targetIconsDir)) return;
                args = $"--apply-shell-icons \"{targetIconsDir}\"";
            }

            Process? helper = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true, Verb = "runas" });
            if (helper != null) Task.Run(() =>
            {
                using (helper)
                {
                    helper.WaitForExit();
                    if (helper.ExitCode != 0)
                        Application.Current?.Dispatcher.BeginInvoke(new Action(() => ShowToast("Explorer folder icons could not be changed. The log has the reason.", true)));
                }
            });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            ShowToast("Per-user icons applied. Admin prompt skipped for Explorer folder icons.", false);
        }
        catch { }
    }

    private void ApplySoundsOnly()
    {
        var theme = SelectedTheme?.Manifest; if (theme == null) return;
        RunTransactionAsync(theme, new ThemeApplyOptions
        {
            Description = EnableSounds ? "Turned on ZERO AURA sounds" : "Turned off system sounds",
            ApplyAppearance = false, ApplyWallpaper = false, ApplyIcons = false, ApplySounds = true,
            DisableAllSounds = !EnableSounds, ApplyTaskbarPreferences = false
        }, EnableSounds ? "Zero Aura sounds active" : "System sounds muted");
    }

    private void ApplyTaskbarOnly()
    {
        var theme = SelectedTheme?.Manifest; if (theme == null) return;
        bool isFloating = SelectedTaskbarStyle == AuraTaskbarStyle.FloatingDock;
        if (isFloating)
        {
            FloatingDockEnabled = true;
        }
        RunTransactionAsync(theme, new ThemeApplyOptions
        {
            Description = $"Changed taskbar to {SnapshotNames.Readable(SelectedTaskbarStyle.ToString())}",
            ApplyAppearance = false, ApplyWallpaper = false, ApplyIcons = false, ApplySounds = false,
            ApplyTaskbarPreferences = true, RestartExplorerForTaskbar = !isFloating,
            TaskbarStyleOverride = SelectedTaskbarStyle, TaskbarConfigOverride = BuildTaskbarConfig()
        }, isFloating ? "Floating Dock applied" : "Taskbar layout applied (Explorer refreshed)");
    }

    public void UpdateWidgetScale(ZeroAura.UI.Shared.Controls.AuraDesktopWidgetWindow.WidgetKind kind, double scale)
    {
        _widgetConfig.WidgetScales ??= new Dictionary<string, double>();
        _widgetConfig.WidgetScales[kind.ToString()] = scale;
        PersistPrefs();
    }

    public void UpdateWidgetLock(ZeroAura.UI.Shared.Controls.AuraDesktopWidgetWindow.WidgetKind kind, bool locked, bool all)
    {
        var kinds = all ? Enum.GetNames(typeof(ZeroAura.UI.Shared.Controls.AuraDesktopWidgetWindow.WidgetKind)) : new[] { kind.ToString() };
        var rest = (_widgetConfig.LockedWidgets ?? new List<string>()).Except(kinds);
        _widgetConfig.LockedWidgets = (locked ? rest.Concat(kinds) : rest).ToList();
        WidgetsChanged?.Invoke(_widgetConfig);
        PersistPrefs();
    }

    private void ResetWidgetPositions()
    {
        _widgetConfig.AnalogClockX = 48; _widgetConfig.AnalogClockY = 48;
        _widgetConfig.ClockX = 48; _widgetConfig.ClockY = 260;
        _widgetConfig.StatsX = 262; _widgetConfig.StatsY = 48;
        _widgetConfig.CalendarX = 262; _widgetConfig.CalendarY = 232;
        _widgetConfig.BatteryX = 48; _widgetConfig.BatteryY = 392;
        _widgetConfig.FocusTimerX = 532; _widgetConfig.FocusTimerY = 48;
        _widgetConfig.NotesX = 532; _widgetConfig.NotesY = 218;
        _widgetConfig.MediaPlayerX = 532; _widgetConfig.MediaPlayerY = 456;
        _widgetConfig.WeatherX = 532; _widgetConfig.WeatherY = 590;
        _widgetConfig.StorageX = 916; _widgetConfig.StorageY = 48;
        _widgetConfig.NetworkX = 916; _widgetConfig.NetworkY = 238;
        _widgetConfig.ProgressX = 916; _widgetConfig.ProgressY = 376;
        foreach (var more in AuraWidgetConfig.MoreKinds) _widgetConfig.SetPlace(more.Key, more.Value.X, more.Value.Y);
        WidgetsChanged?.Invoke(_widgetConfig);
        PersistPrefs();
        ShowToast("Widget positions reset.", false);
    }

    private void SaveCurrentAsPersonalPreset()
    {
        try
        {
            bool customWall = !string.IsNullOrWhiteSpace(CustomWallpaperPath);
            _widgetConfig.LayoutWidth = SystemParameters.PrimaryScreenWidth;
            _widgetConfig.LayoutHeight = SystemParameters.PrimaryScreenHeight;
            // What gets shared must not carry this PC's city, account name in paths, or locks.
            var widgets = _widgetConfig.Clone();
            widgets.WeatherCity = string.Empty;
            widgets.LockedWidgets.Clear();
            var taskbar = BuildTaskbarConfig();
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (var pin in taskbar.PinnedApps)
            {
                if (pin.TargetPath.StartsWith(profile + "\\", StringComparison.OrdinalIgnoreCase)) pin.TargetPath = "%USERPROFILE%" + pin.TargetPath.Substring(profile.Length);
                pin.Arguments = System.Text.RegularExpressions.Regex.Replace(pin.Arguments ?? string.Empty, System.Text.RegularExpressions.Regex.Escape(profile) + @"(?=\\|""|$)", "%USERPROFILE%", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            }
            bool localWall = !customWall && SelectedWallpaper?.IsLocal == true;
            var manifest = new AuraPresetManifest
            {
                Id = PresetService.SanitizeId(NewPresetName),
                Name = NewPresetName.Trim(),
                Author = string.IsNullOrWhiteSpace(NewPresetAuthor) ? "Anonymous" : NewPresetAuthor.Trim(),
                Description = string.IsNullOrWhiteSpace(NewPresetDescription) ? "Saved personal workspace configuration." : NewPresetDescription.Trim(),
                ThemeId = SelectedTheme?.Id ?? "aura-dark",
                AppearanceMode = SelectedAppearanceMode.ToString(),
                AccentHex = SelectedAccentHex,
                EnableTransparency = EnableWindowsTransparency,
                ReducedMotion = ReducedMotion,
                ReducedTransparency = ReducedTransparency,
                WallpaperId = customWall || localWall ? string.Empty : SelectedWallpaper?.Id ?? string.Empty,
                WallpaperTransition = SelectedTransition.ToString(),
                IconMode = SelectedIconMode.ToString(),
                IconTintHex = SelectedIconTintHex,
                CursorScheme = SelectedCursorScheme,
                EnableSounds = EnableSounds,
                Taskbar = taskbar,
                FontFamily = SelectedFontFamily,
                Widgets = widgets
            };
            string? wallSrc = customWall ? CustomWallpaperPath : SelectedWallpaper?.FullPath4K;
            string? preview = SelectedWallpaper?.ThumbnailPath;
            string temp = Path.Combine(Path.GetTempPath(), "ZeroAuraPreset-" + Guid.NewGuid().ToString("N"));
            try
            {
                if ((customWall || localWall) && File.Exists(wallSrc))
                {
                    Directory.CreateDirectory(temp);
                    preview = Path.Combine(temp, "preview.jpg");
                    LocalWallpaperStore.SaveCleanJpeg(wallSrc!, preview, 640);
                    string clean = Path.Combine(temp, "wallpaper.jpg");
                    LocalWallpaperStore.SaveCleanJpeg(wallSrc!, clean, 3840);
                    wallSrc = clean;
                }
                _presets.SavePersonalPreset(manifest, wallSrc, preview);
            }
            finally { try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { } }
            NewPresetName = string.Empty;
            NewPresetDescription = string.Empty;
            RefreshPresets();
            ShowToast($"Saved preset '{manifest.Name}'.", false);
        }
        catch (Exception ex) { ShowToast($"Could not save preset: {ex.Message}", true); }
    }

    private void ImportPresetFromFile()
    {
        var dlg = new OpenFileDialog { Title = "Import ZERO AURA Preset", Filter = "Zero Aura Preset (*.aurapreset)|*.aurapreset" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var entry = _presets.ImportPreset(dlg.FileName, ConfirmImportedPins);
            SelectedPresetTab = "Personal";
            RefreshPresets();
            ShowToast($"Imported '{entry.Manifest.Name}'.", false);
        }
        catch (Exception ex) { ShowToast($"Import blocked: {ex.Message}", true); }
    }

    private static bool ConfirmImportedPins(IReadOnlyList<AuraDockAppItem> pins, int blockedCount)
    {
        string blocked = blockedCount > 0
            ? $"{blockedCount} pin(s) were blocked because they use a network path, a link or command-line arguments, or exceed the limit."
            : string.Empty;
        if (pins.Count == 0)
        {
            MessageBox.Show(blocked, "Import preset", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        string list = string.Join("\n", pins.Select(p => $"\u2022 {new string((p.Name ?? string.Empty).Where(c => !char.IsControl(c)).Take(40).ToArray())}  \u2192  {p.TargetPath}"));
        return MessageBox.Show(
            $"This preset wants to replace your dock pins with:\n\n{list}\n\n{blocked}\n\nAllow these pins? Choose No to import the preset without them.",
            "Import preset", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    private void ExportPresetCard(PresetCardViewModel? card)
    {
        if (card == null) return;
        var dlg = new SaveFileDialog
        {
            Title = "Share / Export Preset",
            Filter = "Zero Aura Preset (*.aurapreset)|*.aurapreset",
            FileName = PresetService.SanitizeId(card.Name) + PresetService.PresetExtension
        };
        if (dlg.ShowDialog() != true) return;
        try { _presets.ExportPreset(card.ArchivePath, dlg.FileName); ShowToast($"Exported '{card.Name}'. Send that file to share it.", false); Process.Start("explorer.exe", $"/select,\"{dlg.FileName}\""); }
        catch (Exception ex) { ShowToast($"Export failed: {ex.Message}", true); }
    }

    private void CloneCommunityPreset(PresetCardViewModel? card)
    {
        if (card == null) return;
        try
        {
            _presets.CloneCommunityToPersonal(card.ArchivePath);
            RefreshPresets();
            ShowToast($"Saved '{card.Name}' to Personal presets.", false);
        }
        catch (Exception ex) { ShowToast($"Could not save preset: {ex.Message}", true); }
    }

    private void DeletePersonalPreset(PresetCardViewModel? card)
    {
        if (card == null || !card.IsPersonal) return;
        try
        {
            _presets.DeletePersonalPreset(card.ArchivePath);
            RefreshPresets();
            ShowToast($"Removed '{card.Name}'.", false);
        }
        catch (Exception ex) { ShowToast($"Delete failed: {ex.Message}", true); }
    }

    private void ApplyPresetCard(PresetCardViewModel? card)
    {
        if (card == null) return;
        var p = card.Manifest;
        var before = _manager.LoadUserState();
        var themeCard = Themes.FirstOrDefault(t => string.Equals(t.Id, p.ThemeId, StringComparison.OrdinalIgnoreCase)) ?? SelectedTheme ?? Themes.FirstOrDefault();
        if (themeCard == null) return;

        // 1. Theme & Appearance section
        foreach (var t in Themes) t.IsSelected = ReferenceEquals(t, themeCard);
        SelectedTheme = themeCard;
        AppliedThemeId = themeCard.Id;

        if (Enum.TryParse<AuraAppearanceMode>(p.AppearanceMode, true, out var am)) SelectedAppearanceMode = am;
        SelectedAccentHex = string.IsNullOrWhiteSpace(p.AccentHex) ? themeCard.Manifest.Palette.AccentPrimary : p.AccentHex;
        EnableWindowsTransparency = p.EnableTransparency;
        ReducedMotion = p.ReducedMotion;
        ReducedTransparency = p.ReducedTransparency;

        // 2. Icons, Sounds, Cursors & Fonts sections
        if (Enum.TryParse<AuraWallpaperTransition>(p.WallpaperTransition, true, out var tr)) SelectedTransition = tr;
        if (Enum.TryParse<AuraIconMode>(p.IconMode, true, out var im)) SelectedIconMode = im;
        SelectedIconTintHex = string.IsNullOrWhiteSpace(p.IconTintHex) ? "Default" : p.IconTintHex;
        SelectedCursorScheme = NormalizeCursorScheme(p.CursorScheme);
        EnableSounds = p.EnableSounds;
        if (!string.IsNullOrWhiteSpace(p.FontFamily)) SelectedFontFamily = p.FontFamily;

        // 3. Taskbar, Dock & Pinned apps section
        if (p.Taskbar != null)
        {
            if (Enum.TryParse<AuraTaskbarStyle>(p.Taskbar.Style, true, out var tb)) SelectedTaskbarStyle = tb;
            TaskbarHideSearch = p.Taskbar.HideSearch;
            TaskbarHideTaskView = p.Taskbar.HideTaskView;
            TaskbarHideWidgets = p.Taskbar.HideWidgets;
            FloatingDockEnabled = p.Taskbar.FloatingDockEnabled || SelectedTaskbarStyle == AuraTaskbarStyle.FloatingDock;
            AutoHideNativeTaskbar = p.Taskbar.AutoHideNativeTaskbar;
            if (p.Taskbar.PinnedApps != null && p.Taskbar.PinnedApps.Count > 0)
            {
                PinnedDockApps.Clear();
                foreach (var a in p.Taskbar.PinnedApps)
                {
                    var pin = a.Clone();
                    pin.TargetPath = Environment.ExpandEnvironmentVariables(pin.TargetPath);
                    pin.Arguments = (pin.Arguments ?? string.Empty).Replace("%USERPROFILE%", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
                    PinnedDockApps.Add(pin);
                }
                PinnedDockAppsChanged?.Invoke(PinnedDockApps.ToList());
            }
        }

        // 4. Widgets section (all widgets synced)
        if (p.Widgets != null)
        {
            string? city = _widgetConfig.WeatherCity;
            var locked = _widgetConfig.LockedWidgets;
            _widgetConfig = p.Widgets.Clone();
            _widgetConfig.LockedWidgets = locked;
            if (string.IsNullOrWhiteSpace(_widgetConfig.WeatherCity)) _widgetConfig.WeatherCity = city;
            _widgetConfig.FontFamily = SelectedFontFamily;
            ZeroAura.UI.Shared.Controls.AuraDesktopWidgetWindow.FitLayoutToScreen(_widgetConfig, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
            _widgetOpacityPercentText = Math.Round(_widgetConfig.Opacity * 100).ToString();
            RaiseAllWidgetProps();
            WidgetsChanged?.Invoke(_widgetConfig);
        }

        // 5. Wallpaper section (match catalog item + extract embedded wallpaper)
        string? wallOverride = _presets.ExtractWallpaperFromPreset(card.ArchivePath, _paths.InstalledWallpapersDir);
        var matchedCatalogWall = !string.IsNullOrWhiteSpace(p.WallpaperId)
            ? _allWallpapers.FirstOrDefault(w => string.Equals(w.Id, p.WallpaperId, StringComparison.OrdinalIgnoreCase))
            : null;
        foreach (var w in _allWallpapers) w.IsSelected = ReferenceEquals(w, matchedCatalogWall);
        if (matchedCatalogWall != null)
        {
            SelectedWallpaper = matchedCatalogWall;
            CustomWallpaperPath = string.Empty;
        }
        else if (!string.IsNullOrWhiteSpace(wallOverride) && File.Exists(wallOverride))
        {
            CustomWallpaperPath = wallOverride!;
        }

        // Built-in presets embed a smaller copy of a wallpaper that is already here in 4K.
        if (!card.IsPersonal && matchedCatalogWall != null) wallOverride = null;
        string effectiveWall = !string.IsNullOrWhiteSpace(wallOverride) && File.Exists(wallOverride)
            ? wallOverride!
            : (matchedCatalogWall?.FullPath4K ?? themeCard.Wallpaper4KPath);

        _currentHeroWallpaperPath = effectiveWall;
        OnPropertyChanged(nameof(CurrentHeroWallpaperPath));
        ThemeVisualSwapRequested?.Invoke(themeCard.Id, ReducedTransparency, ReducedMotion);
        LiveAccentPreviewRequested?.Invoke(SelectedAccentHex);
        PreviewWallpaperRequested?.Invoke(effectiveWall, SelectedTransition, new Point(0.5, 0.5));
        RefreshIconPreviewGrid();
        PersistPrefs();

        var opts = new ThemeApplyOptions
        {
            Description = $"Applied preset {p.Name}", PreviousState = before, ChangesLayout = true,
            ApplyAppearance = true, AppearanceModeOverride = SelectedAppearanceMode, AccentHexOverride = SelectedAccentHex,
            EnableTransparencyOverride = EnableWindowsTransparency, ApplyWallpaper = true, WallpaperPathOverride = effectiveWall,
            ApplyIcons = true, IconModeOverride = SelectedIconMode, IconTintHexOverride = SelectedIconTintHex,
            // Restarting Explorer blacks out the desktop, so only the Icons and Taskbar pages do that.
            RestartExplorerForIcons = false, RestartExplorerForTaskbar = false, ApplySounds = true, DisableAllSounds = !EnableSounds,
            ApplyTaskbarPreferences = true, TaskbarStyleOverride = SelectedTaskbarStyle, TaskbarConfigOverride = BuildTaskbarConfig(),
            ApplyCursors = true, CursorSchemeOverride = SelectedCursorScheme, FontFamilyOverride = SelectedFontFamily
        };

        string done = $"Applied preset '{p.Name}'.";
        string? previousPath = ZeroAura.UI.Shared.Controls.DesktopWallpaperTransitionWindow.ResolveLiveWallpaperPath(Harmony.CurrentWallpaperPath);
        if (AnimateDesktopOnWallpaperSwitch && !ReducedMotion && !string.IsNullOrWhiteSpace(previousPath) && File.Exists(effectiveWall))
        {
            DesktopWallpaperTransitionRequested?.Invoke(previousPath, effectiveWall, SelectedTransition, new Point(0.5, 0.5),
                () => RunTransactionAsync(themeCard.Manifest, opts, done));
        }
        else
        {
            RunTransactionAsync(themeCard.Manifest, opts, done);
        }
    }

    private void RestartAsAdministrator()
    {
        try
        {
            string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
            if (!File.Exists(exe)) return;
            // "--after-crash" makes the new copy wait for this one to exit instead of handing back to it.
            Process.Start(new ProcessStartInfo(exe, "--after-crash") { UseShellExecute = true, Verb = "runas" });
            Application.Current?.Shutdown();
        }
        catch { ShowToast("Administrator prompt cancelled.", true); }
    }

    private WallpaperItemViewModel MakeLocalWallpaper(string path) => new(new WallpaperEntry
    {
        Id = "local-" + Path.GetFileName(path), Name = Path.GetFileNameWithoutExtension(path), Category = WallpaperItemViewModel.LocalCategory,
        Description = "Your own image, stored only on this PC.", Path4K = path, PathLaptop = path, ThumbnailPath = path
    }, _catalog.AssetsRoot);

    private void BrowseCustomWallpaper()
    {
        var dlg = new OpenFileDialog { Title = "Add your own wallpapers", Filter = "Images (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp", Multiselect = true };
        if (dlg.ShowDialog() != true) return;
        WallpaperItemViewModel? added = null;
        string? error = null;
        foreach (string file in dlg.FileNames)
        {
            try
            {
                string path = _localWallpapers.Import(file);
                added = _allWallpapers.FirstOrDefault(w => string.Equals(w.FullPath4K, path, StringComparison.OrdinalIgnoreCase));
                if (added == null) _allWallpapers.Add(added = MakeLocalWallpaper(path));
            }
            catch (Exception ex) { error = $"Could not add {Path.GetFileName(file)}: {ex.Message}"; }
        }
        if (added != null)
        {
            SelectedWallpaperCategory = WallpaperItemViewModel.LocalCategory;
            ApplyWallpaperFilter();
            SelectAndPreviewWallpaper(added, new Point(0.5, 0.5));
        }
        if (error != null) ShowToast(error, true);
    }

    private void RemoveLocalWallpaper(WallpaperItemViewModel? item)
    {
        if (item?.IsLocal != true) return;
        if (MessageBox.Show($"Remove '{item.Name}' from ZERO AURA? Your original file is not touched.", "Remove wallpaper", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            _localWallpapers.Remove(item.FullPath4K);
            _allWallpapers.Remove(item);
            ApplyWallpaperFilter();
            // The desktop keeps showing its installed copy; only the selection has to move on.
            if (ReferenceEquals(SelectedWallpaper, item) && _allWallpapers.FirstOrDefault(w => !w.IsLockScreen) is { } next) SelectAndPreviewWallpaper(next, new Point(0.5, 0.5));
        }
        catch (Exception ex) { ShowToast($"Could not remove it: {ex.Message}", true); }
    }

    private async void CheckOrInstallUpdate()
    {
        SetUpdating(true);
        try
        {
            if (_availableUpdate == null)
            {
                UpdateText = "Checking...";
                _availableUpdate = await AppUpdater.CheckAsync(CurrentVersion);
                UpdateText = _availableUpdate == null ? "Up to date" : $"Update to v{_availableUpdate.Version}";
                return;
            }
            string installDir = AppDomain.CurrentDomain.BaseDirectory;
            var progress = new Progress<int>(p => UpdateText = $"Downloading {p}%");
            var release = _availableUpdate;
            string staged = await Task.Run(() => AppUpdater.DownloadAsync(release, _paths.UpdatesDir, installDir, progress));
            AppUpdater.StartFinish(staged, installDir);
            QuitForUpdateRequested?.Invoke();
        }
        catch (Exception ex)
        {
            UpdateText = _availableUpdate == null ? "Check for updates" : $"Update to v{_availableUpdate.Version}";
            _logger.Error("Update", ex.ToString());
            ShowToast($"Update failed: {ex.Message}", true);
        }
        finally { SetUpdating(false); }
    }

    private void SetUpdating(bool value)
    {
        _isUpdating = value;
        UpdateCommand.RaiseCanExecuteChanged();
    }

    private void ReplayWallpaperTransition()
    {
        string targetPath = !string.IsNullOrWhiteSpace(CustomWallpaperPath)
            ? CustomWallpaperPath
            : (SelectedWallpaper?.FullPathLaptop ?? CurrentHeroWallpaperPath);
        if (string.IsNullOrWhiteSpace(targetPath) || !File.Exists(targetPath)) return;

        // Pick a different contrast wallpaper as the base so Replay is ALWAYS visibly unmistakable.
        var candidates = _allWallpapers
            .Where(w => !w.IsLockScreen && File.Exists(w.FullPathLaptop) &&
                        !string.Equals(w.FullPathLaptop, targetPath, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (candidates.Count > 0)
        {
            int curIdx = SelectedWallpaper != null ? _allWallpapers.IndexOf(SelectedWallpaper) : -1;
            string underPath = candidates[Math.Max(0, curIdx) % candidates.Count].FullPathLaptop;
            ReplayWallpaperRequested?.Invoke(underPath, targetPath, SelectedTransition, new Point(0.32, 0.48));
        }
        else
        {
            PreviewWallpaperRequested?.Invoke(targetPath, SelectedTransition, new Point(0.32, 0.48));
        }
    }

    private void LaunchFirstRunWizard()
    {
        try
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates =
            {
                Path.Combine(baseDir, "ZeroAuraFirstRun.exe"),
                Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "ZeroAura.FirstRun", "bin", "Release", "net472", "ZeroAuraFirstRun.exe")),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Zero Aura", "ZeroAuraFirstRun.exe")
            };
            string? exe = candidates.FirstOrDefault(File.Exists);
            if (exe == null) { ShowToast("Setup wizard executable not found beside this app.", true); return; }
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
        }
        catch (Exception ex) { ShowToast($"Could not launch setup wizard: {ex.Message}", true); }
    }

    private void RunDryRunPreview()
    {
        if (SelectedTheme == null) return;
        var res = _manager.ApplyTheme(SelectedTheme.Manifest, new ThemeApplyOptions
        {
            DryRun = true, AppearanceModeOverride = SelectedAppearanceMode, AccentHexOverride = SelectedAccentHex,
            EnableTransparencyOverride = EnableWindowsTransparency, ApplyLockScreen = ApplyLockScreenBranding,
            IconModeOverride = SelectedIconMode, IconTintHexOverride = SelectedIconTintHex,
            DisableAllSounds = !EnableSounds, TaskbarStyleOverride = SelectedTaskbarStyle, TaskbarConfigOverride = BuildTaskbarConfig(),
            ApplyCursors = true, CursorSchemeOverride = SelectedCursorScheme
        });
        DryRunPreviewText = string.Join(Environment.NewLine, res.PlannedActions.Select(a => "- " + a));
        ShowToast("Preview plan ready. No settings changed.", false);
    }

    private void RestoreLatest()
    {
        if (Snapshots.Count > 0) RestoreSpecific(Snapshots[0].SnapshotId);
    }

    private void RestoreSpecific(string snapshotId)
    {
        if (!IsBusy) _lastChange = RestoreAfter(_lastChange, snapshotId);
    }

    private async Task RestoreAfter(Task previous, string snapshotId)
    {
        try { await previous; } catch { }
        IsBusy = true; ProgressLabel = "Restoring...";
        string name = Snapshots.FirstOrDefault(s => s.SnapshotId == snapshotId)?.Description ?? "that change";
        await Task.Run(() =>
        {
            RestoreResult res;
            // Without this a failed save would leave every button disabled until a restart.
            try { res = _manager.RestoreSnapshot(snapshotId); }
            catch (Exception ex) { res = new RestoreResult { Errors = { ex.Message } }; }
            Application.Current?.Dispatcher.Invoke(() =>
            {
                IsBusy = false; ProgressPercent = 0; ProgressLabel = string.Empty;
                ShowRestoredState();
                if (res.Succeeded) StopLiveWallpaper();
                RefreshHarmonyAndState(); RefreshSnapshots(); RefreshLogs();
                ShowToast(res.Succeeded ? string.Join(" ", new[] { $"Back to before: {name}." }.Concat(res.Warnings.Take(1))) : $"Restore failed: {string.Join("; ", res.Errors)}", !res.Succeeded);
            });
        });
    }

    /// <summary>
    /// System-wide icon entries need admin rights. If the prompt is declined, Reset sees them and keeps the icon files.
    /// </summary>
    private static void ClearShellIconsElevated()
    {
        if (!ZeroAura.ThemeEngine.Appliers.IconPackApplier.HasOwnedShellIcons(new ZeroAura.ThemeEngine.Platform.WindowsRegistryStore()) ||
            new ZeroAura.ThemeEngine.Platform.WindowsShellNotifier().IsProcessElevated()) return;
        try
        {
            string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
            using var helper = Process.Start(new ProcessStartInfo(exe, "--clear-shell-icons") { UseShellExecute = true, Verb = "runas" });
            helper?.WaitForExit(60000);
        }
        catch { }
    }

    private void ResetToDefaults()
    {
        IsConfirmingReset = false; IsBusy = true; ProgressLabel = "Resetting ZERO AURA to stock Windows appearance...";
        bool restartExp = RestartExplorerForIcons;
        Task.Run(() =>
        {
            ClearShellIconsElevated();
            var res = _manager.ResetToWindowsDefaults(restartExp);
            Application.Current?.Dispatcher.Invoke(() =>
            {
                IsBusy = false; ProgressPercent = 0; ProgressLabel = string.Empty;
                if (res.Succeeded)
                {
                    _applied = _manager.LoadUserState();
                    _widgetConfig.Enabled = false;
                    RaiseAllWidgetProps();
                    WidgetsChanged?.Invoke(_widgetConfig);
                    StopLiveWallpaper();
                    _floatingDockEnabled = false;
                    OnPropertyChanged(nameof(FloatingDockEnabled));
                    FloatingDockChanged?.Invoke(false, false);

                    SelectedAppearanceMode = AuraAppearanceMode.Light;
                    SelectedAccentHex = "#0078D4";
                    SelectedIconMode = AuraIconMode.WindowsDefault;
                    SelectedIconTintHex = "Default";
                    SelectedCursorScheme = "WindowsDefault";
                    SelectedTaskbarStyle = AuraTaskbarStyle.Classic;
                    TaskbarHideSearch = false;
                    TaskbarHideTaskView = false;
                    TaskbarHideWidgets = false;
                    AppliedThemeId = "windows-default";
                    ThemeVisualSwapRequested?.Invoke("aura-light", ReducedTransparency, ReducedMotion);
                }
                RefreshHarmonyAndState();
                RefreshIconPreviewGrid();
                RefreshSnapshots();
                RefreshLogs();
                ShowToast(res.Succeeded ? string.Join(" ", new[] { "Reset to stock Windows appearance (Project Zero preserved)." }.Concat(res.Warnings.Take(1))) : $"Reset failed: {string.Join("; ", res.Errors)}", !res.Succeeded);
            });
        });
    }

    private void RaiseAllWidgetProps()
    {
        OnPropertyChanged(nameof(WidgetsEnabled));
        OnPropertyChanged(nameof(WidgetShowAnalogClock));
        OnPropertyChanged(nameof(WidgetShowClock));
        OnPropertyChanged(nameof(WidgetShowStats));
        OnPropertyChanged(nameof(WidgetShowCalendar));
        OnPropertyChanged(nameof(WidgetShowBattery));
        OnPropertyChanged(nameof(WidgetShowFocusTimer));
        OnPropertyChanged(nameof(WidgetShowNotes));
        OnPropertyChanged(nameof(WidgetShowMediaPlayer));
        OnPropertyChanged(nameof(WidgetShowWeather));
        OnPropertyChanged(nameof(WidgetShowStorage));
        OnPropertyChanged(nameof(WidgetShowNetwork));
        OnPropertyChanged(nameof(WidgetShowProgress));
        foreach (string kind in AuraWidgetConfig.MoreKinds.Keys) OnPropertyChanged("WidgetShow" + kind);
        OnPropertyChanged(nameof(WidgetOpacity));
        OnPropertyChanged(nameof(WidgetOpacityPercentText));
        OnPropertyChanged(nameof(WidgetOpacityLabel));
        OnPropertyChanged(nameof(WidgetStatusText));
    }

    // A wallpaper change starts from its animation, so another change can arrive before it. They run one after another.
    private Task _lastChange = Task.CompletedTask;

    private Task RunTransactionAsync(AuraThemeManifest manifest, ThemeApplyOptions opts, string successLabel, Action? afterSuccess = null) =>
        _lastChange = RunTransactionAfter(_lastChange, manifest, opts, successLabel, afterSuccess);

    private async Task RunTransactionAfter(Task previous, AuraThemeManifest manifest, ThemeApplyOptions opts, string successLabel, Action? afterSuccess)
    {
        try { await previous; } catch { }
        IsBusy = true; ProgressPercent = 5; ProgressLabel = "Preparing snapshot...";
        // Choices are saved as soon as they are clicked, so what was really applied before comes from _applied.
        opts.PreviousState ??= _manager.LoadUserState();
        ThemeTransactionManager.CopySections(_applied, opts.PreviousState, ThemeTransactionManager.SectionsOf(opts).Where(s => s != "Layout").ToList());
        var prog = new Progress<ThemeApplyProgress>(p => Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            ProgressPercent = p.Percent; ProgressLabel = p.Stage;
        })));

        await Task.Run(() =>
        {
            var res = _manager.ApplyTheme(manifest, opts, prog);
            Application.Current?.Dispatcher.Invoke(() =>
            {
                IsBusy = false; ProgressPercent = 0; ProgressLabel = string.Empty;
                if (res.Succeeded)
                {
                    ThemeTransactionManager.CopySections(_manager.LoadUserState(), _applied, ThemeTransactionManager.SectionsOf(opts));
                    if (opts.ApplyAppearance && opts.ApplyWallpaper && opts.ApplyIcons) AppliedThemeId = manifest.Id;
                    if (opts.ApplyWallpaper) StopLiveWallpaper();
                    string msg = res.Warnings.Count > 0 ? $"{successLabel} ({res.Warnings[0]})" : successLabel;
                    ShowToast(msg, false);
                    afterSuccess?.Invoke();
                }
                else
                {
                    string reason = res.RolledBack ? "Rolled back safely. " : "";
                    ShowToast($"{reason}{string.Join("; ", res.Errors)}", true);
                }
                RefreshHarmonyAndState(); RefreshSnapshots(); RefreshLogs();
            });
        });
    }

    private void RefreshSnapshots()
    {
        Snapshots.Clear();
        foreach (var s in _snapshots.ListSnapshots()) Snapshots.Add(new SnapshotItemViewModel(s));
        RaiseSnapshotProps();
        RestoreLatestSnapshotCommand.RaiseCanExecuteChanged();
    }

    private void RaiseSnapshotProps()
    {
        OnPropertyChanged(nameof(SnapshotCount));
        OnPropertyChanged(nameof(HasNoSnapshots));
        OnPropertyChanged(nameof(VisibleSnapshots));
        OnPropertyChanged(nameof(HasMoreSnapshots));
        OnPropertyChanged(nameof(SnapshotToggleText));
    }

    private void RefreshLogs()
    {
        DiagnosticsLogLines.Clear();
        var lines = _logger.GetSnapshot();
        for (int i = lines.Count - 1; i >= 0 && DiagnosticsLogLines.Count < 40; i--) DiagnosticsLogLines.Add(lines[i]);
        OnPropertyChanged(nameof(HasNoLogs));
    }

    private const string StartupRunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupApprovedKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string StartupValueName = "ZERO AURA";
    private const string LegacyStartupValueName = "ZeroAuraDesktop";

    private static bool IsStartupRegistryEnabled()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(StartupRunKeyPath, writable: false);
            bool hasRun = key?.GetValue(StartupValueName) is string s && !string.IsNullOrWhiteSpace(s);
            if (!hasRun) return false;
            using var approved = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(StartupApprovedKeyPath, writable: false);
            if (approved?.GetValue(StartupValueName) is byte[] bytes && bytes.Length > 0)
            {
                return bytes[0] == 0x02;
            }
            return true;
        }
        catch { return false; }
    }

    private static void ApplyStartupRegistry(bool enable)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(StartupRunKeyPath, writable: true);
            if (key == null) return;
            key.DeleteValue(LegacyStartupValueName, throwOnMissingValue: false);
            if (enable)
            {
                string exe = Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
                {
                    key.SetValue(StartupValueName, $"\"{exe}\" --tray", Microsoft.Win32.RegistryValueKind.String);
                }
                using var approved = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(StartupApprovedKeyPath, writable: true);
                if (approved != null)
                {
                    byte[] enabledBytes = { 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
                    approved.SetValue(StartupValueName, enabledBytes, Microsoft.Win32.RegistryValueKind.Binary);
                    approved.DeleteValue(LegacyStartupValueName, throwOnMissingValue: false);
                }
            }
            else
            {
                key.DeleteValue(StartupValueName, throwOnMissingValue: false);
            }
        }
        catch { }
    }

    private void PersistPrefs()
    {
        if (_isInitializing) return;
        lock (_manager.StateLock) SavePrefs();
    }

    private void SavePrefs()
    {
        var st = _manager.LoadUserState();
        if (SelectedTheme != null) st.ActiveThemeId = SelectedTheme.Id;
        st.ActiveAppearanceMode = SelectedAppearanceMode.ToString();
        st.ActiveAccentHex = SelectedAccentHex;
        string activeWall = !string.IsNullOrWhiteSpace(CustomWallpaperPath)
            ? CustomWallpaperPath
            : (SelectedWallpaper?.FullPath4K ?? _currentHeroWallpaperPath);
        if (!string.IsNullOrWhiteSpace(activeWall)) st.ActiveWallpaperPath = activeWall;
        st.ActiveIconMode = SelectedIconMode.ToString();
        st.ActiveIconTintHex = SelectedIconTintHex;
        st.ActiveSoundScheme = EnableSounds ? "ZeroAura" : "Muted";
        st.ActiveCursorScheme = SelectedCursorScheme;
        st.ActiveTaskbarStyle = SelectedTaskbarStyle.ToString();
        st.TaskbarHideSearch = _taskbarHideSearch;
        st.TaskbarHideTaskView = _taskbarHideTaskView;
        st.TaskbarHideWidgets = _taskbarHideWidgets;
        st.ReducedMotion = ReducedMotion;
        st.ReducedTransparency = ReducedTransparency;
        st.WallpaperTransition = SelectedTransition.ToString();
        st.PreferredFontFamily = SelectedFontFamily;
        st.FloatingDockEnabled = _floatingDockEnabled;
        st.ReplaceNativeTaskbar = _autoHideNativeTaskbar;
        st.LaunchAtStartup = _launchAtStartup;
        st.KeepRunningInTray = _keepRunningInTray;
        st.AutoPauseInGames = _autoPauseInGames;
        st.DockHideWhenCovered = _dockHideWhenCovered;
        st.LiveWallpaperPath = _liveWallpaperPath;
        st.LiveWallpaperPluggedOnly = _liveWallpaperPluggedOnly;
        st.LastPage = _selectedNavIndex;
        st.CustomStartMenuEnabled = _customStartMenuEnabled;
        st.StartMenuHookWinKey = _startMenuHookWinKey;
        st.StartMenuLayout = _startMenuLayout;
        st.StartMenuOpacity = _startMenuOpacity;
        st.StartMenuShowQuickFolders = _startMenuShowQuickFolders;
        st.StartMenuShowAllApps = _startMenuShowAllApps;
        st.PinnedDockApps = PinnedDockApps.Select(a => a.Clone()).ToList();
        st.Widgets = _widgetConfig;
        _manager.SaveUserState(st);
    }

    private void LaunchProjectZeroControl()
    {
        if (!CanLaunchProjectZeroControl) return;
        try { Process.Start(new ProcessStartInfo(Harmony.ProjectZeroControlExePath) { UseShellExecute = true }); }
        catch (Exception ex) { ShowToast($"Could not open Project Zero Control: {ex.Message}", true); }
    }

    private void OpenLogsFolder()
    {
        try { Directory.CreateDirectory(_paths.LogsDir); Process.Start(new ProcessStartInfo(_paths.LogsDir) { UseShellExecute = true }); }
        catch { }
    }

    private void ShowToast(string message, bool isError)
    {
        ToastMessage = message; ToastIsError = isError; IsToastVisible = true;
        ToastRequested?.Invoke(message, isError);
    }
}
