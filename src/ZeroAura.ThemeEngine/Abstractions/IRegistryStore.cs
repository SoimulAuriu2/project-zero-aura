using System.Globalization;

namespace ZeroAura.ThemeEngine.Abstractions;

public sealed class RegistryValueRecord
{
    public RegistryValueRecord(bool exists, string valueKind, object? value)
    {
        Exists = exists;
        ValueKind = valueKind;
        Value = value;
    }

    public bool Exists { get; }
    public string ValueKind { get; }
    public object? Value { get; }

    public static RegistryValueRecord Missing { get; } = new(false, "String", null);
}

public interface IRegistryStore
{
    RegistryValueRecord Read(string hive, string keyPath, string valueName);
    void Write(string hive, string keyPath, string valueName, object value, string valueKind);
    void DeleteValue(string hive, string keyPath, string valueName);
    void DeleteKeyTree(string hive, string keyPath);
    bool KeyExists(string hive, string keyPath);
    IReadOnlyList<string> GetSubKeyNames(string hive, string keyPath);
    bool CanWriteHive(string hive);
}

public static class RegistryValueCodec
{
    public static string? Encode(object? value, string valueKind)
    {
        if (value == null)
        {
            return null;
        }

        if (string.Equals(valueKind, "Binary", StringComparison.OrdinalIgnoreCase))
        {
            return value is byte[] bytes ? Convert.ToBase64String(bytes) : Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        if (string.Equals(valueKind, "DWord", StringComparison.OrdinalIgnoreCase))
        {
            int iv = value is int i ? i : Convert.ToInt32(value, CultureInfo.InvariantCulture);
            return iv.ToString(CultureInfo.InvariantCulture);
        }

        return Convert.ToString(value, CultureInfo.InvariantCulture);
    }

    public static object Decode(string? encoded, string valueKind)
    {
        if (string.Equals(valueKind, "Binary", StringComparison.OrdinalIgnoreCase))
        {
            return string.IsNullOrEmpty(encoded) ? new byte[0] : Convert.FromBase64String(encoded!);
        }

        if (string.Equals(valueKind, "DWord", StringComparison.OrdinalIgnoreCase))
        {
            return string.IsNullOrEmpty(encoded) ? 0 : int.Parse(encoded!, CultureInfo.InvariantCulture);
        }

        return encoded ?? string.Empty;
    }
}
