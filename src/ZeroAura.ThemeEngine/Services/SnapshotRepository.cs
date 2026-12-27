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
        _fs.WriteAllText(path, AuraJson.Serialize(snapshot));
        return path;
    }

    public RestorationSnapshot? Load(string snapshotId)
    {
        ValidateSnapshotId(snapshotId);
        string path = GetSnapshotPath(snapshotId);
        if (!_fs.FileExists(path))
        {
            return null;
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

        return list
            .OrderByDescending(s => s.CreatedUtc, StringComparer.Ordinal)
            .ThenByDescending(s => s.SnapshotId, StringComparer.Ordinal)
            .ToList();
    }

    public bool Delete(string snapshotId)
    {
        ValidateSnapshotId(snapshotId);
        string path = GetSnapshotPath(snapshotId);
        if (!_fs.FileExists(path))
        {
            return false;
        }
        _fs.DeleteFile(path);
        return true;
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
