using System.Runtime.Serialization;

namespace ZeroAura.Core.Models;

[DataContract]
public sealed class WallpaperEntry
{
    [DataMember(Name = "id", Order = 1)]
    public string Id { get; set; } = string.Empty;

    [DataMember(Name = "name", Order = 2)]
    public string Name { get; set; } = string.Empty;

    [DataMember(Name = "category", Order = 3)]
    public string Category { get; set; } = string.Empty;

    [DataMember(Name = "description", Order = 4)]
    public string Description { get; set; } = string.Empty;

    [DataMember(Name = "path4K", Order = 5)]
    public string Path4K { get; set; } = string.Empty;

    [DataMember(Name = "pathLaptop", Order = 6)]
    public string PathLaptop { get; set; } = string.Empty;

    [DataMember(Name = "thumbnailPath", Order = 7)]
    public string ThumbnailPath { get; set; } = string.Empty;

    [DataMember(Name = "tags", Order = 8)]
    public List<string> Tags { get; set; } = new();

    [DataMember(Name = "isLockScreen", Order = 9)]
    public bool IsLockScreen { get; set; }
}

[DataContract]
public sealed class WallpaperCatalog
{
    [DataMember(Name = "schemaVersion", Order = 1)]
    public string SchemaVersion { get; set; } = "1.0";

    [DataMember(Name = "collectionName", Order = 2)]
    public string CollectionName { get; set; } = "ZERO AURA Original Collection";

    [DataMember(Name = "wallpapers", Order = 3)]
    public List<WallpaperEntry> Wallpapers { get; set; } = new();
}

[DataContract]
public sealed class IconEntry
{
    [DataMember(Name = "key", Order = 1)]
    public string Key { get; set; } = string.Empty;

    [DataMember(Name = "fileName", Order = 2)]
    public string FileName { get; set; } = string.Empty;

    [DataMember(Name = "category", Order = 3)]
    public string Category { get; set; } = string.Empty;

    [DataMember(Name = "description", Order = 4)]
    public string Description { get; set; } = string.Empty;
}

[DataContract]
public sealed class IconPackManifest
{
    [DataMember(Name = "schemaVersion", Order = 1)]
    public string SchemaVersion { get; set; } = "1.0";

    [DataMember(Name = "id", Order = 2)]
    public string Id { get; set; } = "aura-default";

    [DataMember(Name = "name", Order = 3)]
    public string Name { get; set; } = "ZERO AURA Minimal Icons";

    [DataMember(Name = "version", Order = 4)]
    public string Version { get; set; } = "1.0.0";

    [DataMember(Name = "sizes", Order = 5)]
    public List<int> Sizes { get; set; } = new();

    [DataMember(Name = "icons", Order = 6)]
    public List<IconEntry> Icons { get; set; } = new();
}

[DataContract]
public sealed class SoundEventEntry
{
    [DataMember(Name = "windowsEvent", Order = 1)]
    public string WindowsEvent { get; set; } = string.Empty;

    [DataMember(Name = "displayName", Order = 2)]
    public string DisplayName { get; set; } = string.Empty;

    [DataMember(Name = "fileName", Order = 3)]
    public string FileName { get; set; } = string.Empty;

    [DataMember(Name = "durationMs", Order = 4)]
    public int DurationMs { get; set; }
}

[DataContract]
public sealed class SoundPackManifest
{
    [DataMember(Name = "schemaVersion", Order = 1)]
    public string SchemaVersion { get; set; } = "1.0";

    [DataMember(Name = "schemeName", Order = 2)]
    public string SchemeName { get; set; } = "ZeroAura";

    [DataMember(Name = "displayName", Order = 3)]
    public string DisplayName { get; set; } = "Zero Aura";

    [DataMember(Name = "version", Order = 4)]
    public string Version { get; set; } = "1.0.0";

    [DataMember(Name = "sampleRateHz", Order = 5)]
    public int SampleRateHz { get; set; } = 44100;

    [DataMember(Name = "bitDepth", Order = 6)]
    public int BitDepth { get; set; } = 16;

    [DataMember(Name = "channels", Order = 7)]
    public int Channels { get; set; } = 2;

    [DataMember(Name = "events", Order = 8)]
    public List<SoundEventEntry> Events { get; set; } = new();
}
