using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Andromedock.Core.Runtime;

namespace Andromedock.Core.Play;

public enum BackupKind { Manual, Weekly, BeforeRestore }

/// <param name="Folder">Ordner der Sicherung.</param>
/// <param name="Created">Ortszeit.</param>
public sealed record Backup([property: JsonIgnore] string Folder, DateTime Created, long Bytes, BackupKind Kind);

/// <summary>
/// Sichert ein ganzes Android samt Spielen, Spielständen und Google-Anmeldung. Einzelne Spiele gibt Android ohne Root nicht heraus.
/// Es sind einfache Kopien: Der Inhalt ist von Android verschlüsselt und ließe sich nicht verkleinern.
/// </summary>
public sealed class DeviceBackup(AndroidSdk sdk, AndroidProfile profile)
{
    public const int Keep = 3;
    private const string InfoFile = "sicherung.json", Unfinished = ".unfertig", DataFile = "userdata-qemu.img.qcow2";
    private const long Reserve = 2L << 30;
    private static readonly TimeSpan Week = TimeSpan.FromDays(7);
    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    private string Device => Path.GetDirectoryName(sdk.AvdConfig(profile))!;
    private string Staging => Device + ".neu";

    /// <summary>Hier liegen die Sicherungen dieser Android-Version.</summary>
    public string Home => Path.Combine(Path.GetDirectoryName(sdk.AvdHome)!, "backups", AndroidSdk.AvdName(profile));

    /// <summary>false, solange dieses Android noch nie gestartet wurde.</summary>
    public bool HasData => File.Exists(Path.Combine(Device, DataFile));

    public long DeviceBytes => HasData ? Files(Device).Sum(f => f.Length) : 0;

    /// <summary>Neueste zuerst. Unfertige oder beschädigte Sicherungen fehlen.</summary>
    public IReadOnlyList<Backup> List()
    {
        if (!Directory.Exists(Home)) return [];
        return [.. Directory.EnumerateDirectories(Home).Select(Read).OfType<Backup>().OrderByDescending(b => b.Created)];
    }

    public bool IsWeeklyDue(DateTime now) => HasData && !List().Any(b => b.Kind != BackupKind.BeforeRestore && now - b.Created < Week);

    /// <summary>Behält danach nur die neuesten Sicherungen. Android muss beendet sein.</summary>
    public async Task<Backup> CreateAsync(BackupKind kind, DateTime now, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        if (!HasData) throw new PlayException(F($"{profile.Name} wurde noch nie gestartet, es gibt nichts zu sichern."));
        await WaitUntilStoppedAsync(cancel);
        string folder = NewFolder(now), temp = folder + Unfinished;
        try
        {
            long bytes = await CopyAsync(Device, temp, progress, cancel);
            var backup = new Backup(folder, now, bytes, kind);
            WriteInfo(temp, backup);
            Directory.Move(temp, folder);
            foreach (var old in List().Skip(Keep)) TryDelete(old.Folder);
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
        }
        catch { TryDelete(Staging); throw; }

        // Ab hier nur noch Umbenennen. Bricht es dazwischen ab, bringt Repair den neuen Stand an seinen Platz.
        if (Directory.Exists(Device))
        {
            // Der Schnellstart-Zustand gehört zum alten Stand und wäre in der Sicherung nur Ballast.
            Delete(Path.Combine(Device, "snapshots"));
            if (HasData)
            {
                string previous = NewFolder(now);
                Directory.CreateDirectory(Home);
                WriteInfo(Device, new Backup(previous, now, DeviceBytes, BackupKind.BeforeRestore));
                Directory.Move(Device, previous);
            }
            else Delete(Device);
        }
        Directory.Move(Staging, Device);
    }

    public void Remove(Backup backup) => Delete(backup.Folder);

    /// <summary>Beim Programmstart aufrufen: beendet ein Zurückspielen, das mitten im Tausch unterbrochen wurde.</summary>
    public void Repair()
    {
        try
        {
            if (!Directory.Exists(Device) && Directory.Exists(Staging)) Directory.Move(Staging, Device);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Nach dem Beenden läuft der Prozess des Emulators noch einen Moment nach.</summary>
    private async Task WaitUntilStoppedAsync(CancellationToken cancel)
    {
        for (int i = 0; ; i++)
        {
            bool running = false;
            EmulatorProcesses.ForEach(sdk.Root, _ => running = true);
            if (!running) return;
            if (i == 20) throw new PlayException(T("Android läuft noch. Beende es zuerst."));
            await Task.Delay(500, cancel);
        }
    }

    private static async Task<long> CopyAsync(string from, string to, IProgress<double>? progress, CancellationToken cancel)
    {
        var files = Files(from).ToList();
        long total = files.Sum(f => f.Length), done = 0;
        Directory.CreateDirectory(to);
        if (new DriveInfo(Path.GetFullPath(to)).AvailableFreeSpace < total + Reserve)
            throw new PlayException(F($"Auf dem Laufwerk ist zu wenig Platz. Die Kopie braucht {total / 1e9:0.0} GB."));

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

    /// <summary>
    /// Alles außer dem Schnellstart-Zustand. Der ist mehrere Gigabyte groß, und Android startet ohne ihn einfach normal.
    /// </summary>
    private static IEnumerable<FileInfo> Files(string folder) => new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories)
        .Where(f => Path.GetRelativePath(folder, f.FullName).Split(Path.DirectorySeparatorChar)[0] is var top
                    && top is not ("snapshots" or "tmpAdbCmds") && !top.EndsWith(".lock", StringComparison.Ordinal));

    private string NewFolder(DateTime now)
    {
        string path = Path.Combine(Home, now.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture)), free = path;
        for (int i = 2; Directory.Exists(free); i++) free = $"{path} ({i})";
        return free;
    }

    private static Backup? Read(string folder)
    {
        if (folder.EndsWith(Unfinished, StringComparison.Ordinal) || !File.Exists(Path.Combine(folder, DataFile))) return null;
        try { return JsonSerializer.Deserialize<Backup>(File.ReadAllText(Path.Combine(folder, InfoFile)), Json) is { } backup ? backup with { Folder = folder } : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private static void WriteInfo(string folder, Backup backup) => File.WriteAllText(Path.Combine(folder, InfoFile), JsonSerializer.Serialize(backup, Json));

    /// <summary>Reste abgebrochener Sicherungen, etwa nach einem Stromausfall.</summary>
    private void CleanUp()
    {
        foreach (string folder in Directory.EnumerateDirectories(Home, "*" + Unfinished)) TryDelete(folder);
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
