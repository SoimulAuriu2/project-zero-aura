using System.Runtime.Serialization;

namespace ZeroAura.Core.Models;

[DataContract]
public sealed class AuraWidgetConfig
{
    [DataMember(Name = "enabled", Order = 1)]
    public bool Enabled { get; set; }

    [DataMember(Name = "showClock", Order = 2)]
    public bool ShowClock { get; set; } = true;

    [DataMember(Name = "showSystemStats", Order = 3)]
    public bool ShowSystemStats { get; set; } = true;

    [DataMember(Name = "clockX", Order = 4)]
    public double ClockX { get; set; } = 48.0;

    [DataMember(Name = "clockY", Order = 5)]
    public double ClockY { get; set; } = 260.0;

    [DataMember(Name = "statsX", Order = 6)]
    public double StatsX { get; set; } = 262.0;

    [DataMember(Name = "statsY", Order = 7)]
    public double StatsY { get; set; } = 48.0;

    [DataMember(Name = "fontFamily", Order = 8)]
    public string FontFamily { get; set; } = "Segoe UI Variable Display, Segoe UI";

    [DataMember(Name = "opacity", Order = 9)]
    public double Opacity { get; set; } = 0.88;

    [DataMember(Name = "showAnalogClock", Order = 10)]
    public bool ShowAnalogClock { get; set; } = true;

    [DataMember(Name = "analogClockX", Order = 11)]
    public double AnalogClockX { get; set; } = 48.0;

    [DataMember(Name = "analogClockY", Order = 12)]
    public double AnalogClockY { get; set; } = 48.0;

    [DataMember(Name = "showCalendar", Order = 13)]
    public bool ShowCalendar { get; set; }

    [DataMember(Name = "calendarX", Order = 14)]
    public double CalendarX { get; set; } = 262.0;

    [DataMember(Name = "calendarY", Order = 15)]
    public double CalendarY { get; set; } = 232.0;

    [DataMember(Name = "showBattery", Order = 16)]
    public bool ShowBattery { get; set; }

    [DataMember(Name = "batteryX", Order = 17)]
    public double BatteryX { get; set; } = 48.0;

    [DataMember(Name = "batteryY", Order = 18)]
    public double BatteryY { get; set; } = 392.0;

    [DataMember(Name = "showFocusTimer", Order = 19)]
    public bool ShowFocusTimer { get; set; }

    [DataMember(Name = "focusTimerX", Order = 20)]
    public double FocusTimerX { get; set; } = 532.0;

    [DataMember(Name = "focusTimerY", Order = 21)]
    public double FocusTimerY { get; set; } = 48.0;

    [DataMember(Name = "showNotes", Order = 22)]
    public bool ShowNotes { get; set; }

    [DataMember(Name = "notesX", Order = 23)]
    public double NotesX { get; set; } = 532.0;

    [DataMember(Name = "notesY", Order = 24)]
    public double NotesY { get; set; } = 218.0;

    [DataMember(Name = "showMediaPlayer", Order = 25)]
    public bool ShowMediaPlayer { get; set; }

    [DataMember(Name = "mediaPlayerX", Order = 26)]
    public double MediaPlayerX { get; set; } = 532.0;

    [DataMember(Name = "mediaPlayerY", Order = 27)]
    public double MediaPlayerY { get; set; } = 456.0;

    [DataMember(Name = "showWeather", Order = 28)]
    public bool ShowWeather { get; set; }

    [DataMember(Name = "weatherX", Order = 29)]
    public double WeatherX { get; set; } = 532.0;

    [DataMember(Name = "weatherY", Order = 30)]
    public double WeatherY { get; set; } = 590.0;

    [DataMember(Name = "showStorage", Order = 42)]
    public bool ShowStorage { get; set; }

    [DataMember(Name = "storageX", Order = 43)]
    public double StorageX { get; set; } = NewColumnX;

    [DataMember(Name = "storageY", Order = 44)]
    public double StorageY { get; set; } = 48.0;

    [DataMember(Name = "showNetwork", Order = 45)]
    public bool ShowNetwork { get; set; }

