using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Andromedock.Core;

public enum TestVerdict { Open, Works, Fails }

/// <param name="Version">Andromedock-Version beim Eintragen. Ein Ergebnis von früher sagt über die neue Version wenig.</param>
public sealed record TestResult(TestVerdict Verdict, string Note = "", string Version = "")
{
    public TestResult() : this(TestVerdict.Open) { }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }
}

public sealed record TestStep(string Id, string Title, string HowTo);

/// <summary>Die Testrunde mit einem echten Spiel. Die Kennungen stehen in der Datei und dürfen sich nie ändern.</summary>
public sealed record TestRound
{
    public const int MaxNote = 300;

    public static string DefaultPath => Path.Combine(Path.GetDirectoryName(AppSettings.DefaultPath)!, "testrunde.json");

    public static IReadOnlyList<TestStep> Steps =>
    [
        new("spielstand", T("Spielstand bleibt"), T("Spiel kurz weiter, beende Android und starte das Spiel neu. Ist dein Fortschritt noch da?")),
        new("ton", T("Ton"), T("Hör zwei Minuten zu. Knackt, stottert oder fehlt etwas?")),
        new("steuerung", T("Tasten und Gamepad"), T("Lege in der Bedienleiste unter „Steuerung“ eine Taste auf einen Knopf im Spiel. Mit angeschlossenem Gamepad auch dort.")),
        new("vollbild", T("Vollbild und Hochskalieren"), T("Wechsle ins Vollbild und zurück. Stelle danach Hochskalieren auf FSR und die Auflösung unter die deines Monitors. Bleibt das Bild scharf und flüssig?")),
        new("aufnahme", T("Bildschirmfoto und Video"), T("Drücke im Spiel F8, dann F9 und nach zehn Sekunden noch einmal F9. Liegen Foto und Video da, das Video mit Ton?")),
        new("dateien", T("Dateien"), T("Schicke über „Dateien“ ein Foto nach Android und hole es wieder zurück.")),
        new("sicherung", T("Sicherung"), T("Lege unter „Sicherungen“ eine an und spiele sie zurück. Startet das Spiel danach mit deinem Fortschritt?")),
        new("profil", T("Zweites Profil"), T("Lege unter „Personen“ ein Profil an und wechsle hin und zurück. Hat jedes sein eigenes Android?")),
        new("zwei", T("Zwei Spiele gleichzeitig"), T("Öffne ein zweites Fenster für die andere Person und starte in beiden ein Spiel.")),
        new("wohnzimmer", T("Wohnzimmer-Modus"), T("Starte ein Spiel nur mit dem Gamepad und beende es wieder.")),
        new("umzug", T("Umzug auf ein anderes Laufwerk"), T("Erst zum Schluss und nur mit einer Sicherung an einem anderen Ort. Startet das Spiel danach noch?")),
    ];

    [JsonInclude]
    public Dictionary<string, TestResult> Results { get; private init; } = [];

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }

    public static TestRound Load(string path) => SettingsFile.Load<TestRound>(path);

    public static bool TryUpdate(string path, string step, Func<TestResult, TestResult> change)
        => SettingsFile.TryUpdate<TestRound>(path, r => r with { Results = new(r.Results ?? []) { [step] = change(r.Of(step)) } });

    public TestResult Of(string step) => Results is not null && Results.TryGetValue(step, out var result) && result is not null ? result : new();

    public int Done => Steps.Count(s => Of(s.Id).Verdict != TestVerdict.Open);

    /// <summary>Nur Eingetragenes, für den Bericht. Leer, solange nichts getestet ist.</summary>
    public string Describe(string version)
    {
        var text = new StringBuilder();
        foreach (var step in Steps)
        {
            var result = Of(step.Id);
            if (result.Verdict == TestVerdict.Open && string.IsNullOrWhiteSpace(result.Note)) continue;
            string verdict = result.Verdict switch { TestVerdict.Works => T("geht"), TestVerdict.Fails => T("geht nicht"), _ => T("offen") };
            text.Append($"{(text.Length > 0 ? "\n" : "")}{step.Title}: {verdict}");
            if (result.Version != version && !string.IsNullOrEmpty(result.Version)) text.Append(F($" (Version {result.Version})"));
            if (!string.IsNullOrWhiteSpace(result.Note)) text.Append(": " + result.Note.ReplaceLineEndings(" ").Trim());
        }
        return text.ToString();
    }
}
