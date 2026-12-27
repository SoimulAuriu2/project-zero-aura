using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;

namespace ZeroAura.Core.Serialization;

public static class AuraJson
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public static string Serialize<T>(T value) where T : class
    {
        if (value == null)
        {
            throw new ArgumentNullException(nameof(value));
        }

        var serializer = new DataContractJsonSerializer(typeof(T));
        using var stream = new MemoryStream();
        using (var writer = JsonReaderWriterFactory.CreateJsonWriter(stream, Utf8NoBom, ownsStream: false, indent: true, indentChars: "  "))
        {
            serializer.WriteObject(writer, value);
            writer.Flush();
        }
        return Utf8NoBom.GetString(stream.ToArray()) + "\n";
    }

    public static T Deserialize<T>(string json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new ArgumentException("JSON input cannot be empty.", nameof(json));
        }

        var serializer = new DataContractJsonSerializer(typeof(T));
        byte[] bytes = Utf8NoBom.GetBytes(json);
        using var stream = new MemoryStream(bytes);
        object? obj = serializer.ReadObject(stream);
        return obj as T ?? throw new InvalidDataException($"Could not deserialize JSON into {typeof(T).Name}.");
    }

    public static void WriteFile<T>(string path, T value) where T : class
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
        File.WriteAllText(path, Serialize(value), Utf8NoBom);
    }

    public static T ReadFile<T>(string path) where T : class
    {
        return Deserialize<T>(File.ReadAllText(path, Utf8NoBom));
    }
}
