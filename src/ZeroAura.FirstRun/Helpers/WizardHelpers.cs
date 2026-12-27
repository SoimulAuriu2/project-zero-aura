using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ZeroAura.Core.Design;
using ZeroAura.Core.Models;
using ZeroAura.ThemeEngine.Models;
using ZeroAura.ThemeEngine.Services;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.FirstRun.Helpers;

public static class WizardAssets
{
    public static string FindAssetsRoot()
    {
        string baseDir = AppDomain.CurrentDomain.BaseDirectory;
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string[] direct =
        {
            Path.Combine(baseDir, "assets"),
            string.IsNullOrWhiteSpace(localAppData) ? string.Empty : Path.Combine(localAppData, "ZeroAura", "assets"),
            string.IsNullOrWhiteSpace(programFiles) ? string.Empty : Path.Combine(programFiles, "Zero Aura", "assets")
        };
        foreach (string c in direct)
        {
            if (!string.IsNullOrWhiteSpace(c) && Directory.Exists(c) && File.Exists(Path.Combine(c, "wallpapers", "wallpapers.json"))) return c;
        }
        var dir = new DirectoryInfo(baseDir);
        for (int i = 0; i < 8 && dir != null; i++)
        {
            string c = Path.Combine(dir.FullName, "assets");
            if (Directory.Exists(c) && File.Exists(Path.Combine(c, "wallpapers", "wallpapers.json"))) return c;
            dir = dir.Parent;
        }
        return Path.Combine(baseDir, "assets");
    }

    public static BitmapImage? LoadBitmap(string? path, int decodeWidth = 0)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(path!, UriKind.Absolute);
            if (decodeWidth > 0) bmp.DecodePixelWidth = decodeWidth;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    public static BitmapSource? LoadIconBitmap(string? icoPath, int preferredSize = 64)
    {
        if (string.IsNullOrWhiteSpace(icoPath) || !File.Exists(icoPath)) return null;
        try
        {
            using var fs = new FileStream(icoPath!, FileMode.Open, FileAccess.Read, FileShare.Read);
            var decoder = new IconBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0) return null;
            BitmapFrame best = decoder.Frames
                .Where(f => f.PixelWidth >= preferredSize)
                .OrderBy(f => f.PixelWidth)
                .FirstOrDefault()
                ?? decoder.Frames.OrderByDescending(f => f.PixelWidth).First();
            best.Freeze();
            return best;
        }
        catch { return LoadBitmap(icoPath, preferredSize); }
    }
}

public sealed class StepVisConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is int idx && parameter is string s && int.TryParse(s, out int expected) && idx == expected
            ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class BoolVisConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool flag = value is bool b && b;
        if (parameter is string s && s == "Invert") flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class EnumEqConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value != null && parameter != null && string.Equals(value.ToString(), parameter.ToString(), StringComparison.OrdinalIgnoreCase);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is bool b && b && parameter != null && targetType.IsEnum
            ? Enum.Parse(targetType, parameter.ToString()!, ignoreCase: true)
            : Binding.DoNothing;
}
