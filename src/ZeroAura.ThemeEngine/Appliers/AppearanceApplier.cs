using ZeroAura.Core.Models;
using ZeroAura.ThemeEngine.Abstractions;
using ZeroAura.ThemeEngine.Models;
using ZeroAura.ThemeEngine.Services;

namespace ZeroAura.ThemeEngine.Appliers;

public static class AppearanceApplier
{
    public const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    public const string DwmKey = @"Software\Microsoft\Windows\DWM";
    public const string ExplorerAccentKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent";

    public static void Apply(
        TransactionRecorder recorder,
        IRegistryStore registry,
        AuraThemeManifest manifest,
        ThemeApplyOptions options,
        out string effectiveModeName,
        out string effectiveAccentHex)
    {
        AuraAppearanceMode mode = ResolveMode(manifest.AppearanceMode, options.AppearanceModeOverride, registry);
        bool isLight = mode == AuraAppearanceMode.Light;
        int lightVal = isLight ? 1 : 0;
        effectiveModeName = isLight ? nameof(AuraAppearanceMode.Light) : nameof(AuraAppearanceMode.Dark);

        recorder.WriteRegistry("HKCU", PersonalizeKey, "AppsUseLightTheme", lightVal, "DWord");
        recorder.WriteRegistry("HKCU", PersonalizeKey, "SystemUsesLightTheme", lightVal, "DWord");

        bool enableTrans = options.EnableTransparencyOverride ?? manifest.Preferences.EnableTransparency;
        recorder.WriteRegistry("HKCU", PersonalizeKey, "EnableTransparency", enableTrans ? 1 : 0, "DWord");

        effectiveAccentHex = !string.IsNullOrWhiteSpace(options.AccentHexOverride)
            ? options.AccentHexOverride!.Trim()
            : manifest.Palette.AccentPrimary;

        if (AccentPaletteBuilder.TryHexToAbgrDword(effectiveAccentHex, out int abgr) &&
            AccentPaletteBuilder.TryHexToArgbDword(effectiveAccentHex, out int argb) &&
            AccentPaletteBuilder.TryBuildAccentPaletteBytes(effectiveAccentHex, out byte[] palette))
        {
            recorder.WriteRegistry("HKCU", PersonalizeKey, "ColorPrevalence", 0, "DWord");
            recorder.WriteRegistry("HKCU", DwmKey, "AccentColor", abgr, "DWord");
            recorder.WriteRegistry("HKCU", DwmKey, "ColorizationColor", argb, "DWord");
            recorder.WriteRegistry("HKCU", DwmKey, "ColorizationAfterglow", argb, "DWord");
            recorder.WriteRegistry("HKCU", ExplorerAccentKey, "AccentColorMenu", abgr, "DWord");
            recorder.WriteRegistry("HKCU", ExplorerAccentKey, "StartColorMenu", abgr, "DWord");
            recorder.WriteRegistry("HKCU", ExplorerAccentKey, "AccentPalette", palette, "Binary");
        }
        else
        {
            recorder.AddWarning($"Accent hex '{effectiveAccentHex}' could not be converted to DWM values; skipped accent update.");
        }
    }

    public static AuraAppearanceMode ResolveMode(
        string manifestMode,
        AuraAppearanceMode? overrideMode,
        IRegistryStore registry)
    {
        AuraAppearanceMode requested = overrideMode ?? ParseModeOrDark(manifestMode);
        if (requested == AuraAppearanceMode.FollowWindows)
        {
            var current = registry.Read("HKCU", PersonalizeKey, "AppsUseLightTheme");
            if (current.Exists && current.Value is int iv)
            {
                return iv == 0 ? AuraAppearanceMode.Dark : AuraAppearanceMode.Light;
            }
            return AuraAppearanceMode.Dark;
        }
        return requested;
    }

    private static AuraAppearanceMode ParseModeOrDark(string raw)
    {
        return Enum.TryParse<AuraAppearanceMode>(raw, ignoreCase: true, out var parsed)
            ? parsed
            : AuraAppearanceMode.Dark;
    }
}
