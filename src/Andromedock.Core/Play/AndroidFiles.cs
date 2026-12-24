using System.Globalization;

namespace Andromedock.Core.Play;

/// <param name="Path">Vollständiger Pfad in Android.</param>
public sealed record AndroidFile(string Path, long Bytes, DateTime Modified)
{
    public string Name => Path[(Path.LastIndexOf('/') + 1)..];

    /// <summary>Ein Name, den Windows annimmt. Android erlaubt mehr Zeichen, und der Name stammt aus fremder Hand.</summary>
    public string WindowsName
    {
        get
        {
            string name = string.Concat(Name.Select(c => c < 32 || "\\/:*?\"<>|".Contains(c) ? '_' : c)).TrimEnd('.', ' ');
            string stem = name.Split('.')[0].Trim().ToUpperInvariant();
            bool reserved = stem is "CON" or "PRN" or "AUX" or "NUL" || (stem.Length == 4 && stem[..3] is "COM" or "LPT" && char.IsAsciiDigit(stem[3]));
            return name.Length == 0 ? "Datei" : reserved ? "_" + name : name;
        }
    }
}

/// <summary>
/// Tauscht Dateien mit den gemeinsamen Ordnern von Android aus, also Downloads, Bilder und Videos.
/// An die Daten einzelner Spiele kommt man so nicht heran, Android schützt sie voreinander.
/// </summary>
internal static class AndroidFiles
{
    public const string Inbox = "/sdcard/Download";
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(30);

    public static async Task<IReadOnlyList<AndroidFile>> ListAsync(AdbClient adb, CancellationToken cancel)
    {
        // Das "ok" zeigt, dass die Liste vollständig ist. Fehlende Ordner sind kein Fehler.
        var result = await adb.ShellAsync($"find {Inbox} /sdcard/Pictures /sdcard/DCIM /sdcard/Movies -type f -exec stat -c '%s %Y %n' {{}} + 2>/dev/null; echo ok", cancel);
        if (!result.Output.TrimEnd().EndsWith("ok", StringComparison.Ordinal)) throw new PlayException(T("Android antwortet gerade nicht."));
        return Parse(result.Output);
    }

    internal static IReadOnlyList<AndroidFile> Parse(string output)
    {
        var files = new List<AndroidFile>();
        foreach (string line in output.Split('\n'))
        {
            string[] parts = line.TrimEnd('\r').Split(' ', 3);
            if (parts.Length != 3 || !long.TryParse(parts[0], CultureInfo.InvariantCulture, out long bytes) || !long.TryParse(parts[1], CultureInfo.InvariantCulture, out long seconds)
                || seconds is < 0 or > 253402300799 || !parts[2].StartsWith("/sdcard/", StringComparison.Ordinal) || parts[2].Contains("/.", StringComparison.Ordinal)) continue; // versteckte wie .thumbnails
            files.Add(new AndroidFile(parts[2], bytes, DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime));
        }
        return [.. files.OrderByDescending(f => f.Modified)];
    }

    /// <summary>Legt Dateien in den Downloads ab. Vorhandene werden nie überschrieben.</summary>
    public static async Task SendAsync(AdbClient adb, IReadOnlyList<string> files, IProgress<string> progress, CancellationToken cancel)
    {
        var taken = (await ListAsync(adb, cancel)).Where(f => f.Path == $"{Inbox}/{f.Name}").Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < files.Count; i++)
        {
            string name = FreeName(Path.GetFileName(files[i]), taken);
            progress.Report(files.Count == 1 ? F($"{name} wird nach Android kopiert…") : F($"{name} wird nach Android kopiert… {i + 1} von {files.Count}"));
            // Der Pfad geht nicht durch die Shell von Android, Sonderzeichen sind deshalb harmlos.
            var result = await adb.RunAsync(["push", files[i], $"{Inbox}/{name}"], Limit, cancel);
            if (!result.Ok) throw new PlayException(F($"{name} ließ sich nicht kopieren. {LastLine(result.Output)}"));
            taken.Add(name);
        }
        // Sonst tauchen Bilder erst nach einem Neustart in den Apps auf. Klappt das nicht, sind die Dateien trotzdem da.
        await adb.ShellAsync("content call --method scan_volume --uri content://media --arg external_primary", cancel);
    }

    /// <summary>Holt eine Datei auf den PC. Erst die vollständige bekommt ihren richtigen Namen.</summary>
    public static async Task FetchAsync(AdbClient adb, AndroidFile file, string target, CancellationToken cancel)
    {
        string part = target + ".unfertig";
        try
        {
            var result = await adb.RunAsync(["pull", file.Path, part], Limit, cancel);
            if (!result.Ok || !File.Exists(part)) throw new PlayException(F($"{file.Name} ließ sich nicht holen. {LastLine(result.Output)}"));
            File.Move(part, target, overwrite: true);
        }
        finally { File.Delete(part); }
    }

    internal static string FreeName(string name, IReadOnlySet<string> taken)
    {
        string result = name;
        for (int i = 2; taken.Contains(result); i++) result = $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}";
        return result;
    }

    private static string LastLine(string output) => output.Trim().Split('\n')[^1].Trim();
}
