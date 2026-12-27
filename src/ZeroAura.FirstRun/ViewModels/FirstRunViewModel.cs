using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ZeroAura.Core.Design;
using ZeroAura.Core.Models;
using ZeroAura.FirstRun.Helpers;
using ZeroAura.ThemeEngine.Models;
using ZeroAura.ThemeEngine.Services;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.FirstRun.ViewModels;

public abstract class WizardNotify : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }
}

public sealed class WizardCommand : ICommand
{
    private readonly Action _execute;
    private readonly Func<bool>? _canExecute;
    public WizardCommand(Action execute, Func<bool>? canExecute = null) { _execute = execute; _canExecute = canExecute; }
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => _canExecute?.Invoke() ?? true;
    public void Execute(object? parameter) => _execute();
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

public sealed class WizardThemeChoice : WizardNotify
{
    private bool _isSelected;
    public WizardThemeChoice(AuraThemeManifest manifest, string assetsRoot)
    {
        Manifest = manifest;
        PreviewImage = WizardAssets.LoadBitmap(Path.Combine(assetsRoot, manifest.Assets.PreviewImage.Replace('/', Path.DirectorySeparatorChar)), 480);
        WallpaperPath = Path.Combine(assetsRoot, manifest.Assets.DesktopWallpaperLaptop.Replace('/', Path.DirectorySeparatorChar));
        Wallpaper4KPath = Path.Combine(assetsRoot, manifest.Assets.DesktopWallpaper4K.Replace('/', Path.DirectorySeparatorChar));
    }
    public AuraThemeManifest Manifest { get; }
    public string Id => Manifest.Id;
    public string Name => Manifest.Name;
    public string Description => Manifest.Description;
    public BitmapImage? PreviewImage { get; }
    public string WallpaperPath { get; }
    public string Wallpaper4KPath { get; }
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
}

public sealed class WizardWallpaperChoice : WizardNotify
{
    private bool _isSelected;
    public WizardWallpaperChoice(WallpaperEntry entry, string assetsRoot)
    {
        Entry = entry;
        FullPath4K = Path.Combine(assetsRoot, entry.Path4K.Replace('/', Path.DirectorySeparatorChar));
        LaptopPath = Path.Combine(assetsRoot, entry.PathLaptop.Replace('/', Path.DirectorySeparatorChar));
        Thumbnail = WizardAssets.LoadBitmap(Path.Combine(assetsRoot, entry.ThumbnailPath.Replace('/', Path.DirectorySeparatorChar)), 320);
    }
    public WallpaperEntry Entry { get; }
    public string Name => Entry.Name;
    public string Category => Entry.Category;
    public string FullPath4K { get; }
    public string LaptopPath { get; }
    public BitmapImage? Thumbnail { get; }
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
}

public sealed class WizardAccentChoice : WizardNotify
{
    private bool _isSelected;
    public WizardAccentChoice(AuraAccentPreset preset)
    {
        Preset = preset;
        Swatch = Freeze(preset.DarkAccent);
    }
    public AuraAccentPreset Preset { get; }
    public string Name => Preset.Name;
    public SolidColorBrush Swatch { get; }
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
    private static SolidColorBrush Freeze(string hex)
    {
        var c = ColorConverter.ConvertFromString(hex);
        var b = new SolidColorBrush(c is Color col ? col : Colors.SteelBlue);
        b.Freeze();
        return b;
    }
}

public sealed class WizardIconSample : WizardNotify
{
    private BitmapSource? _image;
    public WizardIconSample(string key, string category, string icoPath, string label)
    {
        Key = key;
        Category = category;
        IcoPath = icoPath;
        Label = label;
    }
    public string Key { get; }
    public string Category { get; }
    public string IcoPath { get; }
    public string Label { get; }
    public BitmapSource? Image { get => _image; set => SetProperty(ref _image, value); }
}

public sealed class FirstRunViewModel : WizardNotify
{
    private const int TotalSteps = 10;

