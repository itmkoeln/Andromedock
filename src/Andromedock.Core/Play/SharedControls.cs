using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Andromedock.Core.Apk;

namespace Andromedock.Core.Play;

/// <summary>
/// Eine Belegung zum Weitergeben. Die Datei enthält nur das Spiel und Punkte auf dem Bildschirm, nichts über den Nutzer oder seinen PC.
/// Alles darin gilt als fremd und wird beim Lesen geprüft.
/// </summary>
/// <param name="Author">Nur in der öffentlichen Liste, dort der Name bei GitHub.</param>
public sealed partial record SharedControls(string Package, string Game, IReadOnlyList<TouchBinding> Bindings, string? Author = null)
{
    public const string Extension = ".andromap";
    public const string ListAddress = "https://raw.githubusercontent.com/itmkoeln/Andromedock/master/belegungen/liste.json";
    public const int MaxFileBytes = 64 * 1024, MaxListBytes = 2 * 1024 * 1024;
    private const string Format = "andromedock-belegung", Submissions = "https://github.com/itmkoeln/Andromedock/issues/new";
    private const int Version = 1, MaxName = 80, MaxLink = 7500;

    /// <summary>Vorschlag für den Dateinamen, ohne Zeichen, die Windows nicht erlaubt.</summary>
    public string FileName
    {
        get
        {
            string name = string.Concat(Game.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_')).Trim();
            return (name.Length > 0 ? name : Package) + Extension;
        }
    }

    public string Write(bool indented = true) => ToJson().ToJsonString(new JsonSerializerOptions(ControlStore.Json) { WriteIndented = indented });

    private JsonObject ToJson()
    {
        // Vier Stellen sind auf 4K genauer als ein Bildpunkt.
        var rounded = Bindings.Select(b => b with { X = Round(b.X), Y = Round(b.Y), ToX = b.ToX is { } x ? Round(x) : null, ToY = b.ToY is { } y ? Round(y) : null });
        var json = new JsonObject
        {
            ["Format"] = Format, ["Version"] = Version, ["Package"] = Package, ["Game"] = CleanName(Game),
            ["Bindings"] = JsonSerializer.SerializeToNode(rounded, ControlStore.Json),
        };
        if (Author is not null) json["Author"] = Author;
        return json;

        static double Round(double value) => Math.Round(value, 4);
    }

    /// <exception cref="InvalidDataException">Mit einer Meldung für den Nutzer.</exception>
    public static SharedControls Read(string text)
    {
        try { return Read(JsonSerializer.Deserialize<JsonElement>(text)); }
        catch (JsonException) { throw new InvalidDataException(T("Das ist keine Belegung von Andromedock.")); }
    }

    public static SharedControls ReadFile(string path)
        => new FileInfo(path).Length <= MaxFileBytes ? Read(File.ReadAllText(path)) : throw new InvalidDataException(T("Das ist keine Belegung von Andromedock."));

    private static SharedControls Read(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object || Text(json, "Format") != Format || !json.TryGetProperty("Version", out var number)
            || number.ValueKind != JsonValueKind.Number || !number.TryGetInt32(out int version))
            throw new InvalidDataException(T("Das ist keine Belegung von Andromedock."));
        if (version > Version) throw new InvalidDataException(T("Diese Belegung stammt aus einer neueren Version. Aktualisiere zuerst Andromedock."));
        string? package = Text(json, "Package"), author = Text(json, "Author");
        var bindings = json.TryGetProperty("Bindings", out var list) ? ControlStore.Read(list) : [];
        if (package is null || !ApkReader.IsValidPackageName(package) || bindings.Count == 0)
            throw new InvalidDataException(T("Diese Belegung ist leer oder beschädigt."));
        string name = CleanName(Text(json, "Game") ?? "");
        return new SharedControls(package, name.Length > 0 ? name : package, bindings, author is not null && Login().IsMatch(author) ? author : null);
    }

    /// <summary>Unlesbare Einträge fallen weg, damit einer nicht die ganze Liste sperrt.</summary>
    public static IReadOnlyList<SharedControls> ReadList(string text)
    {
        var result = new List<SharedControls>();
        JsonElement list;
        try { list = JsonSerializer.Deserialize<JsonElement>(text); }
        catch (JsonException) { return result; }
        if (list.ValueKind != JsonValueKind.Array) return result;
        foreach (var item in list.EnumerateArray())
        {
            try { result.Add(Read(item)); }
            catch (InvalidDataException) { }
        }
        return result;
    }

    /// <summary>Je Spiel und Einsender gibt es einen Eintrag, ein neuer ersetzt den alten.</summary>
    public static string AddToList(string list, SharedControls entry)
    {
        var entries = ReadList(list).Where(e => (e.Package, e.Author) != (entry.Package, entry.Author)).Append(entry)
            .OrderBy(e => e.Package, StringComparer.Ordinal).ThenBy(e => e.Author, StringComparer.Ordinal);
        return new JsonArray([.. entries.Select(e => (JsonNode)e.ToJson())]).ToJsonString(new JsonSerializerOptions(ControlStore.Json) { WriteIndented = true }) + "\n";
    }

    /// <summary>Öffnet bei GitHub eine ausgefüllte Einsendung. Abschicken muss sie der Nutzer.</summary>
    /// <returns>null, wenn sie für eine Adresse zu lang ist. Dann gehört Submission in die Zwischenablage.</returns>
    public string? SubmissionLink()
    {
        string link = EmptySubmissionLink() + $"&body={Uri.EscapeDataString(Submission())}";
        return link.Length <= MaxLink ? link : null;
    }

    public string EmptySubmissionLink() => $"{Submissions}?title={Uri.EscapeDataString($"Belegung: {CleanName(Game)}")}";

    public string Submission() => $"{T("Meine Belegung für die Liste in Andromedock:")}\n\n```json\n{Write(indented: false)}\n```\n";

    /// <summary>Liest eine angenommene Einsendung.</summary>
    /// <param name="body">Text der Einsendung bei GitHub.</param>
    /// <param name="author">Name des Einsenders bei GitHub. Eine Angabe in der Datei selbst zählt nicht.</param>
    public static SharedControls FromSubmission(string body, string author)
    {
        if (body.Length > MaxFileBytes || CodeBlock().Match(body) is not { Success: true } match) throw new InvalidDataException(T("Das ist keine Belegung von Andromedock."));
        if (!Login().IsMatch(author)) throw new InvalidDataException(author);
        return Read(match.Groups[1].Value) with { Author = author };
    }

    private static string? Text(JsonElement json, string name) => json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string CleanName(string name)
    {
        // Ohne Steuerzeichen und Zeichen, die Text rückwärts laufen lassen. Rune statt char, damit Emojis ganz bleiben.
        var runes = name.EnumerateRunes().Where(r => System.Text.Rune.GetUnicodeCategory(r) is not (System.Globalization.UnicodeCategory.Control
            or System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator));
        return string.Concat(runes.Take(MaxName)).Replace("`", "'").Trim();
    }

    [GeneratedRegex(@"```(?:json)?\s*(\{.*?\})\s*```", RegexOptions.Singleline)]
    private static partial Regex CodeBlock();

    [GeneratedRegex(@"\A[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})\z")]
    private static partial Regex Login();
}
