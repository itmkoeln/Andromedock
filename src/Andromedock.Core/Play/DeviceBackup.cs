using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Andromedock.Core.Runtime;

namespace Andromedock.Core.Play;

public enum BackupKind { Manual, Weekly, BeforeRestore, BeforeUpdate, Imported }

/// <param name="Folder">Ordner der Sicherung.</param>
/// <param name="Created">Ortszeit.</param>
public sealed record Backup([property: JsonIgnore] string Folder, DateTime Created, long Bytes, BackupKind Kind);

/// <summary>
/// Sichert ein ganzes Android samt Spielen, Spielständen und Google-Anmeldung. Einzelne Spiele gibt Android ohne Root nicht heraus.
/// Es sind einfache Kopien: Der Inhalt ist von Android verschlüsselt und ließe sich nicht verkleinern.
/// </summary>
/// <param name="target">Vom Nutzer gewählter Ordner, etwa auf einem anderen Laufwerk. null = neben Android.</param>
public sealed partial class DeviceBackup(AndroidSdk sdk, AndroidProfile profile, string? target = null)
{
    public const int Keep = 3;
    private const int KeepBeforeRestore = 2, KeepImported = 2;
    private const string InfoFile = "sicherung.json", Unfinished = ".unfertig", DataFile = "userdata-qemu.img.qcow2", FolderFormat = "yyyy-MM-dd HH-mm-ss";
    private const long Reserve = 2L << 30;
    private static readonly TimeSpan Week = TimeSpan.FromDays(7);
    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    private string Device => Path.GetDirectoryName(sdk.AvdConfig(profile))!;
    private string Staging => Device + ".neu";
    private string Replaced => Device + ".alt";

    /// <summary>Hier landen neue Sicherungen dieser Android-Version.</summary>
    public string Home => target is null ? Local : Path.Combine(target, "Andromedock-Backups", sdk.AvdName(profile));

    /// <summary>Neben Android. Der Stand vor dem Zurückspielen bleibt immer hier, denn dorthin genügt Umbenennen.</summary>
    private string Local => Path.Combine(Path.GetDirectoryName(sdk.AvdHome)!, "backups", sdk.AvdName(profile));

    /// <summary>false, solange dieses Android noch nie gestartet wurde.</summary>
    public bool HasData => File.Exists(Path.Combine(Device, DataFile));

    public long DeviceBytes => HasData ? Files(Device).Sum(f => f.Length) : 0;

    /// <summary>Neueste zuerst. Unfertige oder beschädigte Sicherungen fehlen.</summary>
    public IReadOnlyList<Backup> List()
    {
        return [.. ListIn(Local).Concat(target is null ? [] : ListIn(Home)).OrderByDescending(b => b.Created)];
    }

    private static List<Backup> ListIn(string home)
    {
        try { return Directory.Exists(home) ? [.. Directory.EnumerateDirectories(home).Select(Read).OfType<Backup>().OrderByDescending(b => b.Created)] : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; } // Laufwerk gerade abgezogen
    }

    /// <summary>
    /// Was vor einem Update oder dem Zurückspielen von selbst entsteht oder von einem anderen PC kommt, zählt jeweils extra.
    /// Sonst verdrängte es die Sicherungen, auf die sich der Nutzer verlässt.
    /// </summary>
    private static int LimitOf(BackupKind kind) => kind switch { BackupKind.BeforeUpdate => 1, BackupKind.BeforeRestore => KeepBeforeRestore, BackupKind.Imported => KeepImported, _ => Keep };

    public bool IsWeeklyDue(DateTime now) => HasData && !List().Any(b => b.Kind is not (BackupKind.BeforeRestore or BackupKind.Imported) && now - b.Created < Week);

    /// <summary>Hat sich seit der letzten Sicherung etwas getan? Sonst wäre eine weitere nur doppelt.</summary>
    public bool HasChanged => HasData && !List().Any(b => b.Kind != BackupKind.Imported && b.Created >= File.GetLastWriteTime(Path.Combine(Device, DataFile)));

    /// <summary>Behält danach nur die neuesten Sicherungen. Android muss beendet sein.</summary>
    public async Task<Backup> CreateAsync(BackupKind kind, DateTime now, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        if (!HasData) throw new PlayException(F($"{profile.Name} wurde noch nie gestartet, es gibt nichts zu sichern."));
        if (target is not null && !Directory.Exists(target))
            throw new PlayException(F($"Der Ordner für Sicherungen ist nicht da: {target}. Schließ das Laufwerk an oder wähle einen anderen Ort."));
        await WaitUntilStoppedAsync(cancel);
        string folder = NewFolder(Home, now), temp = folder + Unfinished;
        try
        {
            long bytes = await CopyAsync(Device, temp, progress, cancel);
            var backup = new Backup(folder, now, bytes, kind);
            WriteInfo(temp, backup);
            Directory.Move(temp, folder);
            foreach (var old in ListIn(Home).GroupBy(b => b.Kind == BackupKind.Weekly ? BackupKind.Manual : b.Kind).SelectMany(g => g.Skip(LimitOf(g.Key)))) TryRemove(old);
            CleanUp();
            return backup;
        }
        catch { TryDelete(temp); throw; }
    }

