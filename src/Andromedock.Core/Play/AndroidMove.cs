using System.Diagnostics;

namespace Andromedock.Core.Play;

/// <summary>
/// Verschiebt Emulator, Android und Sicherungen auf ein anderes Laufwerk. Am alten Ort bleibt je Ordner eine Verknüpfung (Junction).
/// So ändert sich kein Pfad, und auch eine ältere Version von Andromedock findet alles wieder.
/// Der alte Stand wird erst gelöscht, wenn Android am neuen Ort einmal gestartet ist.
/// </summary>
/// <param name="home">Ordner von Andromedock mit sdk, avd und backups.</param>
public sealed class AndroidMove(string home)
{
    public const string FolderName = "Andromedock-Android";
    private const string OldSuffix = ".umzug-alt", OldList = "umzug-alt.txt";
    private const long Reserve = 5L << 30;
    private static readonly string[] Parts = ["sdk", "avd", "backups"];

    public static AndroidMove Default => new(Path.GetDirectoryName(AppSettings.DefaultPath)!);

    /// <summary>Wo Android wirklich liegt.</summary>
    public string Place => Real(Path.Combine(home, "avd")) is var avd && Directory.Exists(avd) ? Path.GetDirectoryName(avd)! : home;

    /// <summary>false, wenn das Laufwerk mit Android gerade fehlt.</summary>
    public bool IsReachable => Parts.All(p => Link(Path.Combine(home, p)) is not { } target || Directory.Exists(target));

    public long Bytes => Parts.Select(p => Real(Path.Combine(home, p))).Where(Directory.Exists).Sum(p => Files(p).Sum(f => f.Length));

    /// <summary>Laufwerk, auf dem ein Pfad wirklich liegt, auch hinter einer Verknüpfung.</summary>
    /// <returns>null bei Netzwerkordnern.</returns>
    public static DriveInfo? DriveOf(string path)
    {
        path = Path.GetFullPath(path);
        for (string? part = path; part is not null; part = Path.GetDirectoryName(part))
            if (Link(part) is { } target) { path = Path.Combine(target, Path.GetRelativePath(part, path)); break; }
        try { return new DriveInfo(path) is { IsReady: true } drive ? drive : null; }
        catch (ArgumentException) { return null; }
    }

