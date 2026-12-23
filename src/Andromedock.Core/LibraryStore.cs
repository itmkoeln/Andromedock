using System.Text.Json;
using System.Text.Json.Serialization;
using Andromedock.Core.Apk;
using Andromedock.Core.Runtime;

namespace Andromedock.Core;

/// <param name="ShortcutPath">Von Andromedock angelegte Verknüpfung, damit sie später aktualisiert oder entfernt werden kann.</param>
public sealed record LibraryEntry(ApkInfo App, int ApiLevel, DateTime LastPlayed, string? ShortcutPath = null)
{
    [JsonIgnore]
    public AndroidProfile Profile => AndroidProfile.All.First(p => p.ApiLevel == ApiLevel);

    /// <summary>Angaben einer neueren Version, siehe AppSettings.Unknown.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }
}

/// <summary>Die gespielten Apps. Eine Datei je App, damit ein Schaden nie die ganze Bibliothek trifft.</summary>
public sealed class LibraryStore(string directory)
{
    public static LibraryStore Default => new(Path.Combine(People.HomeOf(People.Current.Id), "library"));

    public string IconPath(string package) => Path.Combine(directory, $"app-{package}.ico");
    private string EntryPath(string package) => Path.Combine(directory, $"app-{package}.json");
    private string HiddenPath(string package) => Path.Combine(directory, $"app-{package}.versteckt");

    /// <summary>Zuletzt gespielte zuerst.</summary>
    public IReadOnlyList<LibraryEntry> Load()
    {
        if (!Directory.Exists(directory)) return [];
        return [.. Directory.EnumerateFiles(directory, "app-*.json").Select(Read).OfType<LibraryEntry>().OrderByDescending(e => e.LastPlayed)];
    }

    public LibraryEntry? Find(string package) => ApkReader.IsValidPackageName(package) ? Read(EntryPath(package)) : null;

    public bool TrySave(LibraryEntry entry)
    {
        try
        {
            Directory.CreateDirectory(directory);
            string path = EntryPath(entry.App.PackageName), temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(entry));
            File.Move(temp, path, overwrite: true);
            File.Delete(HiddenPath(entry.App.PackageName));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <param name="hide">Nicht wieder aufnehmen, obwohl das Spiel in Android installiert bleibt.</param>
    public void Remove(LibraryEntry entry, bool hide = false)
    {
        if (hide)
        {
            try { File.WriteAllText(HiddenPath(entry.App.PackageName), $"{entry.ApiLevel}"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        foreach (string? path in new[] { EntryPath(entry.App.PackageName), IconPath(entry.App.PackageName), entry.ShortcutPath })
        {
            try { if (path is not null) File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    internal bool IsHidden(string package) => File.Exists(HiddenPath(package));

    /// <summary>Wer ein ausgeblendetes Spiel deinstalliert und neu installiert, will es wieder sehen.</summary>
    internal void ForgetHidden(int apiLevel, IReadOnlyCollection<string> installed)
    {
        if (!Directory.Exists(directory)) return;
        foreach (string file in Directory.EnumerateFiles(directory, "app-*.versteckt"))
        {
            try
            {
                if (!installed.Contains(Path.GetFileNameWithoutExtension(file)["app-".Length..]) && File.ReadAllText(file) == $"{apiLevel}") File.Delete(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static LibraryEntry? Read(string path)
    {
        try
        {
            var entry = JsonSerializer.Deserialize<LibraryEntry>(File.ReadAllText(path));
            // Paketname und Version landen in Pfaden und adb-Befehlen, deshalb auch hier prüfen.
            return entry?.App is { Label.Length: > 0, Abis: not null, LegacyPageSizeLibraries: not null } app
                   && ApkReader.IsValidPackageName(app.PackageName)
                   && AndroidProfile.All.Any(p => p.ApiLevel == entry.ApiLevel) ? entry : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
}

/// <summary>Was beim Start gewünscht ist: eine Datei öffnen oder ein Spiel aus der Bibliothek starten.</summary>
public sealed record LaunchRequest(string? File, string? Package, string Person = "")
{
    public const string PlayOption = "--play", PersonOption = "--person";

    public static LaunchRequest Parse(IReadOnlyList<string> args) => args switch
    {
        [PlayOption, var package, PersonOption, var person] when ApkReader.IsValidPackageName(package) => new(null, package, person),
        [PlayOption, var package, ..] when ApkReader.IsValidPackageName(package) => new(null, package),
        [var file, ..] when !file.StartsWith("--", StringComparison.Ordinal) => new(file, null),
        _ => new(null, null),
    };
}
