using System.Runtime.Serialization;

namespace ZeroAura.Core.Models;

[DataContract]
public sealed class RegistryValueBackup
{
    [DataMember(Name = "hive", Order = 1)]
    public string Hive { get; set; } = "HKCU";

    [DataMember(Name = "keyPath", Order = 2)]
    public string KeyPath { get; set; } = string.Empty;

    [DataMember(Name = "valueName", Order = 3)]
    public string ValueName { get; set; } = string.Empty;

    [DataMember(Name = "valueKind", Order = 4)]
    public string ValueKind { get; set; } = "String";

    [DataMember(Name = "existed", Order = 5)]
    public bool Existed { get; set; }

    [DataMember(Name = "previousValue", Order = 6)]
    public string? PreviousValue { get; set; }

    [DataMember(Name = "appliedValue", Order = 7)]
    public string? AppliedValue { get; set; }
}

[DataContract]
public sealed class FileAssetRecord
{
    [DataMember(Name = "destinationPath", Order = 1)]
    public string DestinationPath { get; set; } = string.Empty;

    [DataMember(Name = "sha256", Order = 2)]
    public string Sha256 { get; set; } = string.Empty;

    [DataMember(Name = "createdByZeroAura", Order = 3)]
    public bool CreatedByZeroAura { get; set; }

    [DataMember(Name = "previousContentBase64", Order = 4)]
    public string? PreviousContentBase64 { get; set; }
}

[DataContract]
public sealed class RestorationSnapshot
{
    [DataMember(Name = "schemaVersion", Order = 1)]
    public string SchemaVersion { get; set; } = "1.0";

    [DataMember(Name = "snapshotId", Order = 2)]
    public string SnapshotId { get; set; } = string.Empty;

    [DataMember(Name = "createdUtc", Order = 3)]
    public string CreatedUtc { get; set; } = string.Empty;

    [DataMember(Name = "themeId", Order = 4)]
    public string ThemeId { get; set; } = string.Empty;

    [DataMember(Name = "description", Order = 5)]
    public string Description { get; set; } = string.Empty;

    [DataMember(Name = "registryBackups", Order = 6)]
    public List<RegistryValueBackup> RegistryBackups { get; set; } = new();

    [DataMember(Name = "installedFiles", Order = 7)]
    public List<FileAssetRecord> InstalledFiles { get; set; } = new();

    [DataMember(Name = "warnings", Order = 8)]
    public List<string> Warnings { get; set; } = new();

    /// <summary>ZERO AURA's own settings from before the change; null in snapshots made before 1.6.2.</summary>
    [DataMember(Name = "previousState", Order = 9, EmitDefaultValue = false)]
    public string? PreviousState { get; set; }

    /// <summary>Which parts of <see cref="PreviousState"/> this change replaced.</summary>
    [DataMember(Name = "sections", Order = 10, EmitDefaultValue = false)]
    public List<string>? Sections { get; set; }
}
