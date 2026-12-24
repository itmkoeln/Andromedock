using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Andromedock.Core;

/// <summary>Kleine JSON-Dateien, die auch mit Angaben älterer und neuerer Versionen zurechtkommen.</summary>
internal static partial class SettingsFile
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    /// <summary>Fehlende oder beschädigte Einstellungen dürfen den Start nicht verhindern.</summary>
    public static T Load<T>(string path) where T : new()
    {
        try { return Parse<T>(Read(path), out _); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(); }
    }

    /// <returns>false, wenn es die Datei gibt, sie aber nicht zu lesen ist. Fehlt sie, gelten die Vorgaben.</returns>
    public static bool TryLoad<T>(string path, out T value) where T : new()
    {
        value = new();
        try
        {
            value = Parse<T>(Read(path), out bool broken);
            return !broken;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <returns>false auch dann, wenn die Datei nur gerade gesperrt ist.</returns>
    public static bool IsBroken<T>(string path) where T : new()
    {
        try
        {
            Parse<T>(Read(path), out bool broken);
            return broken;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Ändert einzelne Werte, ohne die übrigen zu verlieren.</summary>
    public static bool TryUpdate<T>(string path, Func<T, T> change) where T : new()
    {
        // Ist die Datei nur gerade gesperrt, würden sonst Vorgaben alles Eingestellte überschreiben.
        using var gate = new Gate(path); // das zweite Fenster ändert vielleicht gerade dieselbe Datei
        try
        {
            string text = Read(path);
            var known = Parse<T>(text, out bool broken);
            if (broken) KeepCopy(path);
            return TrySave(path, change(known));
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return TrySave(path, change(new())); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public static bool TrySave<T>(string path, T value) => TryWrite(path, JsonSerializer.Serialize(value, Json));

    /// <summary>Erst wenn alles auf der Platte steht, ersetzt es die alte Datei. Auch ein Stromausfall lässt so eine lesbare zurück.</summary>
    public static bool TryWrite(string path, string text)
    {
        using var gate = new Gate(path);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + ".tmp";
            using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write))
            {
                file.Write(new UTF8Encoding(false).GetBytes(text));
                file.Flush(flushToDisk: true);
            }
            Patiently(() => { File.Move(temp, path, overwrite: true); return true; });
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Hebt eine unlesbare Datei auf, bevor eine neue sie ersetzt. Vielleicht ist von Hand noch etwas zu retten.</summary>
    public static void KeepCopy(string path)
    {
        try { if (new FileInfo(path).Length > 0) File.Copy(path, path + ".defekt", overwrite: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static string Read(string path) => Patiently(() => File.ReadAllText(path));

    /// <summary>Virenscanner und das zweite Fenster halten Dateien manchmal einen Augenblick fest.</summary>
    private static T Patiently<T>(Func<T> action)
    {
        for (int i = 0; ; i++)
        {
            try { return action(); }
            catch (Exception e) when (i < 5 && e is (IOException or UnauthorizedAccessException) and not (FileNotFoundException or DirectoryNotFoundException)) { Thread.Sleep(10 << i); }
        }
    }

    /// <summary>Lässt immer nur einen an eine Datei, auch über Programme hinweg.</summary>
    internal readonly struct Gate : IDisposable
    {
        private readonly Mutex _mutex;
        private readonly bool _mine;

        public Gate(string path)
        {
            string name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())))[..24];
            _mutex = new Mutex(false, @"Local\Andromedock.File." + name);
            try { _mine = _mutex.WaitOne(TimeSpan.FromSeconds(3)); } // danach lieber ungeschützt schreiben als gar nicht
            catch (AbandonedMutexException) { _mine = true; } // der andere ist abgestürzt
        }

        public void Dispose()
        {
            if (_mine) _mutex.ReleaseMutex();
            _mutex.Dispose();
        }
    }

    /// <summary>Ein einzelner unlesbarer Wert, etwa aus einer neueren Version, kostet nur diesen Wert und nicht alle.</summary>
    /// <param name="broken">Nichts war zu retten.</param>
    private static T Parse<T>(string text, out bool broken) where T : new()
    {
        broken = false;
        try { return JsonSerializer.Deserialize<T>(text, Json) ?? new(); }
        catch (JsonException) { }
        try
        {
            if (JsonNode.Parse(text) is JsonObject values)
                while (true)
                {
                    try { return values.Deserialize<T>(Json) ?? new(); }
                    catch (JsonException e) { if (!RemoveAt(values, e.Path)) break; }
                }
        }
        catch (Exception e) when (e is JsonException or ArgumentException) { } // ArgumentException: doppelte Namen
        broken = true;
        return new();
    }

    /// <summary>Entfernt genau den genannten Wert, auch innerhalb einer Liste. Gibt es ihn so nicht, den kleinsten, der ihn umgibt.</summary>
    /// <param name="path">Etwa "$.Options.Sound" oder "$.All[1].MinutesPerDay".</param>
    private static bool RemoveAt(JsonNode root, string? path)
    {
        Func<bool>? remove = null;
        JsonNode? node = root;
        foreach (Match step in PathStep().Matches(path ?? ""))
        {
            if (step.Groups["index"] is { Success: true } number)
            {
                if (node is not JsonArray list || !int.TryParse(number.Value, out int index) || index >= list.Count) break;
                remove = () => { list.RemoveAt(index); return true; };
                node = list[index];
            }
            else
            {
                string name = step.Groups["name"].Value;
                if (node is not JsonObject values || !values.ContainsKey(name)) break;
                remove = () => values.Remove(name);
                node = values[name];
            }
        }
        return remove?.Invoke() ?? false;
    }

    [GeneratedRegex(@"\.(?<name>[^.\[\]]+)|\[(?<index>\d+)\]|\['(?<name>.*?)'\]")]
    private static partial Regex PathStep();
}
