using ZeroAura.ThemeEngine.Abstractions;

namespace ZeroAura.Tests.Fakes;

public sealed class FakeRegistryStore : IRegistryStore
{
    private readonly Dictionary<string, RegistryValueRecord> _values = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _keys = new(StringComparer.OrdinalIgnoreCase);

    public bool AllowHklmWrites { get; set; }
    public Func<string, string, string, bool>? FailOnWrite { get; set; }
    public Func<string, bool>? DenyWrite { get; set; }
    public int WriteCount { get; private set; }

    public void SeedKey(string hive, string keyPath)
    {
        _keys.Add($"{hive}|{keyPath}");
    }

    public RegistryValueRecord Read(string hive, string keyPath, string valueName)
    {
        string k = Compose(hive, keyPath, valueName);
        return _values.TryGetValue(k, out var rec) ? rec : RegistryValueRecord.Missing;
    }

    public void Write(string hive, string keyPath, string valueName, object value, string valueKind)
    {
        if (FailOnWrite != null && FailOnWrite(hive, keyPath, valueName))
        {
            throw new IOException($"Injected write failure for {hive}\\{keyPath}\\{valueName}");
        }

        if (DenyWrite != null && DenyWrite(valueName))
        {
            throw new UnauthorizedAccessException($"Write denied for {keyPath}\\{valueName}");
        }

        if (string.Equals(hive, "HKLM", StringComparison.OrdinalIgnoreCase) && !AllowHklmWrites)
        {
            throw new UnauthorizedAccessException($"HKLM write denied for {keyPath}\\{valueName}");
        }

        _keys.Add($"{hive}|{keyPath}");
        _values[Compose(hive, keyPath, valueName)] = new RegistryValueRecord(true, valueKind, value);
        WriteCount++;
    }

    public void DeleteValue(string hive, string keyPath, string valueName)
    {
        _values.Remove(Compose(hive, keyPath, valueName));
    }

    public void DeleteKeyTree(string hive, string keyPath)
    {
        string prefix = $"{hive}|{keyPath}|";
        var remove = _values.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (string k in remove) _values.Remove(k);
        _keys.Remove($"{hive}|{keyPath}");
    }

    public bool KeyExists(string hive, string keyPath)
    {
        string keyPrefix = $"{hive}|{keyPath}";
        return _keys.Contains(keyPrefix) || _values.Keys.Any(k => k.StartsWith(keyPrefix + "|", StringComparison.OrdinalIgnoreCase));
    }

    public IReadOnlyList<string> GetSubKeyNames(string hive, string keyPath)
    {
        string prefix = $"{hive}|{keyPath}\\";
        return _keys
            .Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(k => k.Substring(prefix.Length).Split('\\')[0])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public bool CanWriteHive(string hive)
    {
        return string.Equals(hive, "HKCU", StringComparison.OrdinalIgnoreCase) || AllowHklmWrites;
    }

    public IReadOnlyDictionary<string, RegistryValueRecord> SnapshotAll() =>
        new Dictionary<string, RegistryValueRecord>(_values, StringComparer.OrdinalIgnoreCase);

    private static string Compose(string hive, string keyPath, string valueName) => $"{hive}|{keyPath}|{valueName}";
}