    private readonly ThemeTransactionManager _manager;
    private readonly ThemeCatalogService _catalog;
    private readonly ProjectZeroSyncService _sync;
    private readonly bool _previewMode;

    private int _currentStep;
    private AuraAppearanceMode _appearanceMode = AuraAppearanceMode.Dark;
    private WizardThemeChoice? _selectedTheme;
    private WizardAccentChoice? _selectedAccent;
    private AuraIconMode _iconMode = AuraIconMode.ZeroAura;
    private WizardWallpaperChoice? _selectedWallpaper;
    private AuraTaskbarStyle _taskbarStyle = AuraTaskbarStyle.MinimalTranslucent;
    private AuraWallpaperTransition _wallpaperTransition = AuraWallpaperTransition.Grow;
    private bool _enableSounds = true;
    private bool _applyLockScreen;
    private bool _reducedMotion;
    private bool _reducedTransparency;
    private bool _isApplying;
    private int _applyProgress;
    private string _applyStatusText = string.Empty;
    private string _resultNote = string.Empty;
    private ProjectZeroHarmonyStatus _harmony = new();

    public event Action<string, bool, bool>? ThemeChanged;
    public event Action<string, AuraWallpaperTransition, Point>? WallpaperPreviewRequested;
    public event Action<int, int>? StepChanged;
    public event Action? RequestClose;

    public FirstRunViewModel(
        ThemeTransactionManager manager,
        ThemeCatalogService catalog,
        ProjectZeroSyncService sync,
        bool previewMode)
    {
        _manager = manager;
        _catalog = catalog;
        _sync = sync;
        _previewMode = previewMode;

        BackCommand = new WizardCommand(GoBack, () => CurrentStep > 0 && CurrentStep < 9 && !IsApplying);
        NextCommand = new WizardCommand(GoNext, () => !IsApplying);
        SkipCommand = new WizardCommand(() => RequestClose?.Invoke(), () => !IsApplying);
        OpenPersonalizationCommand = new WizardCommand(LaunchPersonalizationAndClose);
        FinishCommand = new WizardCommand(() => RequestClose?.Invoke());

        LoadData();
    }

    public ObservableCollection<WizardThemeChoice> Themes { get; } = new();
    public ObservableCollection<WizardAccentChoice> Accents { get; } = new();
    public ObservableCollection<WizardWallpaperChoice> Wallpapers { get; } = new();
    public ObservableCollection<WizardIconSample> IconSamples { get; } = new();

    public WizardCommand BackCommand { get; }
    public WizardCommand NextCommand { get; }
    public WizardCommand SkipCommand { get; }
    public WizardCommand OpenPersonalizationCommand { get; }
    public WizardCommand FinishCommand { get; }

    public bool IsPreviewMode => _previewMode;
    public bool IsProjectZeroDetected => _harmony.IsProjectZeroInstalled;
    public string WelcomeHarmonyText => _harmony.IsProjectZeroInstalled
        ? $"Project Zero {(_harmony.ProjectZeroVersion.Length > 0 ? "v" + _harmony.ProjectZeroVersion : "")} detected. Your privacy rules, drivers, and system essentials remain untouched.".Replace("  ", " ")
        : "Designed for Windows 11. Microsoft Defender, Windows Update, Store, Secure Boot, and BitLocker remain untouched.";

    public int CurrentStep
    {
        get => _currentStep;
        set
        {
            int prev = _currentStep;
            int clamped = value < 0 ? 0 : (value >= TotalSteps ? TotalSteps - 1 : value);
            if (SetProperty(ref _currentStep, clamped))
            {
                OnPropertyChanged(nameof(StepFraction));
                OnPropertyChanged(nameof(StepLabel));
                OnPropertyChanged(nameof(ShowFooter));
                OnPropertyChanged(nameof(IsSkippable));
                OnPropertyChanged(nameof(NextButtonLabel));
                OnPropertyChanged(nameof(SummaryAppearance));
                OnPropertyChanged(nameof(SummaryTheme));
                OnPropertyChanged(nameof(SummaryAccent));
                OnPropertyChanged(nameof(SummaryIcons));
                OnPropertyChanged(nameof(SummaryWallpaper));
                OnPropertyChanged(nameof(SummaryDesktop));
                BackCommand.RaiseCanExecuteChanged();
                StepChanged?.Invoke(prev, clamped);
            }
        }
    }

