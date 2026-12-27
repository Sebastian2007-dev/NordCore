using System.Text.Json;

namespace NordCore.Core;

/// <summary>Liest und schreibt eigene JSON-Dateien. Geschrieben wird erst daneben, dann ersetzt.</summary>
internal static class JsonFile
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>Liefert null, wenn die Datei fehlt.</summary>
    /// <exception cref="InvalidDataException">Die Datei ist beschädigt.</exception>
    public static T? Read<T>(string file) where T : class
    {
        if (!File.Exists(file))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllBytes(file)) ?? throw new JsonException("leer");
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"Die Datei ist beschädigt: {file}", e);
        }
    }

    public static void Write<T>(string file, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = file + ".nordcore-tmp";
        File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(value, Options));
        File.Move(temp, file, overwrite: true);
    }
}