    /// <summary>Android muss beendet sein.</summary>
    /// <param name="folder">Vom Nutzer gewählt, darin entsteht ein eigener Unterordner.</param>
    public async Task RunAsync(string folder, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        string target = Path.Combine(Path.GetFullPath(folder), FolderName);
        Check(folder, target);
        if (!Parts.Any(p => Directory.Exists(Path.Combine(home, p)))) throw new PlayException(T("Android ist noch nicht eingerichtet, es gibt nichts zu verschieben."));
        // Immer alle: Entstünden die Sicherungen erst nach dem Umzug, lägen sie auf dem alten Laufwerk.
        foreach (string part in Parts) Directory.CreateDirectory(Path.Combine(home, part));
        var parts = Parts.ToList();
        var files = parts.SelectMany(p => Files(Real(Path.Combine(home, p))).Select(f => (Part: p, File: f))).ToList();
        long total = files.Sum(f => f.File.Length), done = 0;
        if (DriveOf(folder)?.AvailableFreeSpace < total + Reserve)
            throw new PlayException(F($"Auf dem Laufwerk ist zu wenig Platz. Android braucht dort {(total + Reserve) / 1e9:0} GB."));

        try
        {
            byte[] buffer = new byte[4 << 20];
            foreach (var (part, file) in files)
            {
                string copy = Path.Combine(target, part, Path.GetRelativePath(Real(Path.Combine(home, part)), file.FullName));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                // Ohne Schreibfreigabe: Läuft doch noch etwas, scheitert der Umzug hier statt später Daten zu verlieren.
                await using (var from = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.Asynchronous | FileOptions.SequentialScan))
                await using (var to = new FileStream(copy, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.Asynchronous))
                {
                    int read;
                    while ((read = await from.ReadAsync(buffer, cancel)) > 0)
                    {
                        await to.WriteAsync(buffer.AsMemory(0, read), cancel);
                        progress?.Report(total == 0 ? 1 : (double)(done += read) / total);
                    }
                    to.Flush(flushToDisk: true);
                    if (to.Length != file.Length) throw new IOException(T("Die Dateien haben sich während des Kopierens geändert. Versuche es noch einmal."));
                }
                File.SetLastWriteTimeUtc(copy, file.LastWriteTimeUtc);
            }
            foreach (string part in parts) Directory.CreateDirectory(Path.Combine(target, part)); // auch leere
            cancel.ThrowIfCancellationRequested();
            Swap(parts, target);
        }
        catch
        {
            TryDelete(target);
            throw;
        }
    }

    /// <summary>Nach dem ersten erfolgreichen Start am neuen Ort aufrufen: gibt den alten Platz frei.</summary>
    public void CleanUp()
    {
        string list = Path.Combine(home, OldList);
        if (!File.Exists(list)) return;
        try
        {
            var kept = new List<string>();
            foreach (string old in File.ReadAllLines(list).Where(IsOurs))
                if (Directory.Exists(old) && !TryDelete(old)) kept.Add(old);
            if (kept.Count == 0) File.Delete(list);
            else File.WriteAllLines(list, kept);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // beim nächsten Mal wieder
    }

    public bool HasOld => File.Exists(Path.Combine(home, OldList));

    /// <summary>Beim Programmstart aufrufen: macht einen mitten im Tausch unterbrochenen Umzug rückgängig.</summary>
    public void Repair()
    {
        try
        {
            foreach (string path in Parts.Select(p => Path.Combine(home, p)))
                if (Link(path) is null && !Directory.Exists(path) && Directory.Exists(path + OldSuffix)) Directory.Move(path + OldSuffix, path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private void Check(string folder, string target)
    {
        string own = Path.GetFullPath(home) + Path.DirectorySeparatorChar;
        if (!Directory.Exists(folder)) throw new PlayException(T("Diesen Ordner gibt es nicht."));
        if ((target + Path.DirectorySeparatorChar).StartsWith(own, StringComparison.OrdinalIgnoreCase)) throw new PlayException(T("Dieser Ordner gehört Andromedock selbst. Wähle einen anderen."));
        if (Directory.Exists(target)) throw new PlayException(F($"In diesem Ordner liegt schon „{FolderName}“. Wähle einen anderen."));
        // Der Emulator öffnet manche Dateien über ihren wirklichen Pfad und kommt mit Umlauten darin nicht zurecht.
        if (target.Any(c => c > 126)) throw new PlayException(T("Der Pfad enthält Umlaute oder andere Sonderzeichen, damit kommt der Emulator nicht zurecht. Wähle einen anderen Ordner."));
        if (!OperatingSystem.IsWindows()) return;
        var drive = DriveOf(folder);
        if (drive is null || drive.DriveType is not (DriveType.Fixed or DriveType.Removable)) throw new PlayException(T("Android braucht ein Laufwerk direkt am PC, ein Netzwerkordner geht nicht."));
        if (drive.DriveFormat is not ("NTFS" or "ReFS")) throw new PlayException(F($"Dieses Laufwerk ist mit {drive.DriveFormat} formatiert, Android braucht NTFS."));
    }

    /// <summary>Nur Umbenennen und Verknüpfen. Scheitert ein Schritt, kommt alles zurück an seinen Platz.</summary>
    private void Swap(List<string> parts, string target)
    {
        var undo = new Stack<Action>();
        // Zuerst aufschreiben: Fällt mittendrin der Strom aus, bleibt sonst der alte Stand für immer liegen.
        // CleanUp löscht davon nur, was nicht mehr in Benutzung ist. Ältere Reste bleiben ebenfalls bis zum ersten Start.
        string list = Path.Combine(home, OldList);
        string[] known = File.Exists(list) ? File.ReadAllLines(list) : [];
        undo.Push(() => { if (known.Length > 0) File.WriteAllLines(list, known); else File.Delete(list); });
        try
        {
            File.WriteAllLines(list, known.Concat(parts.Select(p => Path.Combine(home, p)).Select(p => Link(p) ?? p + OldSuffix)).Distinct());
            foreach (string part in parts)
            {
                string path = Path.Combine(home, part), aside = path + OldSuffix;
                if (Link(path) is { } before)
                {
                    Directory.Delete(path); // nur die Verknüpfung
                    undo.Push(() => MakeLink(path, before));
                }
                else
                {
                    if (Directory.Exists(aside)) Directory.Delete(aside, recursive: true); // Rest eines früheren Umzugs, benutzt wird der andere
                    Directory.Move(path, aside);
                    undo.Push(() => Directory.Move(aside, path));
                }
                MakeLink(path, Path.Combine(target, part));
                undo.Push(() => Directory.Delete(path));
            }
        }
        catch
        {
            while (undo.TryPop(out var step)) step();
            throw;
        }
    }

    /// <summary>In der Liste stehen nur Ordner, die der Umzug selbst angelegt hat. Etwas anderes wird nie gelöscht.</summary>
    private bool IsOurs(string path)
    {
        string name = Path.GetFileName(path), parent = Path.GetDirectoryName(path) ?? "";
        if (Link(path) is not null) return false;
        if (Parts.Any(p => name == p + OldSuffix)) return string.Equals(parent, Path.GetFullPath(home), StringComparison.OrdinalIgnoreCase);
        return Parts.Contains(name) && Path.GetFileName(parent) == FolderName && !string.Equals(Real(Path.Combine(home, name)), path, StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<FileInfo> Files(string folder) => new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories)
        .Where(f => !f.Name.EndsWith(".lock", StringComparison.Ordinal) && !f.FullName.Contains($"{Path.DirectorySeparatorChar}tmpAdbCmds{Path.DirectorySeparatorChar}"));

    private static string? Link(string path) => new DirectoryInfo(path).LinkTarget;
    private static string Real(string path) => Link(path) ?? path;

    private static void MakeLink(string path, string target)
    {
        if (!OperatingSystem.IsWindows()) { Directory.CreateSymbolicLink(path, target); return; }
        // Eine Junction braucht anders als ein Symlink keine Administratorrechte. .NET selbst kann keine anlegen.
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{path}\" \"{target}\"") { CreateNoWindow = true, UseShellExecute = false })!;
        process.WaitForExit();
        if (process.ExitCode != 0 || Link(path) is null) throw new IOException(T("Die Verknüpfung zum neuen Ort ließ sich nicht anlegen."));
    }

    private static bool TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
