using System.Globalization;

namespace Andromedock.Core.Play;

/// <param name="CpuCores">Rechenzeit des Spiels, ausgedrückt in voll ausgelasteten Kernen.</param>
public sealed record Sample(double Fps, double? CpuCores);

/// <summary>Messreihe eines Spiels unter einer Android-Version.</summary>
public sealed class TestRun(string package, string android, string render)
{
    private const int Warmup = 5;       // die ersten 10 Sekunden sind Laden und Übersetzen
    private const int MinimumCount = 15; // danach mindestens 30 Sekunden

    private readonly List<Sample> _samples = [];

    public string Package { get; } = package;
    public string Android { get; } = android;
    public string Render { get; } = render;

    public void Add(Sample sample) => _samples.Add(sample);

    private IEnumerable<Sample> Useful => _samples.Skip(Warmup);
    public bool IsComplete => Useful.Count() >= MinimumCount;
    public double Fps => Useful.Average(s => s.Fps);

    /// <summary>Was das Spiel in ruhigen Szenen erreicht. Liegt der Wert bei 30 oder 60, begrenzt es sich meist selbst.</summary>
    public double PeakFps => Useful.Select(s => s.Fps).Order().ElementAt((int)(Useful.Count() * 0.9));

    /// <summary>Die Summe über alle Kerne passt locker in die Zeit für ein Bild: Der Prozessor bremst nicht.</summary>
    private bool HasCpuReserve => CpuMsPerFrame is { } ms && ms < 700 / Fps;

    /// <summary>Prozessorzeit pro Bild. Zeigt Unterschiede auch dann, wenn beide Versionen 60 Bilder schaffen.</summary>
    public double? CpuMsPerFrame
    {
        get
        {
            var measured = Useful.Where(s => s.CpuCores is not null).ToList();
            double frames = measured.Sum(s => s.Fps);
            return frames > 0 ? measured.Sum(s => s.CpuCores!.Value) * 1000 / frames : null;
        }
    }

    public string Describe() => IsComplete
        ? $"{Android}: {Fps:0} Bilder/s (Spitze {PeakFps:0}), " + (CpuMsPerFrame is { } ms ? ms.ToString("0.0", CultureInfo.GetCultureInfo("de-DE")) + " ms Rechenzeit pro Bild" + (HasCpuReserve ? ", Prozessor hat Reserven" : "") : "Rechenzeit unbekannt")
        : $"{Android}: noch zu kurz gemessen";
}

public static class Comparison
{
    /// <summary>Vergleicht die jeweils letzte vollständige Messreihe je Android-Version bei gleicher Bildgröße.</summary>
    public static string Describe(IEnumerable<TestRun> runs, string package)
    {
        var own = runs.Where(r => r.Package == package).ToList();
        if (own.Count == 0) return "";
        var latest = own.GroupBy(r => (r.Android, r.Render)).Select(g => g.LastOrDefault(r => r.IsComplete) ?? g.Last()).ToList();
        var lines = latest.Select(r => $"{r.Describe()} ({r.Render})").ToList();

        var comparable = latest.Where(r => r.IsComplete).GroupBy(r => r.Render).LastOrDefault(g => g.Count() > 1);
        if (comparable is not null) lines.Add(Verdict([.. comparable]));
        return string.Join('\n', lines);
    }

    private static string Verdict(List<TestRun> runs)
    {
        var byFps = runs.OrderByDescending(r => r.Fps).ToList();
        if (byFps[0].Fps > byFps[1].Fps * 1.05)
            return $"{byFps[0].Android} liefert {byFps[0].Fps / byFps[1].Fps - 1:0%} mehr Bilder als {byFps[1].Android}.";

        if (runs.Any(r => r.CpuMsPerFrame is null)) return "Beide sind praktisch gleich schnell.";
        var byCpu = runs.OrderBy(r => r.CpuMsPerFrame).ToList();
        double saving = 1 - byCpu[0].CpuMsPerFrame!.Value / byCpu[1].CpuMsPerFrame!.Value;
        return saving > 0.1
            ? $"Gleiche Bildrate, aber {byCpu[0].Android} braucht {saving:0%} weniger Rechenzeit als {byCpu[1].Android}."
            : "Beide sind praktisch gleich schnell.";
    }
}
