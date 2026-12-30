using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace ZeroAura.UI.Shared.Helpers;

/// <summary>
/// Extracts authentic Windows 11 Fluent stock icons directly from imageres.dll / shell32.dll
/// (bypassing HKLM Shell Icons overrides) so both Personalization Center and First-Run Setup
/// accurately display genuine Windows icons for 'Windows' and 'Mixed' modes.
/// </summary>
public static class NativeStockIconExtractor
{
    private const uint ShgfiIcon = 0x000000100;
    private const uint ShgfiLargeIcon = 0x000000000;
    private const uint ShgfiUseFileAttributes = 0x000000010;
    private const uint FileAttributeNormal = 0x00000080;
    private const int ExtractSize = 64;
    private const uint SigdnNormalDisplay = 0x00000000;
    private const int SiigbfBiggerSizeOk = 0x00000001;
    private const int SiigbfIconOnly = 0x00000004;
    private const uint StgmRead = 0x00000000;

    private static readonly Guid IidShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
    private static readonly Guid IidShellItemImageFactory = new("bcc18b79-ba16-442f-80c4-8a59c30c463b");
    private static readonly Guid ClsidShellLink = new("00021401-0000-0000-C000-000000000046");

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public int Width;
        public int Height;
        public NativeSize(int width, int height) { Width = width; Height = height; }
    }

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
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(NativeSize size, int flags, out IntPtr phbm);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        [PreserveSig] int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
        [PreserveSig] int GetIDList(out IntPtr ppidl);
        [PreserveSig] int SetIDList(IntPtr pidl);
        [PreserveSig] int GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        [PreserveSig] int SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        [PreserveSig] int GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        [PreserveSig] int SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        [PreserveSig] int GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        [PreserveSig] int SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        [PreserveSig] int GetHotkey(out short pwHotkey);
        [PreserveSig] int SetHotkey(short wHotkey);
        [PreserveSig] int GetShowCmd(out int piShowCmd);
        [PreserveSig] int SetShowCmd(int iShowCmd);
        [PreserveSig] int GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        [PreserveSig] int SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        [PreserveSig] int SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        [PreserveSig] int Resolve(IntPtr hwnd, uint fFlags);
        [PreserveSig] int SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        [PreserveSig] int GetClassID(out Guid pClassID);
        [PreserveSig] int IsDirty();
        [PreserveSig] int Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        [PreserveSig] int Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        [PreserveSig] int SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        [PreserveSig] int GetCurFile([Out, MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShStockIconInfo
    {
        public uint cbSize;
        public IntPtr hIcon;
        public int iSysImageIndex;
        public int iIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szPath;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint PrivateExtractIconsW(
        string szFileName, int nIconIndex, int cxIcon, int cyIcon,
        [Out] IntPtr[] phicon, [Out] uint[] piconid, uint nIcons, uint flags);

    [DllImport("shell32.dll", SetLastError = false)]
    private static extern int SHGetStockIconInfo(uint siid, uint uFlags, ref ShStockIconInfo psii);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfoW(
        string pszPath, uint dwFileAttributes, ref ShFileInfo psfi, uint cbFileInfo, uint uFlags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
        IntPtr pbc,
        ref Guid riid,
        out IntPtr ppv);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private sealed class StockSpec
    {
        public string Dll { get; }
        public int ResourceId { get; }
        public uint FallbackSiid { get; }
        public string? ExtFallback { get; }

        public StockSpec(string dll, int resourceId, uint fallbackSiid, string? extFallback = null)
        {
            Dll = dll;
            ResourceId = resourceId;
            FallbackSiid = fallbackSiid;
            ExtFallback = extFallback;
        }
    }

    private static readonly Dictionary<string, StockSpec> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["this-pc"] = new("imageres.dll", -109, 94),
        ["user-folder"] = new("imageres.dll", -123, 108),
        ["network"] = new("imageres.dll", -25, 17),
        ["recycle-empty"] = new("imageres.dll", -55, 31),
        ["recycle-full"] = new("imageres.dll", -54, 32),
        ["control-panel"] = new("imageres.dll", -27, 21),
        ["settings"] = new("shell32.dll", -16826, 106),
        ["home"] = new("shell32.dll", -51380, 179),
        ["gallery"] = new("imageres.dll", -132, 72),
        ["explorer"] = new("imageres.dll", -5325, 3),
        ["printer"] = new("imageres.dll", -51, 16),
        ["shortcut-overlay"] = new("imageres.dll", -163, 29),
        ["uac-shield"] = new("imageres.dll", -78, 77),

        ["folder"] = new("imageres.dll", -3, 3),
        ["folder-open"] = new("imageres.dll", -4, 4),
        ["folder-desktop"] = new("imageres.dll", -183, 34),
        ["folder-documents"] = new("imageres.dll", -112, 3),
        ["folder-downloads"] = new("imageres.dll", -184, 3),
        ["folder-pictures"] = new("imageres.dll", -113, 3),
        ["folder-music"] = new("imageres.dll", -108, 3),
        ["folder-videos"] = new("imageres.dll", -189, 3),
        ["folder-favorites"] = new("imageres.dll", -115, 179),

        ["drive-os"] = new("imageres.dll", -36, 107),
        ["drive-fixed"] = new("imageres.dll", -32, 8),
        ["drive-usb"] = new("imageres.dll", -35, 7),
        ["drive-network"] = new("imageres.dll", -33, 9),

        ["file-generic"] = new("imageres.dll", -2, 0),
        ["file-text"] = new("imageres.dll", -102, 1, ".txt"),
        ["file-code"] = new("imageres.dll", -69, 2, ".cs"),
        ["file-image"] = new("imageres.dll", -72, 72, ".png"),
        ["file-audio"] = new("imageres.dll", -133, 71, ".mp3"),
        ["file-video"] = new("imageres.dll", -134, 73, ".mp4"),
        ["file-archive"] = new("imageres.dll", -174, 105, ".zip"),
        ["file-pdf"] = new("imageres.dll", -19, 1, ".pdf")
    };

    private static readonly Dictionary<string, BitmapSource?> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object CacheLock = new();

    /// <summary>
    /// Removes dynamic per-file/per-app extracted icon bitmaps while keeping the tiny reusable stock icons.
    /// </summary>
    public static void ClearDynamicIconCache()
    {
        lock (CacheLock)
        {
            var toRemove = Cache.Keys
                .Where(k => k.StartsWith("FILE:", StringComparison.Ordinal) || k.StartsWith("SHELL:", StringComparison.Ordinal))
                .ToList();
            foreach (string key in toRemove)
            {
                Cache.Remove(key);
            }
        }
    }

    public static BitmapSource? GetStockIcon(string iconKey)
    {
        if (string.IsNullOrWhiteSpace(iconKey)) return null;

        lock (CacheLock)
        {
            if (Cache.TryGetValue(iconKey, out var cached)) return cached;
        }

        BitmapSource? extracted = null;
        if (Map.TryGetValue(iconKey, out var spec))
        {
            string dllPath = Path.Combine(Environment.SystemDirectory, spec.Dll);
            if (File.Exists(dllPath)) extracted = TryExtractDllIcon(dllPath, spec.ResourceId);

            if (extracted == null && spec.Dll != "imageres.dll")
            {
                string imgPath = Path.Combine(Environment.SystemDirectory, "imageres.dll");
                if (File.Exists(imgPath)) extracted = TryExtractDllIcon(imgPath, spec.ResourceId);
            }

            if (extracted == null && !string.IsNullOrWhiteSpace(spec.ExtFallback))
            {
                extracted = TryGetExtensionIcon(spec.ExtFallback!);
            }

            extracted ??= TryGetStockIconFallback(spec.FallbackSiid);
        }
        else
        {
            extracted = TryGetStockIconFallback(0);
        }

        lock (CacheLock) { Cache[iconKey] = extracted; }
        return extracted;
    }

    public static BitmapSource? GetFileIcon(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return null;
        string cacheKey = "FILE:" + filePath;
        lock (CacheLock)
        {
            if (Cache.TryGetValue(cacheKey, out var cached)) return cached;
        }

        BitmapSource? extracted = null;
        try
        {
            string expanded = Environment.ExpandEnvironmentVariables(filePath);
            if (File.Exists(expanded))
            {
                var shfi = new ShFileInfo();
                IntPtr res = SHGetFileInfoW(expanded, 0, ref shfi, (uint)Marshal.SizeOf<ShFileInfo>(), ShgfiIcon | ShgfiLargeIcon);
                if (res != IntPtr.Zero && shfi.hIcon != IntPtr.Zero)
                {
                    extracted = CreateFrozenBitmap(shfi.hIcon);
                }
            }
        }
        catch { }

        if (extracted != null) lock (CacheLock) { Cache[cacheKey] = extracted; }
        return extracted;
    }

    /// <summary>
    /// Extracts a crisp alpha icon via IShellItemImageFactory for .lnk shortcuts, .exe files,
    /// or shell:AppsFolder\&lt;AUMID&gt; Store/UWP apps. Falls back to GetFileIcon for regular files.
    /// </summary>
    public static BitmapSource? GetShellItemIcon(string parsingName, int size = 64)
    {
        if (string.IsNullOrWhiteSpace(parsingName)) return null;
        string expanded = Environment.ExpandEnvironmentVariables(parsingName.Trim());
        string cacheKey = $"SHELL:{size}:{expanded}";
        lock (CacheLock)
        {
            if (Cache.TryGetValue(cacheKey, out var cached)) return cached;
        }

        BitmapSource? extracted = null;
        IntPtr ppv = IntPtr.Zero;
        IntPtr hbm = IntPtr.Zero;
        object? comObj = null;
        try
        {
            Guid iid = IidShellItemImageFactory;
            int hr = SHCreateItemFromParsingName(expanded, IntPtr.Zero, ref iid, out ppv);
            if (hr == 0 && ppv != IntPtr.Zero)
            {
                comObj = Marshal.GetObjectForIUnknown(ppv);
                if (comObj is IShellItemImageFactory factory)
                {
                    int ihr = factory.GetImage(new NativeSize(size, size), SiigbfIconOnly | SiigbfBiggerSizeOk, out hbm);
                    if (ihr == 0 && hbm != IntPtr.Zero)
                    {
                        var bmp = Imaging.CreateBitmapSourceFromHBitmap(hbm, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        if (bmp.CanFreeze) bmp.Freeze();
                        extracted = bmp;
                    }
                }
            }
        }
        catch { }
        finally
        {
            if (hbm != IntPtr.Zero) DeleteObject(hbm);
            if (comObj != null && Marshal.IsComObject(comObj)) Marshal.ReleaseComObject(comObj);
            if (ppv != IntPtr.Zero) Marshal.Release(ppv);
        }

        if (extracted == null && File.Exists(expanded))
        {
            extracted = GetFileIcon(expanded);
        }

        if (extracted != null) lock (CacheLock) { Cache[cacheKey] = extracted; }
        return extracted;
    }

    /// <summary>
    /// Resolves the friendly display name for a shell parsing name such as shell:AppsFolder\&lt;AUMID&gt;.
    /// </summary>
    public static string? GetShellItemDisplayName(string parsingName)
    {
        if (string.IsNullOrWhiteSpace(parsingName)) return null;
        IntPtr ppv = IntPtr.Zero;
        IntPtr pszName = IntPtr.Zero;
        object? comObj = null;
        try
        {
            Guid iid = IidShellItem;
            int hr = SHCreateItemFromParsingName(parsingName.Trim(), IntPtr.Zero, ref iid, out ppv);
            if (hr == 0 && ppv != IntPtr.Zero)
            {
                comObj = Marshal.GetObjectForIUnknown(ppv);
                if (comObj is IShellItem item && item.GetDisplayName(SigdnNormalDisplay, out pszName) == 0 && pszName != IntPtr.Zero)
                {
                    string? name = Marshal.PtrToStringUni(pszName);
                    return string.IsNullOrWhiteSpace(name) ? null : name!.Trim();
                }
            }
        }
        catch { }
        finally
        {
            if (pszName != IntPtr.Zero) Marshal.FreeCoTaskMem(pszName);
            if (comObj != null && Marshal.IsComObject(comObj)) Marshal.ReleaseComObject(comObj);
            if (ppv != IntPtr.Zero) Marshal.Release(ppv);
        }
        return null;
    }

    /// <summary>
    /// Resolves the target executable path of a Windows .lnk shortcut file (null for virtual/PIDL links).
    /// </summary>
    public static string? ResolveShortcutTargetPath(string lnkPath)
    {
        if (string.IsNullOrWhiteSpace(lnkPath) || !File.Exists(lnkPath)) return null;
        object? linkObj = null;
        try
        {
            Type? shellLinkType = Type.GetTypeFromCLSID(ClsidShellLink, throwOnError: false);
            if (shellLinkType == null) return null;
            linkObj = Activator.CreateInstance(shellLinkType);
            if (linkObj is IPersistFile pf && linkObj is IShellLinkW sl)
            {
                if (pf.Load(lnkPath, StgmRead) == 0)
                {
                    var sb = new StringBuilder(520);
                    if (sl.GetPath(sb, sb.Capacity, IntPtr.Zero, 0) == 0)
                    {
                        string path = sb.ToString().Trim();
                        return string.IsNullOrEmpty(path) ? null : path;
                    }
                }
            }
        }
        catch { }
        finally
        {
            if (linkObj != null && Marshal.IsComObject(linkObj)) Marshal.ReleaseComObject(linkObj);
        }
        return null;
    }

    private static BitmapSource? TryExtractDllIcon(string dllPath, int resourceId)
    {
        var hIcons = new IntPtr[1];
        var iconIds = new uint[1];
        uint count;
        try { count = PrivateExtractIconsW(dllPath, resourceId, ExtractSize, ExtractSize, hIcons, iconIds, 1, 0); }
        catch { return null; }

        if (count == 0 || count == uint.MaxValue || hIcons[0] == IntPtr.Zero) return null;
        return CreateFrozenBitmap(hIcons[0]);
    }

    private static BitmapSource? TryGetStockIconFallback(uint siid)
    {
        try
        {
            var info = new ShStockIconInfo { cbSize = (uint)Marshal.SizeOf<ShStockIconInfo>() };
            if (SHGetStockIconInfo(siid, ShgfiIcon | ShgfiLargeIcon, ref info) != 0 || info.hIcon == IntPtr.Zero) return null;
            return CreateFrozenBitmap(info.hIcon);
        }
        catch { return null; }
    }

    private static BitmapSource? TryGetExtensionIcon(string extension)
    {
        try
        {
            var shfi = new ShFileInfo();
            IntPtr res = SHGetFileInfoW("file" + extension, FileAttributeNormal, ref shfi, (uint)Marshal.SizeOf<ShFileInfo>(), ShgfiIcon | ShgfiLargeIcon | ShgfiUseFileAttributes);
            if (res == IntPtr.Zero || shfi.hIcon == IntPtr.Zero) return null;
            return CreateFrozenBitmap(shfi.hIcon);
        }
        catch { return null; }
    }

    private static BitmapSource? CreateFrozenBitmap(IntPtr hIcon)
    {
        try
        {
            var bmp = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            if (bmp.CanFreeze) bmp.Freeze();
            return bmp;
        }
        catch { return null; }
        finally { DestroyIcon(hIcon); }
    }
}
