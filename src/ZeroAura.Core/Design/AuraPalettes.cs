using ZeroAura.Core.Models;

namespace ZeroAura.Core.Design;

public sealed class AuraAccentPreset
{
    public AuraAccentPreset(
        string id,
        string name,
        string lightAccent,
        string lightHover,
        string lightSoft,
        string lightOnAccent,
        string darkAccent,
        string darkHover,
        string darkSoft,
        string darkOnAccent)
    {
        Id = id;
        Name = name;
        LightAccent = lightAccent;
        LightHover = lightHover;
        LightSoft = lightSoft;
        LightOnAccent = lightOnAccent;
        DarkAccent = darkAccent;
        DarkHover = darkHover;
        DarkSoft = darkSoft;
        DarkOnAccent = darkOnAccent;
    }

    public string Id { get; }
    public string Name { get; }
    public string LightAccent { get; }
    public string LightHover { get; }
    public string LightSoft { get; }
    public string LightOnAccent { get; }
    public string DarkAccent { get; }
    public string DarkHover { get; }
    public string DarkSoft { get; }
    public string DarkOnAccent { get; }
}

public static class AuraPalettes
{
    public const string ProductName = "ZERO AURA";
    public const string ParentProductName = "PROJECT ZERO";
    public const string Tagline = "A refined Windows experience, designed around you.";

    public static AuraColorPalette AuraLight() => new()
    {
        Canvas = "#F7F5F0",
        Surface = "#FDFCF9",
        Elevated = "#FFFFFF",
        Sidebar = "#F1EFE9",
        BorderHairline = "#E4E0D6",
        BorderStrong = "#CFCAC0",
        InkPrimary = "#1B1D22",
        InkSecondary = "#505664",
        InkMuted = "#5E6574",
        AccentPrimary = "#4275A0",
        AccentHover = "#366287",
        AccentSoft = "#E8F0F7",
        AccentHighlight = "#7BA7CC",
        OnAccentInk = "#FFFFFF",
        Success = "#2E7D5B",
        Warning = "#9A6712",
        Danger = "#B83B4B",
        TranslucentSurface = "#D9FDFCF9"
    };

    public static AuraColorPalette AuraDark() => new()
    {
        Canvas = "#121418",
        Surface = "#1A1D24",
        Elevated = "#222630",
        Sidebar = "#15181E",
        BorderHairline = "#2B303C",
        BorderStrong = "#3C4354",
        InkPrimary = "#F2F4F8",
        InkSecondary = "#9EA6B8",
        InkMuted = "#8A92A6",
        AccentPrimary = "#82ACD9",
        AccentHover = "#97BCE3",
        AccentSoft = "#1E2938",
        AccentHighlight = "#6A96C4",
        OnAccentInk = "#0F1217",
        Success = "#4CC38A",
        Warning = "#E5B454",
        Danger = "#E57382",
        TranslucentSurface = "#CC1A1D24"
    };

    public static AuraColorPalette AuraLavender() => new()
    {
        Canvas = "#F6F4FA",
        Surface = "#FCFBFD",
        Elevated = "#FFFFFF",
        Sidebar = "#EFEBF6",
        BorderHairline = "#E2DCEB",
        BorderStrong = "#C9C1D9",
        InkPrimary = "#1F1B29",
        InkSecondary = "#564F68",
        InkMuted = "#645B78",
        AccentPrimary = "#6E5E9C",
        AccentHover = "#5C4D87",
        AccentSoft = "#EEE9F8",
        AccentHighlight = "#9B8CC4",
        OnAccentInk = "#FFFFFF",
        Success = "#2E7D5B",
        Warning = "#9A6712",
        Danger = "#B83B4B",
        TranslucentSurface = "#D9FCFBFD"
    };

    public static IReadOnlyList<AuraAccentPreset> AccentPresets { get; } = new[]
    {
        new AuraAccentPreset(
            "ice-blue", "Muted Ice Blue",
            "#4275A0", "#366287", "#E8F0F7", "#FFFFFF",
            "#82ACD9", "#97BCE3", "#1E2938", "#0F1217"),
        new AuraAccentPreset(
            "soft-lavender", "Soft Lavender",
            "#6E5E9C", "#5C4D87", "#EEE9F8", "#FFFFFF",
            "#B0A2DB", "#C1B5E5", "#292338", "#0F1217"),
        new AuraAccentPreset(
            "muted-cyan", "Muted Cyan",
            "#3B7A87", "#306570", "#E6F1F3", "#FFFFFF",
            "#72B6C4", "#89C5D1", "#1B2E33", "#0F1217"),
        new AuraAccentPreset(
            "warm-silver", "Warm Silver",
            "#59606E", "#484E5A", "#ECEEF2", "#FFFFFF",
            "#B5BDC9", "#C8CFD9", "#262A33", "#0F1217")
    };

