using System.Text.Json;

namespace Andromedock.Core.Play;

/// <summary>
/// Womit dieses Android zuletzt lief. Der Schnellstart gelingt nur mit denselben Einstellungen, und er lädt die Platte so,
/// wie sie beim Speichern war. Nach einem Absturz gingen dabei alle späteren Spielstände verloren.
/// </summary>
/// <param name="Saved">Android wurde beendet und hat dabei seinen Zustand gespeichert. false auch, solange es läuft.</param>
internal sealed record LastRun(HardwarePlan Plan, bool Saved)
{
    public const string FileName = "letzter-lauf.json";

    /// <summary>Braucht dieser Start länger, weil sich etwas geändert hat? Der Ton spielt dafür keine Rolle.</summary>
    public bool Fits(HardwarePlan plan) => Saved && Plan with { Sound = plan.Sound } == plan;

    public static LastRun? Load(string device)
    {
        try { return JsonSerializer.Deserialize<LastRun>(File.ReadAllText(Path.Combine(device, FileName))) is { Plan: not null } run ? run : null; }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; } // noch nie oder nur mit einer älteren Version
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return Unknown; }
    }

    public void Save(string device) => File.WriteAllText(Path.Combine(device, FileName), JsonSerializer.Serialize(this));

    /// <summary>Die Angabe ist beschädigt, etwa nach einem Stromausfall.</summary>
    private static LastRun Unknown => new(new HardwarePlan(0, 0, 0, 0, 0), false);
}
