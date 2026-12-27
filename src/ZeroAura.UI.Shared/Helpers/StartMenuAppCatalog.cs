using System.IO;
using System.Windows.Media.Imaging;

namespace ZeroAura.UI.Shared.Helpers;

public sealed class StartMenuAppEntry
{
    public string Name { get; set; } = string.Empty;
    public string ShortcutPath { get; set; } = string.Empty;
    private BitmapSource? _icon;
    private bool _iconLoaded;

    /// <summary>
    /// Lazily resolves and caches the shell icon on first access (virtualized ListBox only triggers visible rows).
    /// </summary>
    public BitmapSource? Icon
    {
        get
        {
            if (!_iconLoaded)
            {
                _iconLoaded = true;
                if (!string.IsNullOrWhiteSpace(ShortcutPath) && File.Exists(ShortcutPath))
                {
                    _icon = NativeStockIconExtractor.GetFileIcon(ShortcutPath);
                }
            }
            return _icon;
        }
    }

    public void UnloadIcon()
    {
        _icon = null;
        _iconLoaded = false;
    }
}

/// <summary>
/// Lightweight Start Menu shortcut indexer and filter.
/// Scans Start Menu Programs folders once on demand; filters noise shortcuts cleanly.
/// </summary>
public static class StartMenuAppCatalog
{
    private static readonly string[] NoiseTokens =
    {
        "uninstall", "readme", "release notes", "help", "documentation",
        "manual", "website", "license", "changelog", "visit "
    };

    public static List<StartMenuAppEntry> ScanInstalledApps()
    {
        var results = new List<StartMenuAppEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string commonPrograms = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
        string userPrograms = Environment.GetFolderPath(Environment.SpecialFolder.Programs);

        foreach (string root in new[] { userPrograms, commonPrograms })
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
            try
            {
                foreach (string lnk in Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories))
                {
                    string name = Path.GetFileNameWithoutExtension(lnk).Trim();
                    if (string.IsNullOrEmpty(name)) continue;
                    if (IsNoiseShortcut(name)) continue;
                    if (!seen.Add(name)) continue;

                    results.Add(new StartMenuAppEntry
                    {
                        Name = name,
                        ShortcutPath = lnk
                    });
                }
            }
            catch { }
        }

        return results.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static bool IsNoiseShortcut(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return true;
        for (int i = 0; i < NoiseTokens.Length; i++)
        {
            if (name.IndexOf(NoiseTokens[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
        }
        return false;
    }

    public static List<StartMenuAppEntry> FilterApps(IReadOnlyList<StartMenuAppEntry> all, string? query)
    {
        if (all == null || all.Count == 0) return new List<StartMenuAppEntry>();
        if (string.IsNullOrWhiteSpace(query)) return all.ToList();

        string q = query!.Trim();
        var prefix = new List<StartMenuAppEntry>();
        var contains = new List<StartMenuAppEntry>();

        for (int i = 0; i < all.Count; i++)
        {
            var entry = all[i];
            if (string.IsNullOrWhiteSpace(entry.Name)) continue;
            if (entry.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase))
            {
                prefix.Add(entry);
            }
            else if (entry.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                contains.Add(entry);
            }
        }

        prefix.AddRange(contains);
        return prefix;
    }
}