    public static AuraThemeManifest CreateAuraLightManifest() => new()
    {
        SchemaVersion = "1.0",
        Id = "aura-light",
        Name = "Aura Light",
        Version = "1.0.0",
        Author = "Zero Aura Design Team",
        Description = "Warm ivory surfaces, pearl depth, subtle silver hairlines, and muted ice-blue accents for calm daytime clarity.",
        Tagline = Tagline,
        AppearanceMode = nameof(AuraAppearanceMode.Light),
        SupportedWindowsMinBuild = 22000,
        Palette = AuraLight(),
        Assets = new AuraThemeAssets
        {
            DesktopWallpaper4K = "wallpapers/4k/aura-light-horizon.png",
            DesktopWallpaperLaptop = "wallpapers/laptop/aura-light-horizon.png",
            LockScreenWallpaper = "wallpapers/lockscreen/lockscreen-aura-light.png",
            PreviewImage = "themes/aura-light/preview.png",
            UserAvatar = "brand/user-avatar-light.png",
            IconPackDirectory = "icons/aura-default",
            SoundPackManifest = "sounds/soundpack.json",
            CursorScheme = "Windows Default"
        },
        Preferences = new AuraThemePreferences
        {
            DefaultTaskbarStyle = nameof(AuraTaskbarStyle.MinimalTranslucent),
            EnableTransparency = true,
            CornerRadius = 12,
            EnableSounds = true,
            IconMode = nameof(AuraIconMode.ZeroAura)
        }
    };

    public static AuraThemeManifest CreateAuraDarkManifest() => new()
    {
        SchemaVersion = "1.0",
        Id = "aura-dark",
        Name = "Aura Dark",
        Version = "1.0.0",
        Author = "Zero Aura Design Team",
        Description = "Deep graphite canvas, dark slate translucent surfaces, balanced contrast, and muted ice-blue accents. The flagship theme.",
        Tagline = Tagline,
        AppearanceMode = nameof(AuraAppearanceMode.Dark),
        SupportedWindowsMinBuild = 22000,
        Palette = AuraDark(),
        Assets = new AuraThemeAssets
        {
            DesktopWallpaper4K = "wallpapers/4k/aura-dark-obsidian-veil.png",
            DesktopWallpaperLaptop = "wallpapers/laptop/aura-dark-obsidian-veil.png",
            LockScreenWallpaper = "wallpapers/lockscreen/lockscreen-aura-dark.png",
            PreviewImage = "themes/aura-dark/preview.png",
            UserAvatar = "brand/user-avatar-dark.png",
            IconPackDirectory = "icons/aura-default",
            SoundPackManifest = "sounds/soundpack.json",
            CursorScheme = "Windows Default"
        },
        Preferences = new AuraThemePreferences
        {
            DefaultTaskbarStyle = nameof(AuraTaskbarStyle.MinimalTranslucent),
            EnableTransparency = true,
            CornerRadius = 12,
            EnableSounds = true,
            IconMode = nameof(AuraIconMode.ZeroAura)
        }
    };

    public static AuraThemeManifest CreateAuraLavenderManifest() => new()
    {
        SchemaVersion = "1.0",
        Id = "aura-lavender",
        Name = "Aura Lavender",
        Version = "1.0.0",
        Author = "Zero Aura Design Team",
        Description = "Soft pearl and white surfaces paired with silver details, subtle purple atmospheric light, and muted lavender accents.",
        Tagline = Tagline,
        AppearanceMode = nameof(AuraAppearanceMode.Light),
        SupportedWindowsMinBuild = 22000,
        Palette = AuraLavender(),
        Assets = new AuraThemeAssets
        {
            DesktopWallpaper4K = "wallpapers/4k/aura-lavender-silk.png",
            DesktopWallpaperLaptop = "wallpapers/laptop/aura-lavender-silk.png",
            LockScreenWallpaper = "wallpapers/lockscreen/lockscreen-aura-lavender.png",
            PreviewImage = "themes/aura-lavender/preview.png",
            UserAvatar = "brand/user-avatar-lavender.png",
            IconPackDirectory = "icons/aura-default",
            SoundPackManifest = "sounds/soundpack.json",
            CursorScheme = "Windows Default"
        },
        Preferences = new AuraThemePreferences
        {
            DefaultTaskbarStyle = nameof(AuraTaskbarStyle.MinimalTranslucent),
            EnableTransparency = true,
            CornerRadius = 12,
            EnableSounds = true,
            IconMode = nameof(AuraIconMode.ZeroAura)
        }
    };

    public static IReadOnlyList<AuraThemeManifest> GetBuiltInThemes() => new[]
    {
        CreateAuraLightManifest(),
        CreateAuraDarkManifest(),
        CreateAuraLavenderManifest()
    };
}
