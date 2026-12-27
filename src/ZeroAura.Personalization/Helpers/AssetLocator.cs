using System.Media;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace ZeroAura.Personalization.Helpers;

public static class AssetLocator
{
    private const uint WmSetIcon = 0x0080;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint ExtractIconExW(
        string lpszFile,
        int nIconIndex,
        [Out] IntPtr[] phiconLarge,
        [Out] IntPtr[] phiconSmall,
        uint nIcons);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public static string FindAssetsRoot()
    {
        string baseDir = AppDomain.CurrentDomain.BaseDirectory;
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string[] directCandidates =
        {
            Path.Combine(baseDir, "assets"),
            string.IsNullOrWhiteSpace(localAppData) ? string.Empty : Path.Combine(localAppData, "ZeroAura", "assets"),
            string.IsNullOrWhiteSpace(programFiles) ? string.Empty : Path.Combine(programFiles, "Zero Aura", "assets")
        };

        foreach (string c in directCandidates)
        {
            if (!string.IsNullOrWhiteSpace(c) && IsValidAssetsRoot(c))
            {
                return c;
            }
        }

        // Walk up parent folders for development builds
        var dir = new DirectoryInfo(baseDir);
        for (int i = 0; i < 8 && dir != null; i++)
        {
            string candidate = Path.Combine(dir.FullName, "assets");
            if (IsValidAssetsRoot(candidate))
            {
                return candidate;
            }
            dir = dir.Parent;
        }

        return Path.Combine(baseDir, "assets");
    }

    private static bool IsValidAssetsRoot(string path)
    {
        return Directory.Exists(path) && File.Exists(Path.Combine(path, "wallpapers", "wallpapers.json"));
    }

    /// <summary>
    /// Decodes a multi-resolution .ico file using IconBitmapDecoder and selects the crisp frame
    /// closest to preferredSize (never upscaling Frame 0 16x16 like BitmapImage does).
    /// </summary>
    public static BitmapSource? LoadIconBitmap(string? icoPath, int preferredSize = 64)
    {
        if (string.IsNullOrWhiteSpace(icoPath) || !File.Exists(icoPath))
        {
            return null;
        }

        try
        {
            using var fs = new FileStream(icoPath!, FileMode.Open, FileAccess.Read, FileShare.Read);
            var decoder = new IconBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0)
            {
                return null;
            }

            BitmapFrame? best = decoder.Frames
                .Where(f => f.PixelWidth >= preferredSize)
                .OrderBy(f => f.PixelWidth)
                .FirstOrDefault()
                ?? decoder.Frames.OrderByDescending(f => f.PixelWidth).First();

            best.Freeze();
            return best;
        }
        catch
        {
            return LoadBitmap(icoPath, preferredSize);
        }
    }

    public static BitmapImage? LoadBitmap(string? path, int decodePixelWidth = 0)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(path!, UriKind.Absolute);
            if (decodePixelWidth > 0)
            {
                bmp.DecodePixelWidth = decodePixelWidth;
            }
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public static BitmapImage? LoadBitmapFromBytes(byte[]? bytes, int decodePixelWidth = 0)
    {
        if (bytes == null || bytes.Length == 0)
        {
            return null;
        }

        try
        {
            using var ms = new MemoryStream(bytes, writable: false);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.StreamSource = ms;
            if (decodePixelWidth > 0)
            {
                bmp.DecodePixelWidth = decodePixelWidth;
            }
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public static void PlaySoundWav(string? wavPath)
    {
        if (string.IsNullOrWhiteSpace(wavPath) || !File.Exists(wavPath))
        {
            return;
        }

        try
        {
            using var player = new SoundPlayer(wavPath);
            player.Play();
        }
        catch
        {
            // Non-fatal audio preview failure
        }
    }

    public static void BindWindowIcon(Window window)
    {
        IntPtr hLarge = IntPtr.Zero;
        IntPtr hSmall = IntPtr.Zero;

        window.SourceInitialized += (_, _) =>
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd == IntPtr.Zero) return;

                string exePath = System.Reflection.Assembly.GetExecutingAssembly().Location;
                if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) return;

                var large = new IntPtr[1];
                var small = new IntPtr[1];
                uint count = ExtractIconExW(exePath, 0, large, small, 1);
                if (count > 0 && count != uint.MaxValue)
                {
                    if (large[0] != IntPtr.Zero)
                    {
                        hLarge = large[0];
                        SendMessageW(hwnd, WmSetIcon, new IntPtr(1), hLarge);
                    }
                    if (small[0] != IntPtr.Zero)
                    {
                        hSmall = small[0];
                        SendMessageW(hwnd, WmSetIcon, IntPtr.Zero, hSmall);
                    }
                }
            }
            catch
            {
                // Non-fatal
            }
        };

        window.Closed += (_, _) =>
        {
            if (hLarge != IntPtr.Zero)
            {
                DestroyIcon(hLarge);
                hLarge = IntPtr.Zero;
            }
            if (hSmall != IntPtr.Zero)
            {
                DestroyIcon(hSmall);
                hSmall = IntPtr.Zero;
            }
        };
    }
}
