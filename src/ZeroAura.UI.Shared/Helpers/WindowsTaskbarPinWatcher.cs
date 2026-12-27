using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using ZeroAura.Core.Models;

namespace ZeroAura.UI.Shared.Helpers;

/// <summary>
/// Read-only watcher for Windows 11 native "Pin to taskbar" / "Unpin from taskbar" actions.
/// Monitors both:
/// 1. %AppData%\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar\*.lnk (Win32 apps)
/// 2. HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband (FavoritesChanges + Favorites AUMIDs)
/// Never modifies or deletes Windows taskbar shortcuts.
/// </summary>
public sealed class WindowsTaskbarPinWatcher : IDisposable
{
    private const string TaskbandRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband";
    private const string AppsFolderPrefix = @"shell:AppsFolder\";

    private static readonly Regex UwpAumidRegex = new(
        @"[A-Za-z0-9._-]+_[a-z0-9]{13}![A-Za-z0-9._-]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly string _pinnedDir;
    private FileSystemWatcher? _watcher;
    private readonly object _sync = new();
    private HashSet<string> _knownLnkPaths;
    private HashSet<string> _knownUwpAumids;
    private int _lastFavoritesChanges;
    private bool _disposed;

    public event Action? PinsChanged;

    public WindowsTaskbarPinWatcher()
    {
        _pinnedDir = GetWindowsTaskbarPinnedDir();
        _knownLnkPaths = new HashSet<string>(ReadPinnedLnkPaths(_pinnedDir), StringComparer.OrdinalIgnoreCase);
        _lastFavoritesChanges = ReadFavoritesChangesCounter();
        _knownUwpAumids = new HashSet<string>(ReadPinnedUwpAumids(), StringComparer.OrdinalIgnoreCase);
        TryStartWatcher();
    }

    public static string GetWindowsTaskbarPinnedDir()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar");
    }

    /// <summary>
    /// Extracts deduplicated Store/UWP AppUserModelIDs from Taskband\Favorites UTF-16LE bytes.
    /// Pure helper for deterministic unit testing.
    /// </summary>
    public static List<string> ExtractUwpAumidsFromFavoritesBytes(byte[]? raw)
    {
        var result = new List<string>();
        if (raw == null || raw.Length < 16) return result;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string text;
        try
        {
            text = Encoding.Unicode.GetString(raw);
        }
        catch
        {
            return result;
        }

        foreach (Match m in UwpAumidRegex.Matches(text))
        {
            string aumid = m.Value.Trim();
            if (string.IsNullOrEmpty(aumid)) continue;
            if (IsDuplicateBuiltinAumid(aumid)) continue;
            if (seen.Add(aumid))
            {
                result.Add(aumid);
            }
        }
        return result;
    }

    public static List<AuraDockAppItem> ReadAllWindowsPinnedApps()
    {
        var items = new List<AuraDockAppItem>();
        var seenTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string lnk in ReadPinnedLnkPaths(GetWindowsTaskbarPinnedDir()))
        {
            if (!seenTargets.Add(lnk)) continue;
            items.Add(new AuraDockAppItem
            {
                Name = Path.GetFileNameWithoutExtension(lnk),
                TargetPath = lnk
            });
        }

        foreach (string aumid in ReadPinnedUwpAumids())
        {
            string target = AppsFolderPrefix + aumid;
            if (!seenTargets.Add(target)) continue;
            items.Add(new AuraDockAppItem
            {
                Name = ResolveUwpDisplayName(aumid, target),
                TargetPath = target
            });
        }