    public double StepFraction => (CurrentStep + 1.0) / TotalSteps;
    public string StepLabel => CurrentStep switch
    {
        0 => "Welcome",
        1 => "Appearance",
        2 => "Theme",
        3 => "Accent color",
        4 => "Icons",
        5 => "Wallpaper",
        6 => "Desktop experience",
        7 => "Privacy & accessibility",
        8 => "Review & apply",
        9 => "Complete",
        _ => "Setup"
    };

    public bool ShowFooter => CurrentStep < 9;
    public bool IsSkippable => CurrentStep == 0 || CurrentStep < 8;
    public string NextButtonLabel => CurrentStep switch
    {
        0 => "Get started",
        8 => _previewMode ? "Preview apply" : "Apply configuration",
        _ => "Continue"
    };

    public AuraAppearanceMode AppearanceMode
    {
        get => _appearanceMode;
        set
        {
            if (SetProperty(ref _appearanceMode, value))
            {
                if (value == AuraAppearanceMode.Light && SelectedTheme?.Id == "aura-dark")
                {
                    SelectTheme(Themes.FirstOrDefault(t => t.Id == "aura-light"));
                }
                else if (value == AuraAppearanceMode.Dark && SelectedTheme?.Id != "aura-dark")
                {
                    SelectTheme(Themes.FirstOrDefault(t => t.Id == "aura-dark"));
                }
                OnPropertyChanged(nameof(AccentContrastText));
            }
        }
    }

    public WizardThemeChoice? SelectedTheme
    {
        get => _selectedTheme;
        set
        {
            if (SetProperty(ref _selectedTheme, value) && value != null)
            {
                foreach (var t in Themes) t.IsSelected = ReferenceEquals(t, value);
                ThemeChanged?.Invoke(value.Id, ReducedTransparency, ReducedMotion);
                WallpaperPreviewRequested?.Invoke(value.WallpaperPath, WallpaperTransition, new Point(0.5, 0.5));
            }
        }
    }

    public WizardAccentChoice? SelectedAccent
    {
        get => _selectedAccent;
        set
        {
            if (SetProperty(ref _selectedAccent, value) && value != null)
            {
                foreach (var a in Accents) a.IsSelected = ReferenceEquals(a, value);
                OnPropertyChanged(nameof(AccentContrastText));
            }
        }
    }

    public string EffectiveAccentHex
    {
        get
        {
            if (SelectedAccent == null) return SelectedTheme?.Manifest.Palette.AccentPrimary ?? "#82ACD9";
            bool isLight = AppearanceMode == AuraAppearanceMode.Light
                || (AppearanceMode == AuraAppearanceMode.FollowWindows && !_harmony.IsDarkMode);
            return isLight ? SelectedAccent.Preset.LightAccent : SelectedAccent.Preset.DarkAccent;
        }
    }

    public string AccentContrastText
    {
        get
        {
            if (SelectedAccent == null) return string.Empty;
            bool isLight = AppearanceMode == AuraAppearanceMode.Light;
            string ink = isLight ? "#FFFFFF" : "#0F1217";
            string hex = isLight ? SelectedAccent.Preset.LightAccent : SelectedAccent.Preset.DarkAccent;
            double ratio = ContrastMath.ContrastRatio(ink, hex);
            return $"{SelectedAccent.Name}: {hex} ({ratio:F1}:1 contrast)";
        }
    }

    public AuraIconMode IconMode
    {
        get => _iconMode;
        set
        {
            if (SetProperty(ref _iconMode, value))
            {
                OnPropertyChanged(nameof(IconModePreviewCaption));
                RefreshIconSamples(value);
            }
        }
    }