    /// <summary>
    /// Spielt eine Sicherung zurück. Der bisherige Stand wird nicht gelöscht, sondern selbst zur Sicherung.
    /// </summary>
    public async Task RestoreAsync(Backup backup, DateTime now, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        await WaitUntilStoppedAsync(cancel);
        Delete(Staging);
        try
        {
            await CopyAsync(backup.Folder, Staging, progress, cancel);
            File.Delete(Path.Combine(Staging, InfoFile));
            Relocate(Staging, foreign: false); // die Sicherung liegt vielleicht auf einem Laufwerk, das zwei PCs benutzen
        }
        catch { TryDelete(Staging); throw; }
        await SwapInAsync(now, progress, cancel);
    }

    /// <summary>Setzt den fertig vorbereiteten Stand ein. Der bisherige wird zur Sicherung.</summary>
    private async Task SwapInAsync(DateTime now, IProgress<double>? progress, CancellationToken cancel)
    {
        // Ab hier nur noch Umbenennen. Bricht es dazwischen ab, bringt Repair den neuen Stand an seinen Platz.
        if (Directory.Exists(Device))
        {
            // Der Schnellstart-Zustand gehört zum alten Stand und wäre in der Sicherung nur Ballast.
            Delete(Path.Combine(Device, "snapshots"));
            if (HasData)
            {
                string previous = NewFolder(Local, now);
                Directory.CreateDirectory(Local);
                var info = new Backup(previous, now, DeviceBytes, BackupKind.BeforeRestore);
                WriteInfo(Device, info);
                try { Directory.Move(Device, previous); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await CopyAwayAsync(info, progress, cancel); }
            }
            else Delete(Device);
        }
        Directory.Move(Staging, Device);
        TryDelete(Replaced);
        // Jeder ist so groß wie das ganze Android. Einer mehr als nötig, falls das Zurückspielen selbst ein Irrtum war.
        foreach (var old in ListIn(Local).Where(b => b.Kind == BackupKind.BeforeRestore).Skip(KeepBeforeRestore)) TryRemove(old);
    }

    /// <summary>Liegen Android und seine Sicherungen auf verschiedenen Laufwerken, genügt Umbenennen nicht.</summary>
    private async Task CopyAwayAsync(Backup info, IProgress<double>? progress, CancellationToken cancel)
    {
        string temp = info.Folder + Unfinished;
        try
        {
            File.Delete(Path.Combine(Device, InfoFile));
            await CopyAsync(Device, temp, progress, cancel);
            WriteInfo(temp, info);
            Directory.Move(temp, info.Folder);
            Delete(Replaced);
            Directory.Move(Device, Replaced); // geht ganz oder gar nicht
        }
        catch
        {
            foreach (string rest in new[] { temp, info.Folder, Staging }) TryDelete(rest);
            throw;
        }
    }

    /// <summary>Löscht dieses Android samt Spielständen und allen Sicherungen.</summary>
    /// <exception cref="PlayException">Das Laufwerk mit den Sicherungen fehlt. Dann ist noch nichts gelöscht.</exception>
    public void DeleteEverything()
    {
        if (target is not null && !Directory.Exists(target))
            throw new PlayException(F($"Der Ordner für Sicherungen ist nicht da: {target}. Dort können noch Spielstände und die Google-Anmeldung liegen. Schließ das Laufwerk an oder wähle unter „Sicherungen“ einen anderen Ort."));
        Delete(Device);
        Delete(Replaced);
        Delete(Staging);
        // File.Delete scheitert, wenn schon der Ordner fehlt, etwa solange nie ein Android eingerichtet wurde.
        if (File.Exists(Path.ChangeExtension(Device, ".ini"))) File.Delete(Path.ChangeExtension(Device, ".ini"));
        Delete(Local);
        Delete(Home);
    }

    /// <summary>Erst umbenennen: Ist noch eine Datei offen, bleibt die Sicherung ganz, statt halb gelöscht in der Liste zu stehen.</summary>
    public void Remove(Backup backup)
    {
        string gone = backup.Folder + Unfinished;
        Delete(gone);
        Directory.Move(backup.Folder, gone);
        Delete(gone);
    }

