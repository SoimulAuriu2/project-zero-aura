using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using ZeroAura.Core.Models;
using ZeroAura.Core.Serialization;

namespace ZeroAura.ThemeEngine.Services;

public sealed class PresetEntry
{
    public PresetEntry(AuraPresetManifest manifest, string archivePath, byte[]? previewBytes)
    {
        Manifest = manifest;
        ArchivePath = archivePath;
        PreviewBytes = previewBytes;
    }

    public AuraPresetManifest Manifest { get; }
    public string ArchivePath { get; }
    public byte[]? PreviewBytes { get; }
}

/// <summary>
/// Manages portable .aurapreset ZIP bundles for Personal and Community presets.
/// Enforces strict zip-slip validation, extension allowlisting, and max archive size limits
/// so presets shared between users never carry executable scripts or escape target directories.
/// </summary>
public sealed class PresetService
{
    public const string PresetExtension = ".aurapreset";
    public const long MaxArchiveBytes = 64L * 1024L * 1024L;
    public const long MaxSingleEntryBytes = 32L * 1024L * 1024L;
    private const int MaxSharedPins = 20; // Keeps the whole approval list visible on screen.

    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".json", ".png", ".jpg", ".jpeg", ".bmp", ".ico", ".cur", ".wav"
    };

    private static readonly Regex SafeIdRegex = new(@"^[a-z0-9][a-z0-9\-_]{0,63}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly AuraPaths _paths;
    private readonly string _communityPresetsDir;

    public PresetService(AuraPaths paths, string assetsRoot)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _communityPresetsDir = Path.Combine(assetsRoot ?? string.Empty, "presets", "community");
    }

    public string PersonalPresetsDir => _paths.PersonalPresetsDir;
    public string CommunityPresetsDir => _communityPresetsDir;

    public IReadOnlyList<PresetEntry> LoadPersonalPresets() => LoadFromDirectory(_paths.PersonalPresetsDir, "Personal");

    public IReadOnlyList<PresetEntry> LoadCommunityPresets() => LoadFromDirectory(_communityPresetsDir, "Community");

    public PresetEntry SavePersonalPreset(
        AuraPresetManifest manifest,
        string? wallpaperSourcePath = null,
        string? previewSourcePath = null)
    {
        if (manifest == null) throw new ArgumentNullException(nameof(manifest));
        if (string.IsNullOrWhiteSpace(manifest.Name)) throw new ArgumentException("Preset name is required.", nameof(manifest));

        manifest.Id = SanitizeId(string.IsNullOrWhiteSpace(manifest.Id) ? manifest.Name : manifest.Id);
        manifest.Source = "Personal";
        if (string.IsNullOrWhiteSpace(manifest.CreatedUtc))
        {
            manifest.CreatedUtc = DateTimeOffset.UtcNow.ToString("O");
        }

        Directory.CreateDirectory(_paths.PersonalPresetsDir);
        string archivePath = Path.Combine(_paths.PersonalPresetsDir, manifest.Id + PresetExtension);

        if (!string.IsNullOrWhiteSpace(wallpaperSourcePath) && File.Exists(wallpaperSourcePath))
        {
            string ext = Path.GetExtension(wallpaperSourcePath);
            if (!AllowedExtensions.Contains(ext)) ext = ".png";
            manifest.EmbeddedWallpaperFile = "assets/wallpaper" + ext.ToLowerInvariant();
        }

        if (!string.IsNullOrWhiteSpace(manifest.EmbeddedWallpaperFile) && new FileInfo(wallpaperSourcePath!).Length > MaxSingleEntryBytes)
        {
            throw new InvalidDataException($"The wallpaper is larger than {MaxSingleEntryBytes / (1024 * 1024)} MB, too big to share.");
        }

        if (File.Exists(archivePath)) File.Delete(archivePath);

        using (var fs = new FileStream(archivePath, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            var jsonEntry = zip.CreateEntry("preset.json", CompressionLevel.Optimal);
            using (var sw = new StreamWriter(jsonEntry.Open(), new UTF8Encoding(false)))
            {
                sw.Write(AuraJson.Serialize(manifest));
            }

            if (!string.IsNullOrWhiteSpace(wallpaperSourcePath) && File.Exists(wallpaperSourcePath) && !string.IsNullOrWhiteSpace(manifest.EmbeddedWallpaperFile))
            {
                zip.CreateEntryFromFile(wallpaperSourcePath!, manifest.EmbeddedWallpaperFile, CompressionLevel.Fastest);
            }

            string? previewPick = !string.IsNullOrWhiteSpace(previewSourcePath) && File.Exists(previewSourcePath)
                ? previewSourcePath
                : (!string.IsNullOrWhiteSpace(wallpaperSourcePath) && File.Exists(wallpaperSourcePath) ? wallpaperSourcePath : null);
            if (previewPick != null)
            {
                zip.CreateEntryFromFile(previewPick, "preview.png", CompressionLevel.Fastest);
            }
        }

        return ReadPresetArchive(archivePath, "Personal")
            ?? throw new InvalidOperationException("Failed to verify saved preset archive.");
    }

    public void ExportPreset(string presetArchivePath, string destinationPath)
    {
        if (!File.Exists(presetArchivePath)) throw new FileNotFoundException("Preset archive not found.", presetArchivePath);
        string? dir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.Copy(presetArchivePath, destinationPath, overwrite: true);
    }

    /// <summary>
    /// Shared presets come from other people, so a pin may only open a local app: no arguments, no network
    /// paths, and no links other than Windows Settings pages and installed Store apps.
    /// </summary>
    public static bool IsSafeSharedPin(AuraDockAppItem? pin)
    {
        if (pin == null || !string.IsNullOrWhiteSpace(pin.Arguments)) return false;
        string target = Environment.ExpandEnvironmentVariables(pin.TargetPath ?? string.Empty).Trim(' ', '\t', '"').Replace('/', '\\');
        if (target.Length == 0 || target.Length > 260 || target.Any(char.IsControl) || target.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        if (target.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith(@"shell:AppsFolder\", StringComparison.OrdinalIgnoreCase)) return true;

        int colon = target.IndexOf(':');
        if (colon < 0) return true;
        if (colon != 1 || !char.IsLetter(target[0])) return false;
        try { return new DriveInfo(target.Substring(0, 1)).DriveType != DriveType.Network; }
        catch { return false; }
    }

    /// <param name="approvePins">
    /// Receives the safe pins and the number of blocked ones; returns true to keep the safe pins.
    /// Without it, no pins are imported.
    /// </param>
    public PresetEntry ImportPreset(string sourceZipPath, Func<IReadOnlyList<AuraDockAppItem>, int, bool>? approvePins = null)
    {
        if (string.IsNullOrWhiteSpace(sourceZipPath) || !File.Exists(sourceZipPath))
        {
            throw new FileNotFoundException("Preset file not found.", sourceZipPath);
        }

        var fi = new FileInfo(sourceZipPath);
        if (fi.Length > MaxArchiveBytes)
        {
            throw new InvalidDataException($"Preset archive exceeds the {MaxArchiveBytes / (1024 * 1024)} MB safety limit.");
        }

        AuraPresetManifest manifest = ValidateArchiveAndReadManifest(sourceZipPath);
        manifest.Id = SanitizeId(string.IsNullOrWhiteSpace(manifest.Id) ? manifest.Name : manifest.Id);
        manifest.Source = "Personal";
        // Never replace a preset that is already there: the newcomer gets a number.
        string firstId = manifest.Id, firstName = manifest.Name;
        for (int n = 2; File.Exists(Path.Combine(_paths.PersonalPresetsDir, manifest.Id + PresetExtension)); n++)
        {
            manifest.Id = $"{firstId}-{n}";
            manifest.Name = $"{firstName} ({n})";
        }

        if (manifest.Taskbar?.PinnedApps is { Count: > 0 } pins)
        {
            var safePins = pins.Where(IsSafeSharedPin).Take(MaxSharedPins).ToList();
            bool approved = approvePins?.Invoke(safePins, pins.Count - safePins.Count) == true;
            manifest.Taskbar.PinnedApps = approved ? safePins : new List<AuraDockAppItem>();
        }

        Directory.CreateDirectory(_paths.PersonalPresetsDir);
        string destPath = Path.Combine(_paths.PersonalPresetsDir, manifest.Id + PresetExtension);

        // Rewrite into Personal directory with Source = "Personal"
        string tempPath = destPath + ".tmp";
        if (File.Exists(tempPath)) File.Delete(tempPath);

        using (var srcFs = new FileStream(sourceZipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var srcZip = new ZipArchive(srcFs, ZipArchiveMode.Read))
        using (var dstFs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var dstZip = new ZipArchive(dstFs, ZipArchiveMode.Create))
        {
            foreach (var entry in srcZip.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                string normalized = entry.FullName.Replace('\\', '/');
                if (string.Equals(normalized, "preset.json", StringComparison.OrdinalIgnoreCase)) continue;
                var newEntry = dstZip.CreateEntry(normalized, CompressionLevel.Fastest);
                using var inS = entry.Open();
                using var outS = newEntry.Open();
                inS.CopyTo(outS);
            }

            var jsonEntry = dstZip.CreateEntry("preset.json", CompressionLevel.Optimal);
            using var sw = new StreamWriter(jsonEntry.Open(), new UTF8Encoding(false));
            sw.Write(AuraJson.Serialize(manifest));
        }

        File.Move(tempPath, destPath);

        return ReadPresetArchive(destPath, "Personal")
            ?? throw new InvalidDataException("Imported preset archive could not be verified.");
    }

    public PresetEntry CloneCommunityToPersonal(string communityArchivePath) => ImportPreset(communityArchivePath, (_, _) => true);

    public bool DeletePersonalPreset(string archivePath)
    {
        if (string.IsNullOrWhiteSpace(archivePath) || !File.Exists(archivePath)) return false;
        string full = Path.GetFullPath(archivePath);
        string root = Path.GetFullPath(_paths.PersonalPresetsDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Refusing to delete a preset outside the Personal presets directory.");
        }
        File.Delete(full);
        return true;
    }

    public string? ExtractWallpaperFromPreset(string archivePath, string destDir)
    {
        if (string.IsNullOrWhiteSpace(archivePath) || !File.Exists(archivePath)) return null;
        var manifest = ValidateArchiveAndReadManifest(archivePath);
        if (string.IsNullOrWhiteSpace(manifest.EmbeddedWallpaperFile)) return null;

        string targetRel = manifest.EmbeddedWallpaperFile.Replace('\\', '/');
        using var fs = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
        var entry = zip.Entries.FirstOrDefault(e => string.Equals(e.FullName.Replace('\\', '/'), targetRel, StringComparison.OrdinalIgnoreCase));
        if (entry == null) return null;

        string ext = Path.GetExtension(entry.Name);
        if (!AllowedExtensions.Contains(ext)) return null;

        Directory.CreateDirectory(destDir);
        string destPath = Path.Combine(destDir, SanitizeId(manifest.Id) + "-preset-wallpaper" + ext.ToLowerInvariant());
        using var inS = entry.Open();
        using var outS = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None);
        inS.CopyTo(outS);
        return destPath;
    }

    public static AuraPresetManifest ValidateArchiveAndReadManifest(string zipPath)
    {
        using var fs = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read);

        long totalUncompressed = 0;
        ZipArchiveEntry? manifestEntry = null;

        foreach (var entry in zip.Entries)
        {
            string normalized = entry.FullName.Replace('\\', '/');
            if (normalized.StartsWith("/") || normalized.Contains("..") || normalized.Contains(':'))
            {
                throw new InvalidDataException($"Unsafe path inside preset archive: '{entry.FullName}'.");
            }

            if (string.IsNullOrEmpty(entry.Name)) continue;

            string ext = Path.GetExtension(entry.Name);
            if (!AllowedExtensions.Contains(ext))
            {
                throw new InvalidDataException($"Unsupported file type inside preset archive: '{entry.Name}'.");
            }

            if (entry.Length > MaxSingleEntryBytes)
            {
                throw new InvalidDataException($"Preset entry '{entry.Name}' exceeds size limit.");
            }

            totalUncompressed += entry.Length;
            if (totalUncompressed > MaxArchiveBytes * 2)
            {
                throw new InvalidDataException("Preset archive uncompressed size exceeds safety limit.");
            }

            if (string.Equals(normalized, "preset.json", StringComparison.OrdinalIgnoreCase))
            {
                manifestEntry = entry;
            }
        }

        if (manifestEntry == null)
        {
            throw new InvalidDataException("Preset archive is missing preset.json.");
        }

        using var sr = new StreamReader(manifestEntry.Open(), Encoding.UTF8);
        string json = sr.ReadToEnd();
        var manifest = AuraJson.Deserialize<AuraPresetManifest>(json);
        if (manifest == null || string.IsNullOrWhiteSpace(manifest.Name))
        {
            throw new InvalidDataException("Preset manifest is invalid or missing a name.");
        }
        return manifest;
    }

    private static IReadOnlyList<PresetEntry> LoadFromDirectory(string dir, string sourceLabel)
    {
        var list = new List<PresetEntry>();
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return list;

        foreach (string file in Directory.GetFiles(dir, "*" + PresetExtension).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            var entry = ReadPresetArchive(file, sourceLabel);
            if (entry != null) list.Add(entry);
        }
        return list;
    }

    private static PresetEntry? ReadPresetArchive(string archivePath, string sourceLabel)
    {
        try
        {
            var manifest = ValidateArchiveAndReadManifest(archivePath);
            manifest.Source = sourceLabel;

            byte[]? previewBytes = null;
            using (var fs = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
            {
                var prevEntry = zip.Entries.FirstOrDefault(e => string.Equals(e.FullName.Replace('\\', '/'), "preview.png", StringComparison.OrdinalIgnoreCase))
                    ?? (!string.IsNullOrWhiteSpace(manifest.EmbeddedWallpaperFile)
                        ? zip.Entries.FirstOrDefault(e => string.Equals(e.FullName.Replace('\\', '/'), manifest.EmbeddedWallpaperFile.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase))
                        : null);
                if (prevEntry != null && prevEntry.Length <= MaxSingleEntryBytes)
                {
                    using var ms = new MemoryStream();
                    using var s = prevEntry.Open();
                    s.CopyTo(ms);
                    previewBytes = ms.ToArray();
                }
            }

            return new PresetEntry(manifest, archivePath, previewBytes);
        }
        catch
        {
            return null;
        }
    }

    public static string SanitizeId(string raw)
    {
        string lower = (raw ?? "preset").Trim().ToLowerInvariant();
        var sb = new StringBuilder();
        bool lastDash = false;
        foreach (char c in lower)
        {
            if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
            {
                sb.Append(c);
                lastDash = false;
            }
            else if (!lastDash && sb.Length > 0)
            {
                sb.Append('-');
                lastDash = true;
            }
        }
        string cleaned = sb.ToString().Trim('-');
        if (string.IsNullOrWhiteSpace(cleaned)) cleaned = "preset-" + Guid.NewGuid().ToString("N").Substring(0, 6);
        if (cleaned.Length > 48) cleaned = cleaned.Substring(0, 48).Trim('-');
        return SafeIdRegex.IsMatch(cleaned) ? cleaned : "preset-" + Guid.NewGuid().ToString("N").Substring(0, 6);
    }
}
