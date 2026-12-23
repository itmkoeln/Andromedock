using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Andromedock.Core;

/// <summary>Kleine JSON-Dateien, die auch mit Angaben älterer und neuerer Versionen zurechtkommen.</summary>
internal static class SettingsFile
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    /// <summary>Fehlende oder beschädigte Einstellungen dürfen den Start nicht verhindern.</summary>
    public static T Load<T>(string path) where T : new()
    {
        try { return Parse<T>(File.ReadAllText(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(); }
    }

    /// <summary>Ändert einzelne Werte, ohne die übrigen zu verlieren.</summary>
    public static bool TryUpdate<T>(string path, Func<T, T> change) where T : new()
    {
        // Ist die Datei nur gerade gesperrt, würden sonst Vorgaben alles Eingestellte überschreiben.
        try { return TrySave(path, change(Parse<T>(File.ReadAllText(path)))); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return TrySave(path, change(new())); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public static bool TrySave<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(value, Json));
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Ein einzelner unlesbarer Wert, etwa aus einer neueren Version, kostet nur diesen Wert und nicht alle.</summary>
    private static T Parse<T>(string text) where T : new()
    {
        try { return JsonSerializer.Deserialize<T>(text, Json) ?? new(); }
        catch (JsonException) { }
        try
        {
            if (JsonNode.Parse(text) is not JsonObject values) return new();
            while (true)
            {
                try { return values.Deserialize<T>(Json) ?? new(); }
                catch (JsonException e) { if (!RemoveAt(values, e.Path)) return new(); }
            }
        }
        catch (Exception e) when (e is JsonException or ArgumentException) { return new(); } // ArgumentException: doppelte Namen
    }

    /// <param name="path">Etwa "$.Options.Sound".</param>
    private static bool RemoveAt(JsonObject node, string? path)
    {
        string[] names = path?.Split('.', '[')[1..] ?? [];
        for (int i = 0; i < names.Length; i++)
        {
            if (i + 1 == names.Length || node[names[i]] is not JsonObject inner || !inner.ContainsKey(names[i + 1])) return node.Remove(names[i]);
            node = inner;
        }
        return false;
    }
}
