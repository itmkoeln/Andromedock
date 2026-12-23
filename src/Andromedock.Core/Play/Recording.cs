using System.Globalization;

namespace Andromedock.Core.Play;

/// <summary>Namen für Bildschirmfotos und Videos.</summary>
public static class CaptureFiles
{
    /// <returns>Etwa "PvZ 2 2026-12-24 20-15-33.png". Vorhandene Dateien werden nie überschrieben.</returns>
    public static string PathFor(string folder, string game, DateTime now, string extension)
    {
        string name = string.Concat(game.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_')).Trim();
        if (name.Length > 60) name = name[..60].Trim();
        string start = Path.Combine(folder, $"{(name.Length > 0 ? name : "Andromedock")} {now.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture)}"), path = start + extension;
        for (int i = 2; File.Exists(path); i++) path = $"{start} ({i}){extension}";
        return path;
    }

    /// <summary>Größe des Videos: höchstens 1440 Zeilen, denn mehr können viele Grafikkarten nicht mitschreiben. Immer gerade Zahlen, das verlangt H.264.</summary>
    public static (int Width, int Height) VideoSize(int width, int height)
    {
        double scale = Math.Min(1, 1440.0 / Math.Max(1, Math.Min(width, height)));
        return (Even(width * scale), Even(height * scale));

        static int Even(double value) => Math.Max(64, (int)Math.Round(value) / 2 * 2);
    }

    public static uint Bitrate(int width, int height, int fps) => (uint)Math.Clamp(width * (double)height * fps * 0.11, 4e6, 40e6);
}

/// <summary>
/// Macht aus Tonstücken eine lückenlose Spur, die zur Uhr passt. Spielt das Spiel gerade nichts ab, schickt Windows womöglich gar nichts,
/// ohne Stille dazwischen liefe der Ton dem Bild davon.
/// </summary>
public sealed class AudioTimeline(int rate, int frameBytes)
{
    private readonly List<byte> _waiting = [];
    private long _given; // schon ausgegebene Abtastwerte

    public void Add(ReadOnlySpan<byte> data) => _waiting.AddRange(data);

    /// <param name="now">Zeit seit Beginn.</param>
    /// <param name="flush">Bis genau jetzt auffüllen, etwa am Ende einer Aufnahme.</param>
    /// <returns>Stelle des ersten Abtastwerts und die Daten, leer wenn nichts anliegt.</returns>
    public (long Start, byte[] Data) Take(TimeSpan now, bool flush = false)
    {
        long wanted = (long)(now.TotalSeconds * rate), missing = wanted - _given - _waiting.Count / frameBytes;
        int silence = 0;
        if (missing > (flush ? 0 : rate / 10)) silence = (int)(flush ? missing : missing - rate / 50); // die Lücke lag vor dem, was gerade kam
        else if (-missing > rate / 5) _waiting.RemoveRange(0, (int)-missing * frameBytes); // Uhr des Tongeräts läuft vor
        int frames = _waiting.Count / frameBytes;
        byte[] data = new byte[(silence + frames) * frameBytes];
        _waiting.CopyTo(0, data, silence * frameBytes, frames * frameBytes);
        _waiting.RemoveRange(0, frames * frameBytes);
        long start = _given;
        _given += silence + frames;
        return (start, data);
    }
}
