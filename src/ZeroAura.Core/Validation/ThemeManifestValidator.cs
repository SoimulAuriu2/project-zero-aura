using System.Text.RegularExpressions;
using ZeroAura.Core.Design;
using ZeroAura.Core.Models;

namespace ZeroAura.Core.Validation;

public sealed class ValidationResult
{
    public ValidationResult(List<string> errors, List<string> warnings)
    {
        Errors = errors;
        Warnings = warnings;
    }

    public IReadOnlyList<string> Errors { get; }
    public IReadOnlyList<string> Warnings { get; }
    public bool IsValid => Errors.Count == 0;
}

public static class ThemeManifestValidator
{
    private static readonly Regex ThemeIdRegex = new(
        "^[a-z0-9][a-z0-9-]{1,48}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex VersionRegex = new(
        @"^\d+\.\d+\.\d+$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly HashSet<string> AllowedFileExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".ico", ".cur", ".ani", ".wav", ".json"
    };

    private static readonly HashSet<string> BlockedExecutableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".ps1", ".psm1", ".bat", ".cmd", ".vbs", ".vbe",
        ".js", ".jse", ".wsf", ".wsh", ".msi", ".msp", ".reg", ".scr",
        ".com", ".hta", ".cpl", ".sys"
    };

    public static ValidationResult Validate(AuraThemeManifest? manifest, string? assetsRootDir = null)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        if (manifest == null)
        {
            errors.Add("Theme manifest is null.");
            return new ValidationResult(errors, warnings);
        }

        if (string.IsNullOrWhiteSpace(manifest.SchemaVersion))
        {
            errors.Add("schemaVersion is required.");
        }

        if (string.IsNullOrWhiteSpace(manifest.Id) || !ThemeIdRegex.IsMatch(manifest.Id))
        {
            errors.Add($"Theme id '{manifest.Id}' must be lowercase kebab-case (2-49 chars, letters/digits/hyphens).");
        }

        if (string.IsNullOrWhiteSpace(manifest.Name))
        {
            errors.Add("Theme name is required.");
        }

        if (string.IsNullOrWhiteSpace(manifest.Version) || !VersionRegex.IsMatch(manifest.Version))
        {
            errors.Add($"Theme version '{manifest.Version}' must follow semantic format MAJOR.MINOR.PATCH.");
        }

        if (string.IsNullOrWhiteSpace(manifest.Author))
        {
            errors.Add("Theme author is required.");
        }

        if (manifest.SupportedWindowsMinBuild < 22000)
        {
            errors.Add($"supportedWindowsMinBuild ({manifest.SupportedWindowsMinBuild}) must be >= 22000 (Windows 11).");
        }

        if (!Enum.TryParse<AuraAppearanceMode>(manifest.AppearanceMode, ignoreCase: false, out _))
        {
            errors.Add($"Invalid appearanceMode '{manifest.AppearanceMode}'.");
        }

        ValidatePalette(manifest.Palette, errors);
        ValidateAssets(manifest.Assets, assetsRootDir, errors);

        if (manifest.Preferences != null)
        {
            if (manifest.Preferences.CornerRadius < 0 || manifest.Preferences.CornerRadius > 24)
            {
                warnings.Add($"cornerRadius ({manifest.Preferences.CornerRadius}) is outside recommended range 0-24.");
            }
        }

        return new ValidationResult(errors, warnings);
    }

    public static bool IsSafeRelativePath(string? relativePath, bool requireFileExtension, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            error = "Path is empty.";
            return false;
        }

        string path = relativePath!.Trim();
        if (path.StartsWith("/", StringComparison.Ordinal) ||
            path.StartsWith("\\", StringComparison.Ordinal) ||
            Path.IsPathRooted(path) ||
            path.Contains(":"))
        {
            error = $"Path '{path}' must be relative and cannot contain a root or drive letter.";
            return false;
        }

        if (path.IndexOf('\0') >= 0)
        {
            error = $"Path '{path}' contains invalid null character.";
            return false;
        }

        string[] segments = path.Replace('\\', '/').Split('/');
        foreach (string seg in segments)
        {
            if (seg == ".." || seg.Length == 0)
            {
                error = $"Path '{path}' contains invalid traversal or empty segment.";
                return false;
            }
        }

        if (requireFileExtension)
        {
            string ext = Path.GetExtension(path);
            if (string.IsNullOrEmpty(ext))
            {
                error = $"File path '{path}' must include an allowlisted extension.";
                return false;
            }

            if (BlockedExecutableExtensions.Contains(ext) || !AllowedFileExtensions.Contains(ext))
            {
                error = $"File extension '{ext}' in '{path}' is not permitted in theme manifests.";
                return false;
            }
        }

        return true;
    }

    private static void ValidatePalette(AuraColorPalette? palette, List<string> errors)
    {
        if (palette == null)
        {
            errors.Add("Palette is required.");
            return;
        }

        var fields = new (string Name, string Value)[]
        {
            (nameof(palette.Canvas), palette.Canvas),
            (nameof(palette.Surface), palette.Surface),
            (nameof(palette.Elevated), palette.Elevated),
            (nameof(palette.Sidebar), palette.Sidebar),
            (nameof(palette.BorderHairline), palette.BorderHairline),
            (nameof(palette.BorderStrong), palette.BorderStrong),
            (nameof(palette.InkPrimary), palette.InkPrimary),
            (nameof(palette.InkSecondary), palette.InkSecondary),
            (nameof(palette.InkMuted), palette.InkMuted),
            (nameof(palette.AccentPrimary), palette.AccentPrimary),
            (nameof(palette.AccentHover), palette.AccentHover),
            (nameof(palette.AccentSoft), palette.AccentSoft),
            (nameof(palette.AccentHighlight), palette.AccentHighlight),
            (nameof(palette.OnAccentInk), palette.OnAccentInk),
            (nameof(palette.Success), palette.Success),
            (nameof(palette.Warning), palette.Warning),
            (nameof(palette.Danger), palette.Danger),
            (nameof(palette.TranslucentSurface), palette.TranslucentSurface)
        };

        bool allHexValid = true;
        foreach (var f in fields)
        {
            if (!ContrastMath.TryParseHexColor(f.Value, out _))
            {
                errors.Add($"Palette color '{f.Name}' has invalid hex value '{f.Value}'.");
                allHexValid = false;
            }
        }

        if (!allHexValid)
        {
            return;
        }

        double primaryContrast = ContrastMath.ContrastRatio(palette.InkPrimary, palette.Canvas);
        if (primaryContrast < 4.5)
        {
            errors.Add($"InkPrimary on Canvas contrast ratio ({primaryContrast:F2}:1) is below WCAG AA (4.5:1).");
        }

        double secondaryContrast = ContrastMath.ContrastRatio(palette.InkSecondary, palette.Surface);
        if (secondaryContrast < 4.5)
        {
            errors.Add($"InkSecondary on Surface contrast ratio ({secondaryContrast:F2}:1) is below WCAG AA (4.5:1).");
        }

        double accentInkContrast = ContrastMath.ContrastRatio(palette.OnAccentInk, palette.AccentPrimary);
        if (accentInkContrast < 4.5)
        {
            errors.Add($"OnAccentInk on AccentPrimary contrast ratio ({accentInkContrast:F2}:1) is below WCAG AA (4.5:1).");
        }
    }

    private static void ValidateAssets(AuraThemeAssets? assets, string? assetsRootDir, List<string> errors)
    {
        if (assets == null)
        {
            errors.Add("Assets section is required.");
            return;
        }

        var fileFields = new (string Name, string Path, bool Required)[]
        {
            (nameof(assets.DesktopWallpaper4K), assets.DesktopWallpaper4K, true),
            (nameof(assets.DesktopWallpaperLaptop), assets.DesktopWallpaperLaptop, true),
            (nameof(assets.LockScreenWallpaper), assets.LockScreenWallpaper, true),
            (nameof(assets.PreviewImage), assets.PreviewImage, true),
            (nameof(assets.UserAvatar), assets.UserAvatar, false),
            (nameof(assets.SoundPackManifest), assets.SoundPackManifest, false)
        };

        string? canonicalRoot = null;
        if (!string.IsNullOrWhiteSpace(assetsRootDir))
        {
            canonicalRoot = Path.GetFullPath(assetsRootDir!).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
        }

        foreach (var field in fileFields)
        {
            if (string.IsNullOrWhiteSpace(field.Path))
            {
                if (field.Required)
                {
                    errors.Add($"Asset '{field.Name}' is required.");
                }
                continue;
            }

            if (!IsSafeRelativePath(field.Path, requireFileExtension: true, out string pathErr))
            {
                errors.Add($"Asset '{field.Name}': {pathErr}");
                continue;
            }

            if (canonicalRoot != null)
            {
                string combined = Path.GetFullPath(Path.Combine(canonicalRoot, field.Path.Replace('/', Path.DirectorySeparatorChar)));
                if (!combined.StartsWith(canonicalRoot, StringComparison.OrdinalIgnoreCase))
                {
                    errors.Add($"Asset '{field.Name}' escapes the assets root directory.");
                }
                else if (!File.Exists(combined))
                {
                    errors.Add($"Asset '{field.Name}' file not found: '{field.Path}'.");
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(assets.IconPackDirectory))
        {
            if (!IsSafeRelativePath(assets.IconPackDirectory, requireFileExtension: false, out string dirErr))
            {
                errors.Add($"Asset '{nameof(assets.IconPackDirectory)}': {dirErr}");
            }
            else if (canonicalRoot != null)
            {
                string combinedDir = Path.GetFullPath(Path.Combine(canonicalRoot, assets.IconPackDirectory.Replace('/', Path.DirectorySeparatorChar)));
                if (!combinedDir.StartsWith(canonicalRoot, StringComparison.OrdinalIgnoreCase))
                {
                    errors.Add("Asset 'IconPackDirectory' escapes the assets root directory.");
                }
                else if (!Directory.Exists(combinedDir))
                {
                    errors.Add($"Asset 'IconPackDirectory' not found: '{assets.IconPackDirectory}'.");
                }
            }
        }
    }
}