    private void TryRemove(Backup backup)
    {
        try { Remove(backup); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Beim Programmstart aufrufen: beendet ein Zurückspielen, das mitten im Tausch unterbrochen wurde.</summary>
    public void Repair()
    {
        try
        {
            if (!Directory.Exists(Device) && Directory.Exists(Staging)) Directory.Move(Staging, Device);
            if (!Directory.Exists(Device)) return;
            TryDelete(Staging); // eine abgebrochene Kopie, die Sicherung selbst gibt es noch
            TryDelete(Replaced);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Unter Windows hält der Emulator seine Platte offen, solange er läuft.</summary>
    private bool IsInUse()
    {
        try
        {
            using var file = new FileStream(Path.Combine(Device, DataFile), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    /// <summary>Nach dem Beenden läuft der Prozess des Emulators noch einen Moment nach.</summary>
    private async Task WaitUntilStoppedAsync(CancellationToken cancel)
    {
        for (int i = 0; ; i++)
        {
            bool running = false;
            EmulatorProcesses.ForEach(sdk.Root, _ => running = true);
            if (!running || (OperatingSystem.IsWindows() && !IsInUse())) return; // im anderen Fenster darf eines laufen
            if (i == 20) throw new PlayException(T("Android läuft noch. Beende es zuerst."));
            await Task.Delay(500, cancel);
        }
    }

    private static async Task<long> CopyAsync(string from, string to, IProgress<double>? progress, CancellationToken cancel, Func<string, bool>? only = null)
    {
        var files = Files(from).Where(f => only is null || only(Path.GetRelativePath(from, f.FullName))).ToList();
        long total = files.Sum(f => f.Length), done = 0;
        Directory.CreateDirectory(to);
        CheckSpace(to, total, files.Count == 0 ? 0 : files.Max(f => f.Length));

        byte[] buffer = new byte[4 << 20];
        foreach (var file in files)
        {
            string target = Path.Combine(to, Path.GetRelativePath(from, file.FullName));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            // Ohne Schreibfreigabe: Hält doch noch jemand die Datei offen, scheitert das Kopieren statt Unbrauchbares zu sichern.
            await using var source = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await using var copy = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.Asynchronous);
            int read;
            while ((read = await source.ReadAsync(buffer, cancel)) > 0)
            {
                await copy.WriteAsync(buffer.AsMemory(0, read), cancel);
                done += read;
                progress?.Report(total == 0 ? 1 : (double)done / total);
            }
            copy.Flush(flushToDisk: true);
        }
        if (done != total) throw new IOException(T("Die Dateien haben sich während des Kopierens geändert. Versuche es noch einmal."));
        return total;
    }

    private static void CheckSpace(string folder, long total, long largest)
    {
        var drive = AndroidMove.DriveOf(folder);
        if (drive?.DriveFormat == "FAT32" && largest > uint.MaxValue)
            throw new PlayException(T("Dieses Laufwerk ist mit FAT32 formatiert und kann keine Dateien über 4 GB speichern. Nimm eins mit NTFS oder exFAT."));
        if (drive?.AvailableFreeSpace < total + Reserve)
            throw new PlayException(F($"Auf dem Laufwerk ist zu wenig Platz. Die Kopie braucht {total / 1e9:0.0} GB."));
    }

    /// <summary>
    /// Alles außer dem Schnellstart-Zustand. Der ist mehrere Gigabyte groß, und Android startet ohne ihn einfach normal.
    /// </summary>
    private static IEnumerable<FileInfo> Files(string folder) => new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories)
        .Where(f => Path.GetRelativePath(folder, f.FullName).Split(Path.DirectorySeparatorChar)[0] is var top
                    && top is not ("snapshots" or "tmpAdbCmds") && !top.EndsWith(".lock", StringComparison.Ordinal));

    private static string NewFolder(string home, DateTime now)
    {
        string path = Path.Combine(home, now.ToString(FolderFormat, CultureInfo.InvariantCulture)), free = path;
        for (int i = 2; Directory.Exists(free); i++) free = $"{path} ({i})";
        return free;
    }

    private static Backup? Read(string folder)
    {
        if (folder.EndsWith(Unfinished, StringComparison.Ordinal) || !File.Exists(Path.Combine(folder, DataFile))) return null;
        try
        {
            if (JsonNode.Parse(File.ReadAllText(Path.Combine(folder, InfoFile))) is JsonObject info)
            {
                // Eine Art, die erst eine neuere Version kennt, macht die Sicherung nicht unbrauchbar.
                if (!Enum.TryParse<BackupKind>($"{info["Kind"]}", out _)) info["Kind"] = nameof(BackupKind.Manual);
                if (info.Deserialize<Backup>(Json) is { } backup && backup.Created != default) return backup with { Folder = folder };
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException) { }
        // Die Beschreibung ist weg, der Inhalt aber vollständig, sonst hieße der Ordner noch unfertig. Datum aus dem Namen nehmen.
        return DateTime.TryParseExact(Path.GetFileName(folder).Split(" (")[0], FolderFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var created)
            ? new Backup(folder, created, SizeOf(folder), BackupKind.Manual) : null;
    }

    private static long SizeOf(string folder)
    {
        try { return Files(folder).Sum(f => f.Length); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static void WriteInfo(string folder, Backup backup) => File.WriteAllText(Path.Combine(folder, InfoFile), JsonSerializer.Serialize(backup, Json));

    /// <summary>Reste abgebrochener Sicherungen, etwa nach einem Stromausfall.</summary>
    private void CleanUp()
    {
        foreach (string home in new[] { Home, Local }.Distinct().Where(Directory.Exists))
            foreach (string folder in Directory.EnumerateDirectories(home, "*" + Unfinished)) TryDelete(folder);
    }

    private static void Delete(string folder)
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    private static void TryDelete(string folder)
    {
        try { Delete(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
