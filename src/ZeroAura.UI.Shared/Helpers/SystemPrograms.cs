using System.Diagnostics;
using System.IO;

namespace ZeroAura.UI.Shared.Helpers;

/// <summary>Starts programs so that a bare name like "cmd.exe" can never pick up a file from the working directory.</summary>
public static class SystemPrograms
{
    /// <summary>Says why nothing opened. A "no" at the administrator prompt needs no message.</summary>
    public static void ReportLaunchFailure(string target, Exception error)
    {
        if (error is System.ComponentModel.Win32Exception { NativeErrorCode: 1223 }) return;
        System.Windows.MessageBox.Show($"{target} could not be opened.\n\n{error.Message}", "ZERO AURA",
            System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
    }

    public static ProcessStartInfo StartInfo(string target, string? args = null)
    {
        string resolved = Resolve(target);
        var info = new ProcessStartInfo(resolved, args ?? string.Empty) { UseShellExecute = true };
        // Names we cannot resolve (App Paths, PATH) are still looked up by Windows, starting in this folder.
        info.WorkingDirectory = IsBareName(resolved) ? Environment.SystemDirectory : StartFolder(resolved);
        return info;
    }

    /// <summary>A program's own folder, like Explorer does; Windows tools, shortcuts and links start in the user's folder. Never ours.</summary>
    private static string StartFolder(string path)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!IsFile(path) || path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return home;
        string folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? home;
        return IsPartOfWindows(folder) || folder.EndsWith(@"\Microsoft\WindowsApps", StringComparison.OrdinalIgnoreCase) ? home : folder;
    }

    /// <summary>Links like "ms-settings:" are not paths; asking Windows about them logs an error on .NET Framework.</summary>
    public static bool IsFile(string path) => Path.GetInvalidPathChars().All(c => path.IndexOf(c) < 0) && Path.IsPathRooted(path) && File.Exists(path);

    public static bool IsPartOfWindows(string path) =>
        path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase);

    public static string Resolve(string target)
    {
        if (!IsBareName(target)) return target;

        string name = target.Trim(' ', '"');
        if (name.Equals("wt.exe", StringComparison.OrdinalIgnoreCase))
        {
            // Windows Terminal is a Store app alias, not a System32 program.
            string alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "wt.exe");
            return File.Exists(alias) ? alias : target;
        }

        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach (string dir in new[] { Environment.SystemDirectory, windows, Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0") })
        {
            foreach (string ext in new[] { string.Empty, ".exe" })
            {
                string full = Path.Combine(dir, name + ext);
                if (File.Exists(full)) return full;
            }
        }
        return target;
    }

    private static bool IsBareName(string target) => target.IndexOfAny(new[] { '\\', '/', ':' }) < 0;
}
