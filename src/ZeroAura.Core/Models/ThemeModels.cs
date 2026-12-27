using System.Runtime.Serialization;

namespace ZeroAura.Core.Models;

public enum AuraAppearanceMode
{
    Light = 0,
    Dark = 1,
    FollowWindows = 2
}

public enum AuraIconMode
{
    ZeroAura = 0,
    WindowsDefault = 1,
    Mixed = 2,
    ProjectZeroSync = 3
}

public enum AuraTaskbarStyle
{
    Classic = 0,
    MinimalTranslucent = 1,
    FloatingDock = 2
}

public enum AuraBackdropMode
{
    Mica = 0,
    MicaAlt = 1,
    Acrylic = 2,
    Solid = 3
}

public enum AuraWallpaperTransition
{
    Grow = 0,
    Wipe = 1,
    Wave = 2,
    Center = 3,
    Outer = 4,
    Fade = 5
}

[DataContract]
public sealed class AuraColorPalette
{
    [DataMember(Name = "canvas", Order = 1)]
    public string Canvas { get; set; } = string.Empty;

    [DataMember(Name = "surface", Order = 2)]
    public string Surface { get; set; } = string.Empty;

    [DataMember(Name = "elevated", Order = 3)]
    public string Elevated { get; set; } = string.Empty;

    [DataMember(Name = "sidebar", Order = 4)]
    public string Sidebar { get; set; } = string.Empty;

    [DataMember(Name = "borderHairline", Order = 5)]
    public string BorderHairline { get; set; } = string.Empty;

    [DataMember(Name = "borderStrong", Order = 6)]
    public string BorderStrong { get; set; } = string.Empty;

    [DataMember(Name = "inkPrimary", Order = 7)]
    public string InkPrimary { get; set; } = string.Empty;

    [DataMember(Name = "inkSecondary", Order = 8)]
    public string InkSecondary { get; set; } = string.Empty;

    [DataMember(Name = "inkMuted", Order = 9)]
    public string InkMuted { get; set; } = string.Empty;

    [DataMember(Name = "accentPrimary", Order = 10)]
    public string AccentPrimary { get; set; } = string.Empty;

    [DataMember(Name = "accentHover", Order = 11)]
    public string AccentHover { get; set; } = string.Empty;

    [DataMember(Name = "accentSoft", Order = 12)]
    public string AccentSoft { get; set; } = string.Empty;

    [DataMember(Name = "accentHighlight", Order = 13)]
    public string AccentHighlight { get; set; } = string.Empty;

    [DataMember(Name = "onAccentInk", Order = 14)]
    public string OnAccentInk { get; set; } = string.Empty;

    [DataMember(Name = "success", Order = 15)]
    public string Success { get; set; } = string.Empty;

    [DataMember(Name = "warning", Order = 16)]
    public string Warning { get; set; } = string.Empty;

    [DataMember(Name = "danger", Order = 17)]
    public string Danger { get; set; } = string.Empty;

    [DataMember(Name = "translucentSurface", Order = 18)]
    public string TranslucentSurface { get; set; } = string.Empty;
}

[DataContract]
public sealed class AuraThemeAssets
{
    [DataMember(Name = "desktopWallpaper4K", Order = 1)]
    public string DesktopWallpaper4K { get; set; } = string.Empty;

    [DataMember(Name = "desktopWallpaperLaptop", Order = 2)]
    public string DesktopWallpaperLaptop { get; set; } = string.Empty;

    [DataMember(Name = "lockScreenWallpaper", Order = 3)]
    public string LockScreenWallpaper { get; set; } = string.Empty;

    [DataMember(Name = "previewImage", Order = 4)]
    public string PreviewImage { get; set; } = string.Empty;

    [DataMember(Name = "userAvatar", Order = 5)]
    public string UserAvatar { get; set; } = string.Empty;

    [DataMember(Name = "iconPackDirectory", Order = 6)]
    public string IconPackDirectory { get; set; } = string.Empty;

    [DataMember(Name = "soundPackManifest", Order = 7)]
    public string SoundPackManifest { get; set; } = string.Empty;

    [DataMember(Name = "cursorScheme", Order = 8)]
    public string CursorScheme { get; set; } = "Windows Default";
}

[DataContract]
public sealed class AuraThemePreferences
{
    [DataMember(Name = "defaultTaskbarStyle", Order = 1)]
    public string DefaultTaskbarStyle { get; set; } = nameof(AuraTaskbarStyle.MinimalTranslucent);

    [DataMember(Name = "enableTransparency", Order = 2)]
    public bool EnableTransparency { get; set; } = true;

    [DataMember(Name = "cornerRadius", Order = 3)]
    public int CornerRadius { get; set; } = 12;

    [DataMember(Name = "enableSounds", Order = 4)]
    public bool EnableSounds { get; set; } = true;

    [DataMember(Name = "iconMode", Order = 5)]
    public string IconMode { get; set; } = nameof(AuraIconMode.ZeroAura);
}

[DataContract]
public sealed class AuraThemeManifest
{
    [DataMember(Name = "schemaVersion", Order = 1)]
    public string SchemaVersion { get; set; } = "1.0";

    [DataMember(Name = "id", Order = 2)]
    public string Id { get; set; } = string.Empty;

    [DataMember(Name = "name", Order = 3)]
    public string Name { get; set; } = string.Empty;

    [DataMember(Name = "version", Order = 4)]
    public string Version { get; set; } = "1.0.0";

    [DataMember(Name = "author", Order = 5)]
    public string Author { get; set; } = "Zero Aura Design Team";

    [DataMember(Name = "description", Order = 6)]
    public string Description { get; set; } = string.Empty;

    [DataMember(Name = "tagline", Order = 7)]
    public string Tagline { get; set; } = "A refined Windows experience, designed around you.";

    [DataMember(Name = "appearanceMode", Order = 8)]
    public string AppearanceMode { get; set; } = nameof(AuraAppearanceMode.Dark);

    [DataMember(Name = "supportedWindowsMinBuild", Order = 9)]
    public int SupportedWindowsMinBuild { get; set; } = 22000;

    [DataMember(Name = "palette", Order = 10)]
    public AuraColorPalette Palette { get; set; } = new();

    [DataMember(Name = "assets", Order = 11)]
    public AuraThemeAssets Assets { get; set; } = new();

    [DataMember(Name = "preferences", Order = 12)]
    public AuraThemePreferences Preferences { get; set; } = new();

    [DataMember(Name = "requiredOptionalComponents", Order = 13)]
    public List<string> RequiredOptionalComponents { get; set; } = new();
}
