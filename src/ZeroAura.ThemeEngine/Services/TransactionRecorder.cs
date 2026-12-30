using System.Text;
using ZeroAura.Core.Models;
using ZeroAura.ThemeEngine.Abstractions;

namespace ZeroAura.ThemeEngine.Services;

/// <summary>
/// Captures the exact pre-change state of every registry value and file touched during a theme apply
/// so rollback or future restoration is deterministic, lossless, and leaves unrelated files intact.
/// </summary>
public sealed class TransactionRecorder
{
    private const int MaxBackupFileBytes = 65536;

    private readonly IRegistryStore _registry;
    private readonly IFileSystem _fs;
    private readonly HashSet<string> _recordedRegKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _recordedFiles = new(StringComparer.OrdinalIgnoreCase);

    private readonly Action<RestorationSnapshot, object>? _persist;

    /// <param name="persist">Receives each new entry of the record, before the change it describes is made.</param>
    public TransactionRecorder(
        IRegistryStore registry,
        IFileSystem fs,
        string snapshotId,
        string themeId,
        string description,
        Action<RestorationSnapshot, object>? persist = null)
    {
        _persist = persist;
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));

        Snapshot = new RestorationSnapshot
        {
            SchemaVersion = "1.0",
            SnapshotId = snapshotId,
            CreatedUtc = DateTimeOffset.UtcNow.ToString("O"),
            ThemeId = themeId,
            Description = description
        };
    }

    public RestorationSnapshot Snapshot { get; }

    public void WriteRegistry(string hive, string keyPath, string valueName, object newValue, string valueKind)
    {
        string compositeKey = $"{hive}|{keyPath}|{valueName}";
        bool added = _recordedRegKeys.Add(compositeKey);
        if (added)
        {
            RegistryValueRecord existing = _registry.Read(hive, keyPath, valueName);
            Snapshot.RegistryBackups.Add(new RegistryValueBackup
            {
                Hive = hive,
                KeyPath = keyPath,
                ValueName = valueName,
                ValueKind = existing.Exists ? existing.ValueKind : valueKind,
                Existed = existing.Exists,
                PreviousValue = existing.Exists ? RegistryValueCodec.Encode(existing.Value, existing.ValueKind) : null,
                AppliedValue = RegistryValueCodec.Encode(newValue, valueKind)
            });
            _persist?.Invoke(Snapshot, Snapshot.RegistryBackups[Snapshot.RegistryBackups.Count - 1]);
        }

        try
        {
            _registry.Write(hive, keyPath, valueName, newValue, valueKind);
        }
        catch when (added)
        {
            // Nothing changed, so rollback must not try to restore this value.
            _recordedRegKeys.Remove(compositeKey);
            Snapshot.RegistryBackups.RemoveAt(Snapshot.RegistryBackups.Count - 1);
            throw;
        }
    }

    public void DeleteRegistryValue(string hive, string keyPath, string valueName)
    {
        RegistryValueRecord existing = _registry.Read(hive, keyPath, valueName);
        if (!existing.Exists)
        {
            return;
        }

        string compositeKey = $"{hive}|{keyPath}|{valueName}";
        if (_recordedRegKeys.Add(compositeKey))
        {
            Snapshot.RegistryBackups.Add(new RegistryValueBackup
            {
                Hive = hive,
                KeyPath = keyPath,
                ValueName = valueName,
                ValueKind = existing.ValueKind,
                Existed = true,
                PreviousValue = RegistryValueCodec.Encode(existing.Value, existing.ValueKind),
                AppliedValue = null
            });
            _persist?.Invoke(Snapshot, Snapshot.RegistryBackups[Snapshot.RegistryBackups.Count - 1]);
        }

        _registry.DeleteValue(hive, keyPath, valueName);
    }

    public string StageFile(string sourcePath, string destinationPath)
    {
        RecordBeforeWrite(destinationPath);
        _fs.CopyFile(sourcePath, destinationPath, overwrite: true);
        string sha = _fs.ComputeSha256(destinationPath);
        UpdateAppliedSha(destinationPath, sha);
        return sha;
    }

    public string WriteManagedBinaryFile(string destinationPath, byte[] bytes)
    {
        RecordBeforeWrite(destinationPath);
        if (_fs.FileExists(destinationPath))
        {
            try
            {
                var attrs = _fs.GetFileAttributes(destinationPath);
                if ((attrs & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReadOnly)) != 0)
                {
                    _fs.SetFileAttributes(destinationPath, FileAttributes.Normal);
                }
            }
            catch { }
        }
        _fs.WriteAllBytes(destinationPath, bytes);
        string sha = _fs.ComputeSha256(destinationPath);
        UpdateAppliedSha(destinationPath, sha);
        return sha;
    }

    public string WriteManagedTextFile(string destinationPath, string content, Encoding encoding)
    {
        RecordBeforeWrite(destinationPath);
        byte[] bytes = encoding.GetBytes(content);
        if (encoding is UnicodeEncoding && bytes.Length >= 2)
        {
            // Ensure UTF-16 LE BOM for Windows desktop.ini compatibility
            byte[] preamble = encoding.GetPreamble();
            if (preamble.Length > 0)
            {
                var withBom = new byte[preamble.Length + bytes.Length];
                Buffer.BlockCopy(preamble, 0, withBom, 0, preamble.Length);
                Buffer.BlockCopy(bytes, 0, withBom, preamble.Length, bytes.Length);
                bytes = withBom;
            }
        }

        if (_fs.FileExists(destinationPath))
        {
            try
            {
                var attrs = _fs.GetFileAttributes(destinationPath);
                if ((attrs & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReadOnly)) != 0)
                {
                    _fs.SetFileAttributes(destinationPath, FileAttributes.Normal);
                }
            }
            catch
            {
                // Ignore if attribute reset unsupported
            }
        }

        _fs.WriteAllBytes(destinationPath, bytes);
        string sha = _fs.ComputeSha256(destinationPath);
        UpdateAppliedSha(destinationPath, sha);
        return sha;
    }

    /// <summary>Saves how everything in <paramref name="other"/> looks now, before it is restored.</summary>
    public void CaptureCurrent(RestorationSnapshot other)
    {
        foreach (var b in other.RegistryBackups)
        {
            if (!_recordedRegKeys.Add($"{b.Hive}|{b.KeyPath}|{b.ValueName}")) continue;
            RegistryValueRecord now = _registry.Read(b.Hive, b.KeyPath, b.ValueName);
            Snapshot.RegistryBackups.Add(new RegistryValueBackup
            {
                Hive = b.Hive, KeyPath = b.KeyPath, ValueName = b.ValueName,
                ValueKind = now.Exists ? now.ValueKind : b.ValueKind,
                Existed = now.Exists,
                PreviousValue = now.Exists ? RegistryValueCodec.Encode(now.Value, now.ValueKind) : null
            });
        }
        foreach (var f in other.InstalledFiles) RecordPreExistingFile(f.DestinationPath);
    }

    /// <summary>Call after the restore, so undoing it can tell its own files from ones the user changed.</summary>
    public void FinishCapture()
    {
        foreach (var f in Snapshot.InstalledFiles)
        {
            if (_fs.FileExists(f.DestinationPath)) f.Sha256 = _fs.ComputeSha256(f.DestinationPath);
        }
    }

    public void AddWarning(string message)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            Snapshot.Warnings.Add(message);
        }
    }

    private void RecordBeforeWrite(string destinationPath)
    {
        int before = Snapshot.InstalledFiles.Count;
        RecordPreExistingFile(destinationPath);
        if (Snapshot.InstalledFiles.Count > before) _persist?.Invoke(Snapshot, Snapshot.InstalledFiles[before]);
    }

    private void RecordPreExistingFile(string destinationPath)
    {
        if (!_recordedFiles.Add(destinationPath))
        {
            return;
        }

        bool existed = _fs.FileExists(destinationPath);
        string? backupBase64 = null;
        if (existed)
        {
            try
            {
                byte[] existingBytes = _fs.ReadAllBytes(destinationPath);
                if (existingBytes.Length <= MaxBackupFileBytes)
                {
                    backupBase64 = Convert.ToBase64String(existingBytes);
                }
                else
                {
                    AddWarning($"Pre-existing file '{destinationPath}' exceeded {MaxBackupFileBytes} bytes; skipped inline backup.");
                }
            }
            catch (Exception ex)
            {
                AddWarning($"Could not back up pre-existing file '{destinationPath}': {ex.Message}");
            }
        }

        Snapshot.InstalledFiles.Add(new FileAssetRecord
        {
            DestinationPath = destinationPath,
            CreatedByZeroAura = !existed,
            PreviousContentBase64 = backupBase64,
            Sha256 = string.Empty
        });
    }

    private void UpdateAppliedSha(string destinationPath, string sha256)
    {
        for (int i = Snapshot.InstalledFiles.Count - 1; i >= 0; i--)
        {
            if (string.Equals(Snapshot.InstalledFiles[i].DestinationPath, destinationPath, StringComparison.OrdinalIgnoreCase))
            {
                Snapshot.InstalledFiles[i].Sha256 = sha256;
                break;
            }
        }
    }
}
