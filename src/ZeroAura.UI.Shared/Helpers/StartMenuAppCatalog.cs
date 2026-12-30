using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;

namespace ZeroAura.UI.Shared.Helpers;

public sealed class StartMenuAppEntry
{
    public string Name { get; set; } = string.Empty;
    public string ShortcutPath { get; set; } = string.Empty;
    private BitmapSource? _icon;
    private volatile bool _iconLoaded;

    public bool IsIconLoaded => _iconLoaded;
    public BitmapSource? CachedIcon => _iconLoaded ? _icon : null;

    /// <summary>
    /// Lazily resolves and caches the shell icon on first access (virtualized ListBox only triggers visible rows).
    /// Supports both classic .lnk shortcuts and shell:AppsFolder\&lt;AUMID&gt; Store/UWP apps.
    /// </summary>
    public BitmapSource? Icon => EnsureIconLoaded();

    public BitmapSource? EnsureIconLoaded()
    {
        if (!_iconLoaded)
        {
            BitmapSource? loaded = null;
            if (!string.IsNullOrWhiteSpace(ShortcutPath))
            {
                if (ShortcutPath.StartsWith(@"shell:AppsFolder\", StringComparison.OrdinalIgnoreCase))
                {
                    loaded = NativeStockIconExtractor.GetShellItemIcon(ShortcutPath, 48);
                }
                else if (File.Exists(ShortcutPath))
                {
                    loaded = NativeStockIconExtractor.GetShellItemIcon(ShortcutPath, 48)
                        ?? NativeStockIconExtractor.GetFileIcon(ShortcutPath);
                }
            }
            _icon = loaded;
            _iconLoaded = true;
        }
        return _icon;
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
    public bool IsDirectory { get; set; }
    private BitmapSource? _icon;
    private volatile bool _iconLoaded;

    public bool IsIconLoaded => _iconLoaded;
    public BitmapSource? CachedIcon => _iconLoaded ? _icon : null;

    public BitmapSource? Icon => EnsureIconLoaded();

    public BitmapSource? EnsureIconLoaded()
    {
        if (!_iconLoaded)
        {
            BitmapSource? loaded = null;
            if (IsDirectory)
            {
                loaded = NativeStockIconExtractor.GetStockIcon("folder");
            }
            else
            {
                string lookup = !string.IsNullOrWhiteSpace(TargetPath) && File.Exists(TargetPath)
                    ? TargetPath
                    : ShortcutPath;
                if (!string.IsNullOrWhiteSpace(lookup) && File.Exists(lookup))
                {
                    loaded = NativeStockIconExtractor.GetFileIcon(lookup);
                }
                loaded ??= NativeStockIconExtractor.GetStockIcon("file-generic");
            }
            _icon = loaded;
            _iconLoaded = true;
        }
        return _icon;
    }

    public void UnloadIcon()
    {
        _icon = null;
        _iconLoaded = false;
    }
}

public sealed class StartMenuSearchItem : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Title { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public string TargetPath { get; set; } = string.Empty;
    public string? Arguments { get; set; }
    public string Kind { get; set; } = "App";
    public int Score { get; set; }
    public BitmapSource? CachedIcon { get; set; }
    public StartMenuAppEntry? AppEntry { get; set; }
    public RecentFileEntry? FileEntry { get; set; }

    public bool NeedsAsyncIconLoad =>
        CachedIcon == null &&
        ((AppEntry != null && !AppEntry.IsIconLoaded) || (FileEntry != null && !FileEntry.IsIconLoaded));

    /// <summary>
    /// 100% non-blocking getter: returns cached/stock icons immediately on the UI thread
    /// with zero disk I/O or COM calls while typing. Real shell icons hydrate asynchronously.
    /// </summary>
    public BitmapSource? Icon
    {
        get
        {
            if (CachedIcon != null) return CachedIcon;
            if (AppEntry != null) return AppEntry.CachedIcon ?? NativeStockIconExtractor.GetStockIcon("file-generic");
            if (FileEntry != null) return FileEntry.CachedIcon ?? NativeStockIconExtractor.GetStockIcon(FileEntry.IsDirectory ? "folder" : "file-generic");
            if (Kind == "Setting") return NativeStockIconExtractor.GetStockIcon("settings");
            if (Kind == "Folder") return NativeStockIconExtractor.GetStockIcon("folder");
            if (Kind == "Calculator") return NativeStockIconExtractor.GetStockIcon("control-panel");
            return NativeStockIconExtractor.GetStockIcon("file-generic");
        }
    }

    public bool ResolveIconOnBackgroundThread()
    {
        if (CachedIcon != null) return false;
        if (AppEntry != null && !AppEntry.IsIconLoaded)
        {
            AppEntry.EnsureIconLoaded();
            return true;
        }
        if (FileEntry != null && !FileEntry.IsIconLoaded)
        {
            FileEntry.EnsureIconLoaded();
            return true;
        }
        return false;
    }

    public void NotifyIconUpdated() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon)));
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
/// Fast, zero-idle-cost Start Menu indexer and strict Apps-first search across ALL installed apps
/// (Win32 .lnk shortcuts + UWP/Store apps via shell:AppsFolder), user files &amp; folders,
/// live Windows Search SystemIndex (net472), curated Settings/system tools, and inline arithmetic.
/// </summary>
public static class StartMenuAppCatalog
{
    private const uint SigdnNormalDisplay = 0x00000000;
    private const uint SigdnParentRelativeParsing = 0x80018001;
    private static readonly Guid IidShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
    private static readonly Guid IidEnumShellItems = new("70629033-e363-4a28-a567-0db78006e6d7");
    private static readonly Guid BhidEnumItems = new("94f60519-2850-4924-aa5a-d15e84868039");

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
    private interface IShellItem
    {
        [PreserveSig] int BindToHandler(IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid bhid, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IntPtr ppv);
        [PreserveSig] int GetParent(out IShellItem ppsi);
        [PreserveSig] int GetDisplayName(uint sigdnName, out IntPtr ppszName);
        [PreserveSig] int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        [PreserveSig] int Compare(IShellItem psi, uint hint, out int piOrder);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("70629033-e363-4a28-a567-0db78006e6d7")]
    private interface IEnumShellItems
    {
        [PreserveSig] int Next(uint celt, out IntPtr rgelt, out uint pceltFetched);
        [PreserveSig] int Skip(uint celt);
        [PreserveSig] int Reset();
        [PreserveSig] int Clone(out IEnumShellItems ppenum);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc, ref Guid riid, out IntPtr ppv);

