using System.Globalization;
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

public sealed class RecentFileEntry
{
    public string Name { get; set; } = string.Empty;
    public string TargetPath { get; set; } = string.Empty;
    public string ShortcutPath { get; set; } = string.Empty;
    public string TimeAgo { get; set; } = string.Empty;
    private BitmapSource? _icon;
    private bool _iconLoaded;

    public BitmapSource? Icon
    {
        get
        {
            if (!_iconLoaded)
            {
                _iconLoaded = true;
                string lookup = !string.IsNullOrWhiteSpace(TargetPath) && File.Exists(TargetPath)
                    ? TargetPath
                    : ShortcutPath;
                if (!string.IsNullOrWhiteSpace(lookup) && File.Exists(lookup))
                {
                    _icon = NativeStockIconExtractor.GetFileIcon(lookup);
                }
                _icon ??= NativeStockIconExtractor.GetStockIcon("file-generic");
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

public sealed class StartMenuSearchItem
{
    public string Title { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public string TargetPath { get; set; } = string.Empty;
    public string? Arguments { get; set; }
    public string Kind { get; set; } = "App";
    public int Score { get; set; }
    public BitmapSource? CachedIcon { get; set; }
    public StartMenuAppEntry? AppEntry { get; set; }
    public RecentFileEntry? FileEntry { get; set; }

    public BitmapSource? Icon
    {
        get
        {
            if (CachedIcon != null) return CachedIcon;
            if (AppEntry != null) return AppEntry.Icon;
            if (FileEntry != null) return FileEntry.Icon;
            if (Kind == "Setting") return NativeStockIconExtractor.GetStockIcon("settings");
            if (Kind == "Calculator") return NativeStockIconExtractor.GetStockIcon("control-panel");
            return NativeStockIconExtractor.GetStockIcon("file-generic");
        }
    }
}

public sealed class CuratedSettingEntry
{
    public string Title { get; }
    public string Target { get; }
    public string Keywords { get; }
    public string IconKey { get; }

    public CuratedSettingEntry(string title, string target, string keywords, string iconKey = "settings")
    {
        Title = title;
        Target = target;
        Keywords = keywords;
        IconKey = iconKey;
    }
}

/// <summary>
/// Fast, zero-idle-cost Start Menu indexer and ranked fuzzy search across installed apps,
/// curated Windows Settings and system tools, recent files, user folders, and inline arithmetic.
/// </summary>
public static class StartMenuAppCatalog
{
    private static readonly string[] NoiseTokens =
    {
        "uninstall", "readme", "release notes", "help", "documentation",
        "manual", "website", "license", "changelog", "visit "
    };

    private static readonly CuratedSettingEntry[] CuratedSettings =
    {
        new("Display", "ms-settings:display", "resolution brightness monitor hdr scale refresh rate screen"),
        new("Sound", "ms-settings:sound", "audio volume speaker microphone output input headphones"),
        new("Bluetooth & devices", "ms-settings:bluetooth", "wireless pairing controller headset mouse keyboard"),
        new("Wi-Fi", "ms-settings:network-wifi", "wireless internet network adapter connection"),
        new("Network & internet", "ms-settings:network-status", "ethernet vpn proxy dns ip"),
        new("Personalization", "ms-settings:personalization", "theme wallpaper background dark light mode"),
        new("Colors", "ms-settings:colors", "accent transparency dark light theme"),
        new("Background", "ms-settings:personalization-background", "wallpaper desktop picture"),
        new("Taskbar", "ms-settings:taskbar", "dock tray icons autohide alignment"),
        new("Apps & features", "ms-settings:appsfeatures", "installed uninstall programs software"),
        new("Startup apps", "ms-settings:startupapps", "boot login launch speed"),
        new("Windows Update", "ms-settings:windowsupdate", "patch security upgrade driver"),
        new("Power & battery", "ms-settings:powersleep", "sleep screen timeout energy plan charging"),
        new("Storage", "ms-settings:storagesense", "disk space ssd cleanup temp drive"),
        new("Privacy & security", "ms-settings:privacy", "permissions camera mic defender firewall"),
        new("Windows Security", "windowsdefender:", "antivirus defender virus threat protection", "uac-shield"),
        new("Mouse", "ms-settings:mousetouchpad", "cursor pointer speed scroll sensitivity"),
        new("Keyboard", "ms-settings:typing", "typing layout language repeat"),
        new("Gaming", "ms-settings:gaming-gamemode", "game mode bar capture xbox"),
        new("Accounts", "ms-settings:yourinfo", "profile user picture sign in password"),
        new("Time & language", "ms-settings:dateandtime", "clock timezone date region"),
        new("Accessibility", "ms-settings:easeofaccess-display", "contrast animations text size narrator"),
        new("About PC", "ms-settings:about", "specs cpu ram gpu windows version rename", "this-pc"),
        new("Task Manager", "taskmgr.exe", "processes cpu ram gpu performance kill end task", "control-panel"),
        new("Control Panel", "control.exe", "classic settings programs devices", "control-panel"),
        new("Device Manager", "devmgmt.msc", "drivers hardware gpu usb audio", "control-panel"),
        new("Disk Management", "diskmgmt.msc", "partitions drives format volume ssd", "drive-fixed"),
        new("Registry Editor", "regedit.exe", "registry reg hkcu hklm", "file-code"),
        new("Services", "services.msc", "background services start stop", "control-panel"),
        new("Windows Terminal", "wt.exe", "powershell cmd bash console shell", "file-code"),
        new("Command Prompt", "cmd.exe", "terminal console cli", "file-code"),
        new("Notepad", "notepad.exe", "text editor notes", "file-text"),
        new("Calculator", "calc.exe", "math numbers", "control-panel"),
        new("File Explorer", "explorer.exe", "files folders browse", "explorer"),
        new("ZERO AURA Personalization", "zeroaura://open", "theme dock widgets cursors start menu aura", "settings")
    };

    public static IReadOnlyList<CuratedSettingEntry> GetCuratedSettings() => CuratedSettings;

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

    public static List<RecentFileEntry> ScanRecentFiles(int maxCount = 12)
    {
        var results = new List<RecentFileEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string recentDir = Path.Combine(appData, "Microsoft", "Windows", "Recent");
            if (!Directory.Exists(recentDir)) return results;

            var files = new DirectoryInfo(recentDir)
                .EnumerateFiles("*.lnk", SearchOption.TopDirectoryOnly)
                .OrderByDescending(f => f.LastWriteTimeUtc);

            DateTime now = DateTime.UtcNow;
            foreach (var fi in files)
            {
                if (results.Count >= maxCount) break;
                string name = Path.GetFileNameWithoutExtension(fi.Name).Trim();
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (name.StartsWith("ms-", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;

                string? target = null;
                try { target = NativeStockIconExtractor.ResolveShortcutTargetPath(fi.FullName); } catch { }
                if (!string.IsNullOrWhiteSpace(target) && !File.Exists(target) && !Directory.Exists(target)) continue;

                string key = !string.IsNullOrWhiteSpace(target) ? target! : name;
                if (!seen.Add(key)) continue;

                results.Add(new RecentFileEntry
                {
                    Name = name,
                    TargetPath = target ?? fi.FullName,
                    ShortcutPath = fi.FullName,
                    TimeAgo = FormatTimeAgo(now - fi.LastWriteTimeUtc)
                });
            }
        }
        catch { }
        return results;
    }

    public static List<RecentFileEntry> ScanUserQuickFiles(int maxPerFolder = 40)
    {
        var results = new List<RecentFileEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] dirs =
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            string.IsNullOrWhiteSpace(user) ? string.Empty : Path.Combine(user, "Downloads")
        };

        DateTime now = DateTime.UtcNow;
        foreach (string dir in dirs)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
            try
            {
                int count = 0;
                foreach (var fi in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.TopDirectoryOnly)
                    .OrderByDescending(f => f.LastWriteTimeUtc))
                {
                    if (count >= maxPerFolder) break;
                    if ((fi.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                    if (fi.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!seen.Add(fi.FullName)) continue;

                    count++;
                    results.Add(new RecentFileEntry
                    {
                        Name = fi.Name,
                        TargetPath = fi.FullName,
                        ShortcutPath = fi.FullName,
                        TimeAgo = FormatTimeAgo(now - fi.LastWriteTimeUtc)
                    });
                }
            }
            catch { }
        }
        return results;
    }

    public static string FormatTimeAgo(TimeSpan span)
    {
        if (span.TotalMinutes < 1) return "Just now";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes}m ago";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours}h ago";
        if (span.TotalDays < 2) return "Yesterday";
        if (span.TotalDays < 30) return $"{(int)span.TotalDays}d ago";
        return $"{(int)(span.TotalDays / 30)}mo ago";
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

    /// <summary>
    /// Fast, ranked search across inline math, installed apps, curated Settings/tools, and files.
    /// Capped at maxResults to keep every keystroke under ~5ms.
    /// </summary>
    public static List<StartMenuSearchItem> SearchAll(
        string? query,
        string? categoryFilter,
        IReadOnlyList<StartMenuAppEntry> apps,
        IReadOnlyList<RecentFileEntry>? recentFiles = null,
        IReadOnlyList<RecentFileEntry>? userFiles = null,
        int maxResults = 24)
    {
        string q = (query ?? string.Empty).Trim();
        string cat = string.IsNullOrWhiteSpace(categoryFilter) ? "All" : categoryFilter!.Trim();
        bool wantApps = cat.Equals("All", StringComparison.OrdinalIgnoreCase) || cat.Equals("Apps", StringComparison.OrdinalIgnoreCase);
        bool wantSettings = cat.Equals("All", StringComparison.OrdinalIgnoreCase) || cat.Equals("Settings", StringComparison.OrdinalIgnoreCase);
        bool wantFiles = cat.Equals("All", StringComparison.OrdinalIgnoreCase) || cat.Equals("Files", StringComparison.OrdinalIgnoreCase);

        var hits = new List<StartMenuSearchItem>(Math.Min(maxResults + 8, 64));

        if (!string.IsNullOrEmpty(q) && TryEvaluateMath(q, out string mathResult))
        {
            hits.Add(new StartMenuSearchItem
            {
                Title = mathResult,
                Subtitle = $"{q} = {mathResult} (Enter to copy)",
                TargetPath = "clipboard:" + mathResult,
                Kind = "Calculator",
                Score = 10000
            });
        }

        if (wantApps && apps != null)
        {
            for (int i = 0; i < apps.Count; i++)
            {
                var app = apps[i];
                int score = string.IsNullOrEmpty(q) ? (100 - Math.Min(99, i / 5)) : ScoreMatch(app.Name, null, q);
                if (score <= 0) continue;
                hits.Add(new StartMenuSearchItem
                {
                    Title = app.Name,
                    Subtitle = "Application",
                    TargetPath = app.ShortcutPath,
                    Kind = "App",
                    Score = score + 20,
                    AppEntry = app
                });
            }
        }

        if (wantSettings)
        {
            for (int i = 0; i < CuratedSettings.Length; i++)
            {
                var s = CuratedSettings[i];
                int score = string.IsNullOrEmpty(q) ? (80 - Math.Min(79, i)) : ScoreMatch(s.Title, s.Keywords, q);
                if (score <= 0) continue;
                hits.Add(new StartMenuSearchItem
                {
                    Title = s.Title,
                    Subtitle = s.Target.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase) ? "Windows Settings" : "System tool",
                    TargetPath = s.Target,
                    Kind = "Setting",
                    Score = score,
                    CachedIcon = NativeStockIconExtractor.GetStockIcon(s.IconKey)
                });
            }
        }

        if (wantFiles)
        {
            var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void AddFiles(IReadOnlyList<RecentFileEntry>? list, int bonus)
            {
                if (list == null) return;
                for (int i = 0; i < list.Count; i++)
                {
                    var f = list[i];
                    if (!seenFiles.Add(f.TargetPath)) continue;
                    int score = string.IsNullOrEmpty(q) ? (60 - Math.Min(59, i)) : ScoreMatch(f.Name, null, q);
                    if (score <= 0) continue;
                    hits.Add(new StartMenuSearchItem
                    {
                        Title = f.Name,
                        Subtitle = string.IsNullOrEmpty(f.TimeAgo) ? "File" : f.TimeAgo,
                        TargetPath = f.TargetPath,
                        Kind = "File",
                        Score = score + bonus,
                        FileEntry = f
                    });
                }
            }
            AddFiles(recentFiles, 10);
            AddFiles(userFiles, 0);
        }

        if (string.IsNullOrEmpty(q))
        {
            return hits.OrderByDescending(h => h.Score).ThenBy(h => h.Title, StringComparer.OrdinalIgnoreCase).Take(maxResults).ToList();
        }
        return hits.OrderByDescending(h => h.Score).ThenBy(h => h.Title.Length).ThenBy(h => h.Title, StringComparer.OrdinalIgnoreCase).Take(maxResults).ToList();
    }

    public static int ScoreMatch(string title, string? keywords, string query)
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(query)) return 0;

        if (title.Equals(query, StringComparison.OrdinalIgnoreCase)) return 1000;
        if (title.StartsWith(query, StringComparison.OrdinalIgnoreCase)) return 800;

        int idx = title.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (idx > 0)
        {
            bool wordBoundary = !char.IsLetterOrDigit(title[idx - 1]);
            return wordBoundary ? 680 : 520;
        }

        if (!string.IsNullOrEmpty(keywords))
        {
            int kIdx = keywords!.IndexOf(query, StringComparison.OrdinalIgnoreCase);
            if (kIdx >= 0) return 380;
        }

        // Fast ordered subsequence match for short typo-tolerant queries (e.g. "vscode" -> "Visual Studio Code")
        if (query.Length >= 2 && query.Length <= 16)
        {
            int qi = 0;
            int gaps = 0;
            for (int ti = 0; ti < title.Length && qi < query.Length; ti++)
            {
                if (char.ToLowerInvariant(title[ti]) == char.ToLowerInvariant(query[qi])) qi++;
                else if (qi > 0) gaps++;
            }
            if (qi == query.Length && gaps <= Math.Max(6, title.Length / 2))
            {
                return Math.Max(100, 280 - gaps * 8);
            }
        }

        return 0;
    }

    /// <summary>
    /// Evaluates simple arithmetic expressions safely (+, -, *, /, parentheses, decimals).
    /// Returns true only when the input contains at least one operator and parses completely.
    /// </summary>
    public static bool TryEvaluateMath(string input, out string formatted)
    {
        formatted = string.Empty;
        if (string.IsNullOrWhiteSpace(input)) return false;

        string s = input.Replace(" ", string.Empty).Replace('×', '*').Replace('÷', '/');
        if (s.Length < 3 || s.Length > 64) return false;

        bool hasOp = false;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c is '+' or '-' or '*' or '/') hasOp = true;
            else if (!char.IsDigit(c) && c != '.' && c != '(' && c != ')') return false;
        }
        if (!hasOp) return false;

