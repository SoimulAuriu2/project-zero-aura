using System.Diagnostics;
using System.IO;

namespace ZeroAura.UI.Shared.Helpers;

/// <summary>Starts programs so that a bare name like "cmd.exe" can never pick up a file from the working directory.</summary>
public static class SystemPrograms
{
    public static ProcessStartInfo StartInfo(string target, string? args = null)
    {
        string resolved = Resolve(target);
        var info = new ProcessStartInfo(resolved, args ?? string.Empty) { UseShellExecute = true };
        // Names we cannot resolve (App Paths, PATH) are still looked up by Windows, starting in this folder.
        if (IsBareName(resolved)) info.WorkingDirectory = Environment.SystemDirectory;
        return info;
    }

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