        return items;
    }

    /// <summary>
    /// Diffs current Windows taskbar pins against the last snapshot.
    /// Returns true if any pin was added or removed since the previous call.
    /// </summary>
    public bool PollChanges(out List<AuraDockAppItem> added, out List<string> removedTargets)
    {
        added = new List<AuraDockAppItem>();
        removedTargets = new List<string>();

        lock (_sync)
        {
            if (_disposed) return false;

            var currentLnks = new HashSet<string>(ReadPinnedLnkPaths(_pinnedDir), StringComparer.OrdinalIgnoreCase);
            foreach (string lnk in currentLnks)
            {
                if (!_knownLnkPaths.Contains(lnk))
                {
                    added.Add(new AuraDockAppItem
                    {
                        Name = Path.GetFileNameWithoutExtension(lnk),
                        TargetPath = lnk
                    });
                }
            }
            foreach (string oldLnk in _knownLnkPaths)
            {
                if (!currentLnks.Contains(oldLnk))
                {
                    removedTargets.Add(oldLnk);
                }
            }
            _knownLnkPaths = currentLnks;

            int currentChanges = ReadFavoritesChangesCounter();
            if (currentChanges != _lastFavoritesChanges)
            {
                _lastFavoritesChanges = currentChanges;
                var currentUwp = new HashSet<string>(ReadPinnedUwpAumids(), StringComparer.OrdinalIgnoreCase);
                foreach (string aumid in currentUwp)
                {
                    if (!_knownUwpAumids.Contains(aumid))
                    {
                        string target = AppsFolderPrefix + aumid;
                        added.Add(new AuraDockAppItem
                        {
                            Name = ResolveUwpDisplayName(aumid, target),
                            TargetPath = target
                        });
                    }
                }
                foreach (string oldAumid in _knownUwpAumids)
                {
                    if (!currentUwp.Contains(oldAumid))
                    {
                        removedTargets.Add(AppsFolderPrefix + oldAumid);
                    }
                }
                _knownUwpAumids = currentUwp;
            }

            return added.Count > 0 || removedTargets.Count > 0;
        }
    }

    private void TryStartWatcher()
    {
        try
        {
            if (!Directory.Exists(_pinnedDir)) return;
            _watcher = new FileSystemWatcher(_pinnedDir, "*.lnk")
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
                IncludeSubdirectories = false,
                EnableRaisingEvents = true
            };
            _watcher.Created += OnWatcherEvent;
            _watcher.Deleted += OnWatcherEvent;
            _watcher.Renamed += OnWatcherEvent;
        }
        catch
        {
            // Polling in PollChanges still covers updates if FileSystemWatcher is unavailable.
        }
    }

    private void OnWatcherEvent(object sender, FileSystemEventArgs e)
    {
        if (_disposed) return;
        try { PinsChanged?.Invoke(); } catch { }
    }

    private static List<string> ReadPinnedLnkPaths(string dir)
    {
        var result = new List<string>();
        try
        {
            if (!Directory.Exists(dir)) return result;
            foreach (string file in Directory.GetFiles(dir, "*.lnk"))
            {
                string name = Path.GetFileName(file);
                if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.Equals("File Explorer.lnk", StringComparison.OrdinalIgnoreCase)) continue;
                result.Add(file);
            }
        }
        catch { }
        return result;
    }

    private static int ReadFavoritesChangesCounter()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(TaskbandRegistryPath, writable: false);
            if (key?.GetValue("FavoritesChanges") is int v) return v;
        }
        catch { }
        return 0;
    }

    private static List<string> ReadPinnedUwpAumids()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(TaskbandRegistryPath, writable: false);
            if (key?.GetValue("Favorites") is byte[] raw)
            {
                return ExtractUwpAumidsFromFavoritesBytes(raw);
            }
        }
        catch { }
        return new List<string>();
    }

    private static bool IsDuplicateBuiltinAumid(string aumid)
    {
        return aumid.IndexOf("Microsoft.Windows.Explorer", StringComparison.OrdinalIgnoreCase) >= 0 ||
               aumid.IndexOf("SystemSettings", StringComparison.OrdinalIgnoreCase) >= 0 ||
               aumid.IndexOf("windows.immersivecontrolpanel", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string ResolveUwpDisplayName(string aumid, string parsingName)
    {
        string? friendly = NativeStockIconExtractor.GetShellItemDisplayName(parsingName);
        if (!string.IsNullOrWhiteSpace(friendly)) return friendly!;

        // Fallback: clean package prefix before '_'
        int underscore = aumid.IndexOf('_');
        string pkg = underscore > 0 ? aumid.Substring(0, underscore) : aumid;
        int lastDot = pkg.LastIndexOf('.');
        return lastDot >= 0 && lastDot < pkg.Length - 1 ? pkg.Substring(lastDot + 1) : pkg;
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            if (_watcher != null)
            {
                try
                {
                    _watcher.EnableRaisingEvents = false;
                    _watcher.Created -= OnWatcherEvent;
                    _watcher.Deleted -= OnWatcherEvent;
                    _watcher.Renamed -= OnWatcherEvent;
                    _watcher.Dispose();
                }
                catch { }
                _watcher = null;
            }
        }
    }
}