    [DataMember(Name = "networkX", Order = 46)]
    public double NetworkX { get; set; } = NewColumnX;

    [DataMember(Name = "networkY", Order = 47)]
    public double NetworkY { get; set; } = 238.0;

    [DataMember(Name = "showProgress", Order = 48)]
    public bool ShowProgress { get; set; }

    [DataMember(Name = "progressX", Order = 49)]
    public double ProgressX { get; set; } = NewColumnX;

    [DataMember(Name = "progressY", Order = 50)]
    public double ProgressY { get; set; } = 376.0;

    /// <summary>The widgets added in 1.6.4 and where they go at first. They share one list instead of three settings each.</summary>
    public static readonly IReadOnlyDictionary<string, (double X, double Y)> MoreKinds = new Dictionary<string, (double X, double Y)>
    {
        ["Tasks"] = (1220, 48),
        ["WorldClock"] = (1220, 290),
        ["Countdown"] = (1220, 468),
        ["Habits"] = (262, 520),
        ["SunMoon"] = (916, 560),
        ["Breathe"] = (48, 490)
    };

    [DataMember(Name = "moreWidgets", Order = 51, EmitDefaultValue = false)]
    public List<AuraWidgetPlace>? MoreWidgets { get; set; }

    private AuraWidgetPlace? FindMore(string kind) => MoreWidgets?.FirstOrDefault(w => w != null && w.Kind == kind);

    private AuraWidgetPlace NeedMore(string kind)
    {
        var place = FindMore(kind);
        if (place != null) return place;
        var (x, y) = MoreKinds[kind];
        place = new AuraWidgetPlace { Kind = kind, X = x, Y = y };
        (MoreWidgets ??= new List<AuraWidgetPlace>()).Add(place);
        return place;
    }

    public bool IsShown(string kind) => FindMore(kind)?.Shown == true;
    public void SetShown(string kind, bool shown) => NeedMore(kind).Shown = shown;
    public (double X, double Y) GetPlace(string kind) =>
        FindMore(kind) is { } place ? (place.X, place.Y) : MoreKinds.TryGetValue(kind, out var start) ? start : (48.0, 48.0);

    public void SetPlace(string kind, double x, double y)
    {
        var place = NeedMore(kind);
        place.X = x;
        place.Y = y;
    }

    private const double NewColumnX = 916.0;

    // Settings and presets saved before 1.6.3 do not have these, and reading them skips the defaults above.
    [OnDeserializing]
    private void SetNewWidgetPlaces(StreamingContext context)
    {
        StorageX = NetworkX = ProgressX = NewColumnX;
        StorageY = 48.0;
        NetworkY = 238.0;
        ProgressY = 376.0;
    }

    [DataMember(Name = "weatherCity", Order = 31)]
    public string WeatherCity { get; set; } = string.Empty;

    [DataMember(Name = "widgetOpacities", Order = 32)]
    public Dictionary<string, double> WidgetOpacities { get; set; } = new();

    /// <summary>Widget size by kind; 1 is the default size.</summary>
    [DataMember(Name = "widgetScales", Order = 33)]
    public Dictionary<string, double> WidgetScales { get; set; } = new();

    /// <summary>Kinds that cannot be moved or resized until unlocked.</summary>
    [DataMember(Name = "lockedWidgets", Order = 34)]
    public List<string> LockedWidgets { get; set; } = new();

    public const double MinScale = 0.6;
    public const double MaxScale = 2.0;

    public double GetScale(string kindKey) =>
        WidgetScales != null && WidgetScales.TryGetValue(kindKey, out double s) && !double.IsNaN(s) ? Math.Max(MinScale, Math.Min(MaxScale, s)) : 1.0;

    public double GetEffectiveOpacity(string kindKey)
    {
        if (WidgetOpacities != null && WidgetOpacities.TryGetValue(kindKey, out double ov))
        {
            return Math.Max(0.0, Math.Min(1.0, ov));
        }
        return Math.Max(0.0, Math.Min(1.0, Opacity));
    }

    /// <summary>Screen size (in WPF units) the positions were made for. 0 means unknown, so positions are used as they are.</summary>
    [DataMember(Name = "layoutWidth", Order = 40)]
    public double LayoutWidth { get; set; }