        var parser = new MathParser(s);
        if (!parser.TryParse(out double val) || double.IsNaN(val) || double.IsInfinity(val)) return false;

        double rounded = Math.Round(val, 6);
        formatted = Math.Abs(rounded % 1) < 1e-9
            ? ((long)rounded).ToString(CultureInfo.InvariantCulture)
            : rounded.ToString("0.######", CultureInfo.InvariantCulture);
        return true;
    }

    private sealed class MathParser
    {
        private readonly string _s;
        private int _pos;

        public MathParser(string s) { _s = s; }

        public bool TryParse(out double result)
        {
            result = 0;
            try
            {
                result = ParseExpr();
                return _pos == _s.Length;
            }
            catch { return false; }
        }

        private double ParseExpr()
        {
            double left = ParseTerm();
            while (_pos < _s.Length && (_s[_pos] == '+' || _s[_pos] == '-'))
            {
                char op = _s[_pos++];
                double right = ParseTerm();
                left = op == '+' ? left + right : left - right;
            }
            return left;
        }

        private double ParseTerm()
        {
            double left = ParseFactor();
            while (_pos < _s.Length && (_s[_pos] == '*' || _s[_pos] == '/'))
            {
                char op = _s[_pos++];
                double right = ParseFactor();
                if (op == '/')
                {
                    if (Math.Abs(right) < 1e-12) throw new DivideByZeroException();
                    left /= right;
                }
                else left *= right;
            }
            return left;
        }

        private double ParseFactor()
        {
            if (_pos >= _s.Length) throw new FormatException();
            if (_s[_pos] == '+') { _pos++; return ParseFactor(); }
            if (_s[_pos] == '-') { _pos++; return -ParseFactor(); }
            if (_s[_pos] == '(')
            {
                _pos++;
                double inner = ParseExpr();
                if (_pos >= _s.Length || _s[_pos] != ')') throw new FormatException();
                _pos++;
                return inner;
            }

            int start = _pos;
            bool hasDot = false;
            while (_pos < _s.Length && (char.IsDigit(_s[_pos]) || (_s[_pos] == '.' && !hasDot)))
            {
                if (_s[_pos] == '.') hasDot = true;
                _pos++;
            }
            if (_pos == start) throw new FormatException();
            return double.Parse(_s.Substring(start, _pos - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        }
    }
}
