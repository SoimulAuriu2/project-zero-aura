using System.Runtime.InteropServices;
using System.Text;

namespace ZeroAura.UI.Shared.Helpers;

/// <summary>Reads the AppUserModelID Windows uses to tell taskbar apps apart. Classic Store apps all run in one host exe.</summary>
public static class WindowAppId
{
    private const uint ProcessQueryLimitedInfo = 0x1000;
    private const ushort VtLpwstr = 31;

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { public Guid FormatId; public int PropertyId; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant { public ushort Type; public ushort R1, R2, R3; public IntPtr Value; public IntPtr Value2; }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid iid, out IPropertyStore? store);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr bindContext, uint flags, ref Guid iid, out IPropertyStore? store);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);

    [DllImport("kernel32.dll")]
    private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetApplicationUserModelId(IntPtr process, ref uint length, StringBuilder id);

    /// <summary>Packaged (Store) IDs look like "Package_publisher!App".</summary>
    public static bool IsPackaged(string appId) => appId.IndexOf('!') > 0;

    /// <summary>The window's own ID, else its process's package ID, else empty.</summary>
    public static string Get(IntPtr hwnd, uint pid)
    {
        try
        {
            string id = GetFromWindow(hwnd);
            return id.Length > 0 ? id : GetFromProcess(pid);
        }
        catch { return string.Empty; }
    }

    private static string GetFromWindow(IntPtr hwnd)
    {
        var iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0 || store == null) return string.Empty;
        return ReadText(store, new PropertyKey { FormatId = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), PropertyId = 5 });
    }

    /// <summary>What a shortcut or an app list entry starts (System.Link.TargetParsingPath), else empty.</summary>
    public static string LinkTarget(string path)
    {
        var iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, 0, ref iid, out var store) != 0 || store == null) return string.Empty;
        return ReadText(store, new PropertyKey { FormatId = new Guid("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), PropertyId = 2 });
    }

    private static string ReadText(IPropertyStore store, PropertyKey key)
    {
        try
        {
            if (store.GetValue(ref key, out PropVariant value) != 0) return string.Empty;
            try { return value.Type == VtLpwstr ? Marshal.PtrToStringUni(value.Value) ?? string.Empty : string.Empty; }
            finally { PropVariantClear(ref value); }
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    private static string GetFromProcess(uint pid)
    {
        IntPtr process = OpenProcess(ProcessQueryLimitedInfo, false, pid);
        if (process == IntPtr.Zero) return string.Empty;
        try
        {
            uint length = 256;
            var id = new StringBuilder((int)length);
            return GetApplicationUserModelId(process, ref length, id) == 0 ? id.ToString() : string.Empty;
        }
        finally { CloseHandle(process); }
    }
}
