using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Andromedock.Core.Apk;
using Andromedock.Core.Runtime;

namespace Andromedock.Core;

public enum GameResult { Good, Limited, Broken }

/// <summary>Erfahrung eines Nutzers mit einem Spiel. Enthält vom PC nur den Hersteller der Grafikkarte.</summary>
/// <param name="Author">Name bei GitHub, erst in der Liste.</param>
public sealed record GameReport(string Package, string Game, GameResult Result, int ApiLevel, string Graphics, string AppVersion, string Note, DateOnly Date, string? Author = null)
{
    public const string ListAddress = "https://raw.githubusercontent.com/itmkoeln/Andromedock/master/kompatibilitaet/liste.json";
    public const int MaxNote = 200, MaxListBytes = 4 * 1024 * 1024;
    private const string Format = "andromedock-kompatibilitaet";
    private const int Version = 1;
    private static readonly string[] Makers = ["NVIDIA", "AMD", "Intel"];
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <returns>Leer bei unbekannten Herstellern.</returns>
    public static string MakerOf(string graphics)
    {
        // Eine eigene Karte zählt mehr als die Grafik im Prozessor, darum steht Intel hinten.
        if (graphics.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)) return "NVIDIA";
        if (graphics.Contains("Radeon", StringComparison.OrdinalIgnoreCase) || graphics.Contains("AMD ", StringComparison.OrdinalIgnoreCase)) return "AMD";
        return graphics.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? "Intel" : "";
    }

    public string SubmissionLink() => Submissions.Link($"{T("Kompatibilität")}: {Submissions.Clean(Game, 80)}", Submissions.Wrap(T("So läuft das Spiel bei mir:"), ToJson().ToJsonString()));

    private JsonObject ToJson()
    {
        var json = new JsonObject
        {
            ["Format"] = Format, ["Version"] = Version, ["Package"] = Package, ["Game"] = Submissions.Clean(Game, 80), ["Result"] = Result.ToString(), ["ApiLevel"] = ApiLevel,
            ["Graphics"] = Graphics, ["AppVersion"] = AppVersion, ["Note"] = Submissions.Clean(Note, MaxNote), ["Date"] = Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        };
        if (Author is not null) json["Author"] = Author;
        return json;
    }

    private static GameReport? Read(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object || Submissions.Text(json, "Format") != Format
            || !json.TryGetProperty("Version", out var number) || number.ValueKind != JsonValueKind.Number || !number.TryGetInt32(out int version) || version != Version) return null;
        string? package = Submissions.Text(json, "Package"), author = Submissions.Text(json, "Author"), graphics = Submissions.Text(json, "Graphics");
        if (package is null || !ApkReader.IsValidPackageName(package) || !json.TryGetProperty("ApiLevel", out var level) || level.ValueKind != JsonValueKind.Number || !level.TryGetInt32(out int api)
            || AndroidProfile.All.All(p => p.ApiLevel != api) || !Enum.TryParse(Submissions.Text(json, "Result"), out GameResult result) || !Enum.IsDefined(result)
            || !DateOnly.TryParseExact(Submissions.Text(json, "Date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return null;
        string game = Submissions.Clean(Submissions.Text(json, "Game"), 80);
        return new GameReport(package, game.Length > 0 ? game : package, result, api, Makers.Contains(graphics) ? graphics! : "", Submissions.Clean(Submissions.Text(json, "AppVersion"), 24),
            Submissions.Clean(Submissions.Text(json, "Note"), MaxNote), date, Submissions.IsLogin(author) ? author : null);
    }

    /// <summary>Unlesbare Einträge fallen weg, damit einer nicht die ganze Liste sperrt.</summary>
    public static IReadOnlyList<GameReport> ReadList(string text)
    {
        try { return JsonSerializer.Deserialize<JsonElement>(text) is { ValueKind: JsonValueKind.Array } list ? [.. list.EnumerateArray().Select(Read).OfType<GameReport>()] : []; }
        catch (JsonException) { return []; }
    }

    /// <summary>Je Spiel, Android und Einsender gibt es einen Eintrag, ein neuer ersetzt den alten.</summary>
    /// <param name="today">Tag der Annahme. Die Angabe des Einsenders zählt nicht.</param>
    /// <returns>null, wenn die Einsendung ungültig ist.</returns>
    public static string? Accept(string list, string body, string author, DateOnly today)
    {
        if (!Submissions.IsLogin(author) || Submissions.Unwrap(body) is not { } json) return null;
        GameReport? report;
        try { report = Read(JsonSerializer.Deserialize<JsonElement>(json)); }
        catch (JsonException) { return null; }
        if (report is null) return null;
        report = report with { Author = author, Date = today };
        var all = ReadList(list).Where(r => (r.Package, r.ApiLevel, r.Author) != (report.Package, report.ApiLevel, report.Author)).Append(report)
            .OrderBy(r => r.Package, StringComparer.Ordinal).ThenBy(r => r.ApiLevel).ThenBy(r => r.Author, StringComparer.Ordinal);
        return new JsonArray([.. all.Select(r => (JsonNode)r.ToJson())]).ToJsonString(Indented) + "\n";
    }

    /// <summary>Kurze Fassung für die Seite des Spiels.</summary>
    /// <returns>Leer ohne Meldungen.</returns>
    public static string Describe(IEnumerable<GameReport> reports, string package)
    {
        var lines = reports.Where(r => r.Package == package).GroupBy(r => r.ApiLevel).OrderBy(g => g.Key).Select(group =>
        {
            string android = AndroidProfile.All.First(p => p.ApiLevel == group.Key).Name;
            var counts = group.GroupBy(r => r.Result).OrderBy(g => g.Key).Select(g => g.Key switch
            {
                GameResult.Good => F($"{g.Count()}× läuft gut"),
                GameResult.Limited => F($"{g.Count()}× mit Einschränkungen"),
                _ => F($"{g.Count()}× läuft nicht"),
            });
            string line = $"{android}: {string.Join(", ", counts)}";
            // Die neueste Bemerkung, damit man sieht, woran es hakt.
            return group.Where(r => r.Note.Length > 0).MaxBy(r => r.Date) is { } last ? $"{line}\n  » {last.Note} « ({string.Join(", ", new[] { last.Author, last.Graphics }.Where(t => !string.IsNullOrEmpty(t)))})" : line;
        }).ToList();
        return lines.Count == 0 ? "" : T("Erfahrungen anderer:") + "\n" + string.Join("\n", lines);
    }
}