    // Whole words only: "WinRAR help" is not an app, "HelpDesk" is.
    private static readonly System.Text.RegularExpressions.Regex NoiseWords = new(
        @"\b(uninstall|readme|release notes|help|documentation|manuals?|website|license|changelog|visit)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static readonly HashSet<string> SkippedDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", ".git", ".vs", "bin", "obj", "__pycache__", "AppData", "$Recycle.Bin", "System Volume Information"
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
                    // The name Windows shows ("Magnifier"), not the file's ("Magnify"), or tools would be listed twice.
                    string name = (ShownName(lnk) ?? Path.GetFileNameWithoutExtension(lnk)).Trim();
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

        // Augment with ALL Store / UWP / Win32 apps from shell:AppsFolder.
        foreach (var shellApp in ScanShellAppsFolder())
        {
            // Store apps ("Get Help") are real apps whatever they are called.
            if (shellApp.ShortcutPath.IndexOf('!') < 0 && IsNoiseShortcut(shellApp.Name)) continue;
            if (!seen.Add(shellApp.Name)) continue;
            results.Add(shellApp);
        }

        // Games and portable apps often have only a Desktop shortcut.
        foreach (var folder in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory })
        {
            try
            {
                foreach (string lnk in Directory.EnumerateFiles(Environment.GetFolderPath(folder), "*.lnk"))
                {
                    string? target = NativeStockIconExtractor.ResolveShortcutTargetPath(lnk);
                    if (target == null || !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    string name = (ShownName(lnk) ?? Path.GetFileNameWithoutExtension(lnk)).Trim();
                    if (name.Length == 0 || IsNoiseShortcut(name) || !seen.Add(name)) continue;
                    results.Add(new StartMenuAppEntry { Name = name, ShortcutPath = lnk });
                }
            }
            catch { }
        }

        return results.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<StartMenuAppEntry> ScanShellAppsFolder()
    {
        var list = new List<StartMenuAppEntry>();
        IntPtr folderPtr = IntPtr.Zero;
        IntPtr enumPtr = IntPtr.Zero;
        object? folderObj = null;
        object? enumObj = null;
        try
        {
            Guid iidItem = IidShellItem;
            if (SHCreateItemFromParsingName("shell:AppsFolder", IntPtr.Zero, ref iidItem, out folderPtr) != 0 || folderPtr == IntPtr.Zero)
                return list;

            folderObj = Marshal.GetObjectForIUnknown(folderPtr);
            if (folderObj is not IShellItem folderItem) return list;

            if (folderItem.BindToHandler(IntPtr.Zero, BhidEnumItems, IidEnumShellItems, out enumPtr) != 0 || enumPtr == IntPtr.Zero)
                return list;

            enumObj = Marshal.GetObjectForIUnknown(enumPtr);
            if (enumObj is not IEnumShellItems enumItems) return list;

            while (enumItems.Next(1, out IntPtr itemPtr, out uint fetched) == 0 && fetched == 1 && itemPtr != IntPtr.Zero)
            {
                object? childObj = null;
                try
                {
                    childObj = Marshal.GetObjectForIUnknown(itemPtr);
                    if (childObj is IShellItem child)
                    {
                        string? display = GetDisplayName(child, SigdnNormalDisplay);
                        string? parsing = GetDisplayName(child, SigdnParentRelativeParsing);
                        if (!string.IsNullOrWhiteSpace(display) && !string.IsNullOrWhiteSpace(parsing))
                        {
                            list.Add(new StartMenuAppEntry
                            {
                                Name = display!.Trim(),
                                ShortcutPath = @"shell:AppsFolder\" + parsing!.Trim()
                            });
                        }
                    }
                }
                catch { }
                finally
                {
                    if (childObj != null && Marshal.IsComObject(childObj)) Marshal.ReleaseComObject(childObj);
                    Marshal.Release(itemPtr);
                }
            }
        }
        catch { }
        finally
        {
            if (enumObj != null && Marshal.IsComObject(enumObj)) Marshal.ReleaseComObject(enumObj);
            if (enumPtr != IntPtr.Zero) Marshal.Release(enumPtr);
            if (folderObj != null && Marshal.IsComObject(folderObj)) Marshal.ReleaseComObject(folderObj);
            if (folderPtr != IntPtr.Zero) Marshal.Release(folderPtr);
        }
        return list;
    }

    /// <summary>The program behind a shortcut, an app list entry or a plain name; null for Store apps, links and settings.</summary>
    public static string? ProgramPath(string target)
    {
        string path = SystemPrograms.Resolve(target);
        if (path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            path = WindowAppId.LinkTarget(path);
        }
        return SystemPrograms.IsFile(path) ? path : null;
    }

    private static string? ShownName(string path)
    {
        Guid iid = IidShellItem;
        if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out IntPtr ptr) != 0 || ptr == IntPtr.Zero) return null;
        object item = Marshal.GetObjectForIUnknown(ptr);
        try
        {
            string? name = GetDisplayName((IShellItem)item, SigdnNormalDisplay);
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        finally
        {
            Marshal.ReleaseComObject(item);
            Marshal.Release(ptr);
        }
    }