    [DataMember(Name = "layoutHeight", Order = 41)]
    public double LayoutHeight { get; set; }

    public AuraWidgetConfig Clone() => new()
    {
        Enabled = Enabled,
        ShowClock = ShowClock,
        ShowSystemStats = ShowSystemStats,
        ClockX = ClockX,
        ClockY = ClockY,
        StatsX = StatsX,
        StatsY = StatsY,
        FontFamily = FontFamily,
        Opacity = Opacity,
        ShowAnalogClock = ShowAnalogClock,
        AnalogClockX = AnalogClockX,
        AnalogClockY = AnalogClockY,
        ShowCalendar = ShowCalendar,
        CalendarX = CalendarX,
        CalendarY = CalendarY,
        ShowBattery = ShowBattery,
        BatteryX = BatteryX,
        BatteryY = BatteryY,
        ShowFocusTimer = ShowFocusTimer,
        FocusTimerX = FocusTimerX,
        FocusTimerY = FocusTimerY,
        ShowNotes = ShowNotes,
        NotesX = NotesX,
        NotesY = NotesY,
        ShowMediaPlayer = ShowMediaPlayer,
        MediaPlayerX = MediaPlayerX,
        MediaPlayerY = MediaPlayerY,
        ShowWeather = ShowWeather,
        WeatherX = WeatherX,
        WeatherY = WeatherY,
        ShowStorage = ShowStorage,
        StorageX = StorageX,
        StorageY = StorageY,
        ShowNetwork = ShowNetwork,
        NetworkX = NetworkX,
        NetworkY = NetworkY,
        ShowProgress = ShowProgress,
        ProgressX = ProgressX,
        ProgressY = ProgressY,
        MoreWidgets = MoreWidgets?.Where(w => w != null).Select(w => new AuraWidgetPlace { Kind = w.Kind, Shown = w.Shown, X = w.X, Y = w.Y }).ToList(),
        WeatherCity = WeatherCity,
        LayoutWidth = LayoutWidth,
        LayoutHeight = LayoutHeight,
        WidgetScales = WidgetScales != null ? new Dictionary<string, double>(WidgetScales) : new Dictionary<string, double>(),
        LockedWidgets = LockedWidgets != null ? new List<string>(LockedWidgets) : new List<string>(),
        WidgetOpacities = WidgetOpacities != null ? new Dictionary<string, double>(WidgetOpacities, StringComparer.OrdinalIgnoreCase) : new Dictionary<string, double>()
    };
}

[DataContract]
public sealed class AuraWidgetPlace
{
    [DataMember(Name = "kind", Order = 1)]
    public string Kind { get; set; } = string.Empty;

    [DataMember(Name = "shown", Order = 2)]
    public bool Shown { get; set; }

    [DataMember(Name = "x", Order = 3)]
    public double X { get; set; }

    [DataMember(Name = "y", Order = 4)]
    public double Y { get; set; }
}

[DataContract]
public sealed class AuraDockAppItem
{
    [DataMember(Name = "name", Order = 1)]
    public string Name { get; set; } = string.Empty;

    [DataMember(Name = "targetPath", Order = 2)]
    public string TargetPath { get; set; } = string.Empty;

    [DataMember(Name = "arguments", Order = 3)]
    public string Arguments { get; set; } = string.Empty;

    public AuraDockAppItem Clone() => new()
    {
        Name = Name,
        TargetPath = TargetPath,
        Arguments = Arguments
    };
}

[DataContract]
public sealed class AuraTaskbarConfig
{
    [DataMember(Name = "style", Order = 1)]
    public string Style { get; set; } = nameof(AuraTaskbarStyle.MinimalTranslucent);

    [DataMember(Name = "alignCenter", Order = 2)]
    public bool AlignCenter { get; set; } = true;

    [DataMember(Name = "hideSearch", Order = 3)]
    public bool HideSearch { get; set; } = true;

    [DataMember(Name = "hideTaskView", Order = 4)]
    public bool HideTaskView { get; set; } = true;