    public string IconModePreviewCaption => IconMode switch
    {
        AuraIconMode.WindowsDefault => "Showing authentic Windows 11 stock icons from imageres.dll and shell32.dll.",
        AuraIconMode.Mixed => "Showing Zero Aura folders and shell icons paired with native Windows 11 file icons.",
        AuraIconMode.ProjectZeroSync => _harmony.HasProjectZeroIcons
            ? "Showing installed Project Zero Titanium-Slate icons."
            : "Project Zero is not installed on this PC; showing Windows 11 stock icons as preview.",
        _ => "Showing Zero Aura sculpted anodized icons for folders, shell, and files."
    };

    public WizardWallpaperChoice? SelectedWallpaper
    {
        get => _selectedWallpaper;
        set
        {
            if (SetProperty(ref _selectedWallpaper, value) && value != null)
            {
                foreach (var w in Wallpapers) w.IsSelected = ReferenceEquals(w, value);
                WallpaperPreviewRequested?.Invoke(value.LaptopPath, WallpaperTransition, new Point(0.45, 0.45));
            }
        }
    }

    public AuraTaskbarStyle TaskbarStyle
    {
        get => _taskbarStyle;
        set => SetProperty(ref _taskbarStyle, value);
    }

    public AuraWallpaperTransition WallpaperTransition
    {
        get => _wallpaperTransition;
        set => SetProperty(ref _wallpaperTransition, value);
    }

    public bool EnableSounds
    {
        get => _enableSounds;
        set => SetProperty(ref _enableSounds, value);
    }

    public bool ApplyLockScreen
    {
        get => _applyLockScreen;
        set => SetProperty(ref _applyLockScreen, value);
    }

    public bool ReducedMotion
    {
        get => _reducedMotion;
        set
        {
            if (SetProperty(ref _reducedMotion, value))
            {
                AuraMotion.ReducedMotionEnabled = value;
                ThemeChanged?.Invoke(SelectedTheme?.Id ?? "aura-dark", ReducedTransparency, value);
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
                ThemeChanged?.Invoke(SelectedTheme?.Id ?? "aura-dark", value, ReducedMotion);
            }
        }
    }

