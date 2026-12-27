using ZeroAura.Core.Models;
using ZeroAura.Core.Serialization;
using ZeroAura.Core.Validation;
using ZeroAura.ThemeEngine.Abstractions;
using ZeroAura.ThemeEngine.Models;

namespace ZeroAura.ThemeEngine.Services;

public sealed class ThemeCatalogService
{
    private readonly IFileSystem _fs;
    private readonly string _assetsRoot;
    private readonly AuraPaths _paths;

    public ThemeCatalogService(IFileSystem fs, string assetsRoot, AuraPaths paths)
    {
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _assetsRoot = assetsRoot ?? throw new ArgumentNullException(nameof(assetsRoot));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
    }

    public string AssetsRoot => _assetsRoot;

    public ThemeCatalogLoadResult LoadAllThemes()
    {
        var result = new ThemeCatalogLoadResult();
        ScanThemesFolder(Path.Combine(_assetsRoot, "themes"), _assetsRoot, result);
        ScanThemesFolder(_paths.CustomThemesDir, _paths.CustomThemesDir, result);
        return result;
    }

    public WallpaperCatalog? LoadWallpaperCatalog()
    {
        string path = Path.Combine(_assetsRoot, "wallpapers", "wallpapers.json");
        if (!_fs.FileExists(path))
        {
            return null;
        }
        return AuraJson.Deserialize<WallpaperCatalog>(_fs.ReadAllText(path));
    }

    public IconPackManifest? LoadIconPackManifest(string relativeIconDir = "icons/aura-default")
    {
        string manifestPath = Path.Combine(_assetsRoot, "icons", "icons.json");
        if (!_fs.FileExists(manifestPath))
        {
            return null;
        }
        return AuraJson.Deserialize<IconPackManifest>(_fs.ReadAllText(manifestPath));
    }

    public SoundPackManifest? LoadSoundPackManifest(string relativeManifestPath = "sounds/soundpack.json")
    {
        string path = ResolveAssetPath(relativeManifestPath);
        if (string.IsNullOrEmpty(path) || !_fs.FileExists(path))
        {
            return null;
        }
        return AuraJson.Deserialize<SoundPackManifest>(_fs.ReadAllText(path));
    }

    public string ResolveAssetPath(string relativePath)
    {
        if (!ThemeManifestValidator.IsSafeRelativePath(relativePath, requireFileExtension: false, out _))
        {
            return string.Empty;
        }

        string rootFull = Path.GetFullPath(_assetsRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        string combined = Path.GetFullPath(Path.Combine(rootFull, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        return combined.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) ? combined : string.Empty;
    }

    private void ScanThemesFolder(string themesRoot, string validationRoot, ThemeCatalogLoadResult result)
    {
        if (!_fs.DirectoryExists(themesRoot))
        {
            return;
        }

        IReadOnlyList<string> manifestFiles = _fs.EnumerateFiles(themesRoot, "theme.json", recursive: true);
        foreach (string manifestPath in manifestFiles.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                string json = _fs.ReadAllText(manifestPath);
                var manifest = AuraJson.Deserialize<AuraThemeManifest>(json);
                var validation = ThemeManifestValidator.Validate(manifest, validationRoot);
                if (!validation.IsValid)
                {
                    result.RejectedDiagnostics.Add($"{manifestPath}: {string.Join(" | ", validation.Errors)}");
                    continue;
                }

                string dir = Path.GetDirectoryName(manifestPath) ?? themesRoot;
                result.Themes.Add(new ThemeDiscoveryItem(manifest, dir, manifestPath));
            }
            catch (Exception ex)
            {
                result.RejectedDiagnostics.Add($"{manifestPath}: {ex.Message}");
            }
        }
    }
}