    [DataMember(Name = "hideWidgets", Order = 5)]
    public bool HideWidgets { get; set; } = true;

    [DataMember(Name = "floatingDockEnabled", Order = 6)]
    public bool FloatingDockEnabled { get; set; }

    [DataMember(Name = "autoHideNativeTaskbar", Order = 7)]
    public bool AutoHideNativeTaskbar { get; set; } = true;

    [DataMember(Name = "pinnedApps", Order = 8)]
    public List<AuraDockAppItem> PinnedApps { get; set; } = CreateDefaultPinnedApps();

    public static List<AuraDockAppItem> CreateDefaultPinnedApps() =>
    [
        new() { Name = "File Explorer", TargetPath = "explorer.exe" },
        new() { Name = "Terminal", TargetPath = "wt.exe" },
        new() { Name = "Settings", TargetPath = "ms-settings:" }
    ];
}

[DataContract]
public sealed class AuraPresetManifest
{
    [DataMember(Name = "schemaVersion", Order = 1)]
    public string SchemaVersion { get; set; } = "1.0";

    [DataMember(Name = "id", Order = 2)]
    public string Id { get; set; } = string.Empty;

    [DataMember(Name = "name", Order = 3)]
    public string Name { get; set; } = string.Empty;

    [DataMember(Name = "author", Order = 4)]
    public string Author { get; set; } = "User";

    [DataMember(Name = "description", Order = 5)]
    public string Description { get; set; } = string.Empty;

    [DataMember(Name = "version", Order = 6)]
    public string Version { get; set; } = "1.0.0";

    [DataMember(Name = "createdUtc", Order = 7)]
    public string CreatedUtc { get; set; } = string.Empty;

    [DataMember(Name = "source", Order = 8)]
    public string Source { get; set; } = "Personal";

    [DataMember(Name = "tags", Order = 9)]
    public List<string> Tags { get; set; } = new();

    [DataMember(Name = "themeId", Order = 10)]
    public string ThemeId { get; set; } = "aura-dark";

    [DataMember(Name = "appearanceMode", Order = 11)]
    public string AppearanceMode { get; set; } = nameof(AuraAppearanceMode.Dark);

    [DataMember(Name = "accentHex", Order = 12)]
    public string AccentHex { get; set; } = "#82ACD9";

    [DataMember(Name = "enableTransparency", Order = 13)]
    public bool EnableTransparency { get; set; } = true;

    [DataMember(Name = "reducedMotion", Order = 14)]
    public bool ReducedMotion { get; set; }

    [DataMember(Name = "reducedTransparency", Order = 15)]
    public bool ReducedTransparency { get; set; }

    [DataMember(Name = "wallpaperId", Order = 16)]
    public string WallpaperId { get; set; } = string.Empty;

    [DataMember(Name = "embeddedWallpaperFile", Order = 17)]
    public string EmbeddedWallpaperFile { get; set; } = string.Empty;

    [DataMember(Name = "wallpaperTransition", Order = 18)]
    public string WallpaperTransition { get; set; } = nameof(AuraWallpaperTransition.Grow);

    [DataMember(Name = "iconMode", Order = 19)]
    public string IconMode { get; set; } = nameof(AuraIconMode.ZeroAura);

    [DataMember(Name = "iconTintHex", Order = 20)]
    public string IconTintHex { get; set; } = "Default";

    [DataMember(Name = "cursorScheme", Order = 21)]
    public string CursorScheme { get; set; } = "W11ConceptDark";

    [DataMember(Name = "enableSounds", Order = 22)]
    public bool EnableSounds { get; set; } = true;

    [DataMember(Name = "soundScheme", Order = 23)]
    public string SoundScheme { get; set; } = "ZeroAura";

    [DataMember(Name = "taskbar", Order = 24)]
    public AuraTaskbarConfig Taskbar { get; set; } = new();

    [DataMember(Name = "fontFamily", Order = 25)]
    public string FontFamily { get; set; } = "Segoe UI Variable Display, Segoe UI";

    [DataMember(Name = "widgets", Order = 26)]
    public AuraWidgetConfig Widgets { get; set; } = new();
}