    public bool IsApplying
    {
        get => _isApplying;
        private set
        {
            if (SetProperty(ref _isApplying, value))
            {
                BackCommand.RaiseCanExecuteChanged();
                NextCommand.RaiseCanExecuteChanged();
                SkipCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public int ApplyProgress { get => _applyProgress; private set => SetProperty(ref _applyProgress, value); }
    public string ApplyStatusText { get => _applyStatusText; private set => SetProperty(ref _applyStatusText, value); }
    public string ResultNote { get => _resultNote; private set => SetProperty(ref _resultNote, value); }

    public string SummaryAppearance => AppearanceMode.ToString();
    public string SummaryTheme => SelectedTheme?.Name ?? "Aura Dark";
    public string SummaryAccent => SelectedAccent?.Name ?? "Muted Ice Blue";
    public string SummaryIcons => IconMode switch
    {
        AuraIconMode.ZeroAura => "Zero Aura icons",
        AuraIconMode.Mixed => "Mixed (folders & shell)",
        AuraIconMode.ProjectZeroSync => "Keep Project Zero icons",
        _ => "Original Windows icons"
    };
    public string SummaryWallpaper => SelectedWallpaper?.Name ?? "Obsidian Veil";
    public string SummaryDesktop
    {
        get
        {
            string tb = TaskbarStyle switch
            {
                AuraTaskbarStyle.MinimalTranslucent => "Minimal centered taskbar",
                AuraTaskbarStyle.FloatingDock => "Floating dock",
                _ => "Classic taskbar"
            };
            return $"{tb}, {WallpaperTransition} reveal, sounds {(EnableSounds ? "on" : "muted")}";
        }
    }

    public ThemeApplyOptions BuildApplyOptions() => new()
    {
        ApplyAppearance = true,
        AppearanceModeOverride = AppearanceMode,
        AccentHexOverride = EffectiveAccentHex,
        EnableTransparencyOverride = !ReducedTransparency,
        ApplyWallpaper = true,
        WallpaperPathOverride = SelectedWallpaper?.FullPath4K,
        ApplyLockScreen = ApplyLockScreen,
        ApplyIcons = true,
        IconModeOverride = IconMode,
        ApplySounds = true,
        DisableAllSounds = !EnableSounds,
        ApplyTaskbarPreferences = true,
        TaskbarStyleOverride = TaskbarStyle,
        DryRun = _previewMode
    };

    public void SelectTheme(WizardThemeChoice? choice)
    {
        if (choice != null) SelectedTheme = choice;
    }

    public void SelectWallpaper(WizardWallpaperChoice? choice, Point origin)
    {
        if (choice == null) return;
        foreach (var w in Wallpapers) w.IsSelected = ReferenceEquals(w, choice);
        _selectedWallpaper = choice;
        OnPropertyChanged(nameof(SelectedWallpaper));
        WallpaperPreviewRequested?.Invoke(choice.LaptopPath, WallpaperTransition, origin);
    }

    public void SelectAccent(WizardAccentChoice? choice)
    {
        if (choice != null) SelectedAccent = choice;
    }

    private void LoadData()
    {
        _harmony = _sync.InspectHarmonyStatus();

        foreach (var item in _catalog.LoadAllThemes().Themes)
        {
            Themes.Add(new WizardThemeChoice(item.Manifest, _catalog.AssetsRoot));
        }

        foreach (var p in AuraPalettes.AccentPresets)
        {
            Accents.Add(new WizardAccentChoice(p));
        }

        var wallCat = _catalog.LoadWallpaperCatalog();
        if (wallCat != null)
        {
            foreach (var entry in wallCat.Wallpapers.Where(w => !w.IsLockScreen))
            {
                Wallpapers.Add(new WizardWallpaperChoice(entry, _catalog.AssetsRoot));
            }
        }

        // Load 6 crisp 64px sample icons for Step 4 and sync immediately to active IconMode
        string iconDir = Path.Combine(_catalog.AssetsRoot, "icons", "aura-default");
        var samples = new (string Key, string Category, string File, string Label)[]
        {
            ("folder", "Folder", "folder.ico", "Folder"),
            ("folder-documents", "Folder", "folder-documents.ico", "Documents"),
            ("this-pc", "Shell", "this-pc.ico", "This PC"),
            ("drive-os", "Drive", "drive-os.ico", "OS Drive"),
            ("settings", "Shell", "settings.ico", "Settings"),
            ("file-code", "File", "file-code.ico", "Code")
        };
        foreach (var (key, cat, file, label) in samples)
        {
            IconSamples.Add(new WizardIconSample(key, cat, Path.Combine(iconDir, file), label));
        }

        _selectedTheme = Themes.FirstOrDefault(t => t.Id == "aura-dark") ?? Themes.FirstOrDefault();
        if (_selectedTheme != null) _selectedTheme.IsSelected = true;

        _selectedAccent = Accents.FirstOrDefault();
        if (_selectedAccent != null) _selectedAccent.IsSelected = true;

        _selectedWallpaper = Wallpapers.FirstOrDefault(w => w.Entry.Id == "aura-dark-obsidian-veil") ?? Wallpapers.FirstOrDefault();
        if (_selectedWallpaper != null) _selectedWallpaper.IsSelected = true;

        if (_harmony.HasProjectZeroIcons)
        {
            _iconMode = AuraIconMode.ProjectZeroSync;
        }
        RefreshIconSamples(_iconMode);
    }

    private void RefreshIconSamples(AuraIconMode mode)
    {
        string pzDir = _harmony.HasProjectZeroIcons ? _harmony.ProjectZeroIconsDir : string.Empty;
        foreach (var sample in IconSamples)
        {
            BitmapSource? img = null;
            if (mode == AuraIconMode.WindowsDefault)
            {
                img = NativeStockIconExtractor.GetStockIcon(sample.Key);
            }
            else if (mode == AuraIconMode.Mixed)
            {
                img = string.Equals(sample.Category, "File", StringComparison.OrdinalIgnoreCase)
                    ? NativeStockIconExtractor.GetStockIcon(sample.Key)
                    : (File.Exists(sample.IcoPath) ? WizardAssets.LoadIconBitmap(sample.IcoPath, 64) : null);
            }
            else if (mode == AuraIconMode.ProjectZeroSync)
            {
                if (!string.IsNullOrWhiteSpace(pzDir) && Directory.Exists(pzDir))
                {
                    string pzPath = Path.Combine(pzDir, Path.GetFileName(sample.IcoPath));
                    if (File.Exists(pzPath)) img = WizardAssets.LoadIconBitmap(pzPath, 64);
                }
                img ??= NativeStockIconExtractor.GetStockIcon(sample.Key);
            }
            else
            {
                img = File.Exists(sample.IcoPath) ? WizardAssets.LoadIconBitmap(sample.IcoPath, 64) : null;
            }

            sample.Image = img ?? (File.Exists(sample.IcoPath) ? WizardAssets.LoadIconBitmap(sample.IcoPath, 64) : null);
        }
    }

    private void GoBack()
    {
        if (CurrentStep > 0 && CurrentStep < 9) CurrentStep--;
    }

    private void GoNext()
    {
        if (CurrentStep == 8)
        {
            RunApply();
            return;
        }
        if (CurrentStep < 9) CurrentStep++;
    }

    private void RunApply()
    {
        var theme = SelectedTheme?.Manifest;
        if (theme == null) return;

        IsApplying = true;
        ApplyProgress = 10;
        ApplyStatusText = _previewMode ? "Simulating configuration preview..." : "Creating restoration snapshot...";

        var opts = BuildApplyOptions();
        var prog = new Progress<ThemeApplyProgress>(p =>
        {
            Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                ApplyProgress = p.Percent;
                ApplyStatusText = p.Stage;
            }));
        });

        Task.Run(async () =>
        {
            if (_previewMode)
            {
                var dry = _manager.ApplyTheme(theme, opts);
                for (int pct = 25; pct <= 100; pct += 25)
                {
                    await Task.Delay(140).ConfigureAwait(false);
                    Application.Current?.Dispatcher.Invoke(() =>
                    {
                        ApplyProgress = pct;
                        ApplyStatusText = pct < 100 ? "Validating preview plan..." : "Preview complete";
                    });
                }
                Application.Current?.Dispatcher.Invoke(() =>
                {
                    IsApplying = false;
                    ResultNote = $"Preview completed cleanly ({dry.PlannedActions.Count} actions verified). No system settings were modified.";
                    CurrentStep = 9;
                });
                return;
            }

            var res = _manager.ApplyTheme(theme, opts, prog);
            var st = _manager.LoadUserState();
            st.WallpaperTransition = WallpaperTransition.ToString();
            st.ReducedMotion = ReducedMotion;
            st.ReducedTransparency = ReducedTransparency;
            _manager.SaveUserState(st);

            Application.Current?.Dispatcher.Invoke(() =>
            {
                IsApplying = false;
                if (res.Succeeded)
                {
                    ResultNote = res.Warnings.Count > 0
                        ? $"Configuration applied. Note: {res.Warnings[0]}"
                        : "All selected settings applied cleanly with a reversible restoration snapshot.";
                    CurrentStep = 9;
                }
                else
                {
                    ApplyStatusText = res.RolledBack
                        ? $"Rolled back safely: {string.Join("; ", res.Errors)}"
                        : $"Error: {string.Join("; ", res.Errors)}";
                }
            });
        });
    }

    private void LaunchPersonalizationAndClose()
    {
        try
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates =
            {
                Path.Combine(baseDir, "ZeroAuraPersonalization.exe"),
                Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "ZeroAura.Personalization", "bin", "Release", "net472", "ZeroAuraPersonalization.exe")),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Zero Aura", "ZeroAuraPersonalization.exe")
            };
            string? exe = candidates.FirstOrDefault(File.Exists);
            if (exe != null)
            {
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            }
        }
        catch { }
        RequestClose?.Invoke();
    }
}
