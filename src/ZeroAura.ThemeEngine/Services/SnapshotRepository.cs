using System.Text.RegularExpressions;
using ZeroAura.Core.Models;
using ZeroAura.Core.Serialization;
using ZeroAura.ThemeEngine.Abstractions;

namespace ZeroAura.ThemeEngine.Services;

public sealed class SnapshotRepository
{
    private static readonly Regex SafeSnapshotIdRegex = new(
        "^[a-zA-Z0-9_-]{3,80}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly IFileSystem _fs;
    private readonly AuraPaths _paths;

    public SnapshotRepository(IFileSystem fs, AuraPaths paths)
    {
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
    }

    public string Save(RestorationSnapshot snapshot)
    {
        if (snapshot == null)
        {
            throw new ArgumentNullException(nameof(snapshot));
        }

        ValidateSnapshotId(snapshot.SnapshotId);
        _fs.CreateDirectory(_paths.SnapshotsDir);
        string path = GetSnapshotPath(snapshot.SnapshotId);
        _fs.ReplaceAllText(path, AuraJson.Serialize(snapshot), null);
        _fs.DeleteFile(JournalPath(snapshot.SnapshotId)); // the full record replaces it
        return path;
    }

    // Separates journal entries. JSON escapes control characters, so it never occurs inside one.
    private const char Separator = '\u001e';

    /// <summary>
    /// Notes one more change of a snapshot that is still being made. Rewriting the whole file each time is far too
    /// slow, so entries are appended to a journal that <see cref="Save"/> replaces with the finished file.
    /// </summary>
    public void Append(RestorationSnapshot snapshot, object entry)
    {
        string path = JournalPath(snapshot.SnapshotId);
        // The first call writes the snapshot itself, which already holds the first entry.
        string text = !_fs.FileExists(path) ? AuraJson.Serialize(snapshot)
            : entry is RegistryValueBackup value ? "R" + AuraJson.Serialize(value)
            : "F" + AuraJson.Serialize((FileAssetRecord)entry);
        _fs.CreateDirectory(_paths.SnapshotsDir);
        _fs.AppendAllText(path, text + Separator);
    }

    private string JournalPath(string snapshotId) => Path.ChangeExtension(GetSnapshotPath(snapshotId), ".journal");

    private RestorationSnapshot ReadJournal(string path)
    {
        // Only entries followed by a separator are complete; a crash can cut the last one short.
        string[] parts = _fs.ReadAllText(path).Split(Separator);
        var snapshot = AuraJson.Deserialize<RestorationSnapshot>(parts[0]);
        foreach (string part in parts.Skip(1).Take(parts.Length - 2))
        {
            if (part[0] == 'R') snapshot.RegistryBackups.Add(AuraJson.Deserialize<RegistryValueBackup>(part.Substring(1)));
            else snapshot.InstalledFiles.Add(AuraJson.Deserialize<FileAssetRecord>(part.Substring(1)));
        }
        return snapshot;
    }

    public RestorationSnapshot? Load(string snapshotId)
    {
        ValidateSnapshotId(snapshotId);
        string path = GetSnapshotPath(snapshotId);
        if (!_fs.FileExists(path))
        {
            return _fs.FileExists(JournalPath(snapshotId)) ? ReadJournal(JournalPath(snapshotId)) : null;
        }

        return AuraJson.Deserialize<RestorationSnapshot>(_fs.ReadAllText(path));
    }

    public IReadOnlyList<RestorationSnapshot> ListSnapshots()
    {
        if (!_fs.DirectoryExists(_paths.SnapshotsDir))
        {
            return Array.Empty<RestorationSnapshot>();
        }

        var list = new List<RestorationSnapshot>();
        foreach (string file in _fs.EnumerateFiles(_paths.SnapshotsDir, "*.json", recursive: false))
        {
            try
            {
                var snap = AuraJson.Deserialize<RestorationSnapshot>(_fs.ReadAllText(file));
                list.Add(snap);
            }
            catch
            {
                // Skip unreadable snapshot file without breaking recovery view.
            }
        }

        // A journal without its finished file is what an interrupted change left behind.
        foreach (string file in _fs.EnumerateFiles(_paths.SnapshotsDir, "*.journal", recursive: false))
        {
            if (_fs.FileExists(Path.ChangeExtension(file, ".json"))) continue;
            try { list.Add(ReadJournal(file)); }
            catch
            {
                // Same as above: one damaged file must not hide the others.
            }
        }

        return list
            .OrderByDescending(s => s.CreatedUtc, StringComparer.Ordinal)
            .ThenByDescending(s => s.SnapshotId, StringComparer.Ordinal)
            .ToList();
    }

    public bool Delete(string snapshotId)
    {
        ValidateSnapshotId(snapshotId);
        string path = GetSnapshotPath(snapshotId), journal = JournalPath(snapshotId);
        bool existed = _fs.FileExists(path) || _fs.FileExists(journal);
        _fs.DeleteFile(path);
        _fs.DeleteFile(journal);
        return existed;
    }

    public int PruneOldSnapshots(int keepCount = 25)
    {
        if (keepCount < 1)
        {
            keepCount = 1;
        }

        var all = ListSnapshots();
        int removed = 0;
        for (int i = keepCount; i < all.Count; i++)
        {
            if (Delete(all[i].SnapshotId))
            {
                removed++;
            }
        }
        return removed;
    }

    public string GetSnapshotPath(string snapshotId)
    {
        ValidateSnapshotId(snapshotId);
        return Path.Combine(_paths.SnapshotsDir, snapshotId + ".json");
    }

    private static void ValidateSnapshotId(string snapshotId)
    {
        if (string.IsNullOrWhiteSpace(snapshotId) || !SafeSnapshotIdRegex.IsMatch(snapshotId))
        {
            throw new ArgumentException($"Invalid snapshot id '{snapshotId}'.", nameof(snapshotId));
        }
    }
}