    private static string? GetDisplayName(IShellItem item, uint sigdn)
    {
        IntPtr psz = IntPtr.Zero;
        try
        {
            if (item.GetDisplayName(sigdn, out psz) == 0 && psz != IntPtr.Zero)
            {
                return Marshal.PtrToStringUni(psz);
            }
        }
        catch { }
        finally
        {
            if (psz != IntPtr.Zero) Marshal.FreeCoTaskMem(psz);
        }
        return null;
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
                bool isDir = !string.IsNullOrWhiteSpace(target) && Directory.Exists(target);
                if (!string.IsNullOrWhiteSpace(target) && !File.Exists(target) && !isDir) continue;

                string key = !string.IsNullOrWhiteSpace(target) ? target! : name;
                if (!seen.Add(key)) continue;

                results.Add(new RecentFileEntry
                {
                    Name = name,
                    TargetPath = target ?? fi.FullName,
                    ShortcutPath = fi.FullName,
                    TimeAgo = FormatTimeAgo(now - fi.LastWriteTimeUtc),
                    IsDirectory = isDir
                });
            }
        }
        catch { }
        return results;
    }

    /// <summary>
    /// Fast bounded BFS scan (max depth 3, max 900 items) across Desktop, Documents, Downloads,
    /// Pictures, Music, and Videos, indexing both files and folders while skipping noise directories.
    /// </summary>
    public static List<RecentFileEntry> ScanUserQuickFiles(int maxTotal = 900, int maxDepth = 3)
    {
        var results = new List<RecentFileEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] roots =
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            string.IsNullOrWhiteSpace(user) ? string.Empty : Path.Combine(user, "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)
        };

        var queue = new Queue<(string Dir, int Depth)>();
        foreach (string r in roots)
        {
            if (!string.IsNullOrWhiteSpace(r) && Directory.Exists(r))
            {
                queue.Enqueue((r, 0));
            }
        }

        DateTime now = DateTime.UtcNow;
        while (queue.Count > 0 && results.Count < maxTotal)
        {
            var (currentDir, depth) = queue.Dequeue();
            DirectoryInfo di;
            try { di = new DirectoryInfo(currentDir); }
            catch { continue; }

            try
            {
                foreach (var fi in di.EnumerateFiles("*", SearchOption.TopDirectoryOnly))
                {
                    if (results.Count >= maxTotal) break;
                    if ((fi.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                    if (fi.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!seen.Add(fi.FullName)) continue;

                    results.Add(new RecentFileEntry
                    {
                        Name = fi.Name,
                        TargetPath = fi.FullName,
                        ShortcutPath = fi.FullName,
                        TimeAgo = FormatTimeAgo(now - fi.LastWriteTimeUtc),
                        IsDirectory = false
                    });
                }
            }
            catch { }

            if (depth >= maxDepth) continue;

            try
            {
                foreach (var sub in di.EnumerateDirectories("*", SearchOption.TopDirectoryOnly))
                {
                    if (results.Count >= maxTotal) break;
                    if ((sub.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                    if (SkippedDirs.Contains(sub.Name)) continue;
                    if (!seen.Add(sub.FullName)) continue;

                    results.Add(new RecentFileEntry
                    {
                        Name = sub.Name,
                        TargetPath = sub.FullName,
                        ShortcutPath = sub.FullName,
                        TimeAgo = "Folder",
                        IsDirectory = true
                    });
                    queue.Enqueue((sub.FullName, depth + 1));
                }
            }
            catch { }
        }
        return results;
    }

    /// <summary>
    /// Queries Windows Search SystemIndex directly on net472 to find files anywhere on indexed drives.
    /// Returns an empty list gracefully on non-Framework targets or if the Search service is stopped.
    /// </summary>
    public static List<RecentFileEntry> QueryWindowsSearchIndex(string query, int maxResults = 14)
    {
        var results = new List<RecentFileEntry>();
#if NETFRAMEWORK
        string q = (query ?? string.Empty).Trim();
        if (q.Length < 2) return results;

        // Inside a quoted phrase only these two characters mean anything.
        string safe = q.Replace("\"", string.Empty).Replace("'", "''");
        if (safe.Length < 2) return results;

        try
        {
            using var conn = new System.Data.OleDb.OleDbConnection("Provider=Search.CollatorDSO;Extended Properties='Application=Windows';");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandTimeout = 2;
            // CONTAINS uses the index; LIKE '%...%' reads all of it and gave up before finding rare names.
            cmd.CommandText = $"SELECT TOP {Math.Max(1, Math.Min(30, maxResults))} System.ItemNameDisplay, System.ItemPathDisplay, System.DateModified, System.ItemType FROM SystemIndex WHERE SCOPE='file:' AND CONTAINS(System.ItemNameDisplay, '\"{safe}*\"') ORDER BY System.DateModified DESC";

            DateTime now = DateTime.UtcNow;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using var reader = cmd.ExecuteReader();
            while (reader != null && reader.Read())
            {
                string name = reader.IsDBNull(0) ? string.Empty : Convert.ToString(reader.GetValue(0)) ?? string.Empty;
                string path = reader.IsDBNull(1) ? string.Empty : Convert.ToString(reader.GetValue(1)) ?? string.Empty;
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(path)) continue;
                if (path.IndexOf(@"\AppData\", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (path.IndexOf(@"\$Recycle.Bin\", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (!seen.Add(path)) continue;

                string timeAgo = "File";
                bool isDir = false;
                if (!reader.IsDBNull(3))
                {
                    string itemType = Convert.ToString(reader.GetValue(3)) ?? string.Empty;
                    isDir = string.Equals(itemType, "Directory", StringComparison.OrdinalIgnoreCase);
                }
                if (!reader.IsDBNull(2) && DateTime.TryParse(Convert.ToString(reader.GetValue(2)), out DateTime dt))
                {
                    timeAgo = isDir ? "Folder" : FormatTimeAgo(now - dt.ToUniversalTime());
                }

                results.Add(new RecentFileEntry
                {
                    Name = name,
                    TargetPath = path,
                    ShortcutPath = path,
                    TimeAgo = timeAgo,
                    IsDirectory = isDir
                });
            }
        }
        catch { }
#endif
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
        if (NoiseWords.IsMatch(name)) return true;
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
    /// Fast, strict Apps-first ranked search:
    /// Math calculator -> Apps -> Files &amp; Folders -> Settings &amp; System Tools.
    /// </summary>
    public static List<StartMenuSearchItem> SearchAll(
        string? query,
        string? categoryFilter,
        IReadOnlyList<StartMenuAppEntry> apps,
        IReadOnlyList<RecentFileEntry>? recentFiles = null,
        IReadOnlyList<RecentFileEntry>? userFiles = null,
        int maxResults = 28)
    {
        string q = (query ?? string.Empty).Trim();
        string cat = string.IsNullOrWhiteSpace(categoryFilter) ? "All" : categoryFilter!.Trim();
        bool isAll = cat.Equals("All", StringComparison.OrdinalIgnoreCase);
        bool wantApps = isAll || cat.Equals("Apps", StringComparison.OrdinalIgnoreCase);
        bool wantFiles = isAll || cat.Equals("Files", StringComparison.OrdinalIgnoreCase);
        bool wantSettings = isAll || cat.Equals("Settings", StringComparison.OrdinalIgnoreCase);

        int initCap = maxResults >= 80 ? 96 : Math.Max(8, maxResults + 16);
        var hits = new List<StartMenuSearchItem>(initCap);

        if (!string.IsNullOrEmpty(q) && TryEvaluateMath(q, out string mathResult))
        {
            hits.Add(new StartMenuSearchItem
            {
                Title = mathResult,
                Subtitle = $"{q} = {mathResult} (Enter to copy)",
                TargetPath = "clipboard:" + mathResult,
                Kind = "Calculator",
                Score = 100000
            });
        }

        // Tier 1: Apps (ALWAYS above files and settings in All mode)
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
                    Subtitle = "App",
                    TargetPath = app.ShortcutPath,
                    Kind = "App",
                    Score = score + 5000,
                    AppEntry = app
                });
            }
        }

        // Tier 2: Files & Folders (ALWAYS right after Apps in All mode)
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
                        Subtitle = string.IsNullOrEmpty(f.TimeAgo) ? (f.IsDirectory ? "Folder" : "File") : f.TimeAgo,
                        TargetPath = f.TargetPath,
                        Kind = f.IsDirectory ? "Folder" : "File",
                        Score = score + 2000 + bonus,
                        FileEntry = f
                    });
                }
            }
            AddFiles(recentFiles, 30);
            AddFiles(userFiles, 0);
        }

        // Tier 3: Settings & System Tools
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
                    Subtitle = s.Target.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase) ? "Settings" : "System tool",
                    TargetPath = s.Target,
                    Kind = "Setting",
                    Score = score + 500,
                    CachedIcon = NativeStockIconExtractor.GetStockIcon(s.IconKey)
                });
            }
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
