using Microsoft.Win32;
using ZeroAura.ThemeEngine.Abstractions;

namespace ZeroAura.ThemeEngine.Platform;

public sealed class WindowsRegistryStore : IRegistryStore
{
    public RegistryValueRecord Read(string hive, string keyPath, string valueName)
    {
        try
        {
            using var root = OpenHive(hive, writable: false);
            using var key = root.OpenSubKey(keyPath, writable: false);
            if (key == null)
            {
                return RegistryValueRecord.Missing;
            }

            object? val = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (val == null)
            {
                // Verify whether the value name actually exists
                bool exists = key.GetValueNames().Any(n => string.Equals(n, valueName, StringComparison.OrdinalIgnoreCase));
                return exists ? new RegistryValueRecord(true, MapKindToName(key.GetValueKind(valueName)), string.Empty) : RegistryValueRecord.Missing;
            }

            string kind = MapKindToName(key.GetValueKind(valueName));
            return new RegistryValueRecord(true, kind, val);
        }
        catch
        {
            return RegistryValueRecord.Missing;
        }
    }

    public void Write(string hive, string keyPath, string valueName, object value, string valueKind)
    {
        using var root = OpenHive(hive, writable: true);
        using var key = root.CreateSubKey(keyPath, writable: true);
        if (key == null)
        {
            throw new InvalidOperationException($"Failed to create or open registry key '{hive}\\{keyPath}'.");
        }

        key.SetValue(valueName, value, MapNameToKind(valueKind));
    }

    public void DeleteValue(string hive, string keyPath, string valueName)
    {
        using var root = OpenHive(hive, writable: true);
        using var key = root.OpenSubKey(keyPath, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    public void DeleteKeyTree(string hive, string keyPath)
    {
        using var root = OpenHive(hive, writable: true);
        root.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
    }

    public bool KeyExists(string hive, string keyPath)
    {
        try
        {
            using var root = OpenHive(hive, writable: false);
            using var key = root.OpenSubKey(keyPath, writable: false);
            return key != null;
        }
        catch
        {
            return false;
        }
    }

    public IReadOnlyList<string> GetSubKeyNames(string hive, string keyPath)
    {
        try
        {
            using var root = OpenHive(hive, writable: false);
            using var key = root.OpenSubKey(keyPath, writable: false);
            return key?.GetSubKeyNames() ?? Array.Empty<string>();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    public bool CanWriteHive(string hive)
    {
        if (string.Equals(hive, "HKCU", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(hive, "HKLM", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion", writable: true);
                return key != null;
            }
            catch
            {
                return false;
            }
        }

        return false;
    }

    private static RegistryKey OpenHive(string hive, bool writable)
    {
        return hive.ToUpperInvariant() switch
        {
            "HKCU" or "HKEY_CURRENT_USER" => RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64),
            "HKLM" or "HKEY_LOCAL_MACHINE" => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64),
            "HKU" or "HKEY_USERS" => RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64),
            _ => throw new ArgumentException($"Unsupported registry hive '{hive}'.", nameof(hive))
        };
    }

    private static string MapKindToName(RegistryValueKind kind) => kind switch
    {
        RegistryValueKind.DWord => "DWord",
        RegistryValueKind.ExpandString => "ExpandString",
        RegistryValueKind.Binary => "Binary",
        RegistryValueKind.QWord => "QWord",
        _ => "String"
    };

    private static RegistryValueKind MapNameToKind(string name) => name.ToUpperInvariant() switch
    {
        "DWORD" => RegistryValueKind.DWord,
        "EXPANDSTRING" => RegistryValueKind.ExpandString,
        "BINARY" => RegistryValueKind.Binary,
        "QWORD" => RegistryValueKind.QWord,
        _ => RegistryValueKind.String
    };
}
