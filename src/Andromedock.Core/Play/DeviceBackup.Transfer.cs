using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Andromedock.Core.Play;

/// <summary>Eine Sicherung als einzelne Datei mitnehmen und auf einem anderen PC einlesen. Was darin steht, gilt als fremd und wird geprüft.</summary>
public sealed partial class DeviceBackup
{
    public const string Extension = ".andromedock";
    private const string Format = "andromedock-sicherung", ContentsFile = "andromedock.json";
    private const int FormatVersion = 1, MaxContentsBytes = 4 * 1024 * 1024, MaxFiles = 5000;
    /// <summary>Beschreiben diesen PC. Der andere hat seine eigene config.ini, die übrigen legt der Emulator neu an.</summary>
    private static readonly string[] LocalFiles = [InfoFile, LastRun.FileName, "config.ini", "hardware-qemu.ini", "hardware-qemu.ini.lock", "emu-launch-params.txt"];

    private sealed record PackedFile(string Name, long Bytes, string Sha256);
    private sealed record Contents(string Format, int Version, int ApiLevel, DateTime Created, PackedFile[] Files);

    /// <summary>Vorschlag für den Dateinamen.</summary>
    public string FileNameOf(Backup backup) => FormattableString.Invariant($"Andromedock {profile.Name} {backup.Created:yyyy-MM-dd}{Extension}");

    /// <summary>Android darf dabei weiterlaufen, denn gepackt wird die Sicherung.</summary>
    public async Task ExportAsync(Backup backup, string file, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var files = Files(backup.Folder).Where(f => !LocalFiles.Contains(Path.GetRelativePath(backup.Folder, f.FullName))).ToList();
        long total = files.Sum(f => f.Length);
        CheckSpace(Path.GetDirectoryName(Path.GetFullPath(file))!, total, total);
        string temp = file + Unfinished;
        // Hält die Sicherung fest: Solange diese Datei offen ist, kann sie auch das zweite Fenster nicht aufräumen.
        await using var hold = new FileStream(Path.Combine(backup.Folder, DataFile), FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            await using (var output = new FileStream(temp, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                var packed = new List<PackedFile>();
                var report = Counter(progress, total);
                using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
                {
                    foreach (var source in files)
                    {
                        string name = Path.GetRelativePath(backup.Folder, source.FullName).Replace('\\', '/');
                        await using var from = new FileStream(source.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.Asynchronous | FileOptions.SequentialScan);
                        // Verschlüsseltes lässt sich nicht verkleinern, Packen kostete nur Zeit.
                        await using var to = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
                        var (bytes, hash) = await CopyAsync(from, to, long.MaxValue, report, cancel);
                        packed.Add(new PackedFile(name, bytes, hash));
                    }
                    // Zuletzt: Fehlt sie, ist die Datei unvollständig.
                    await using var contents = zip.CreateEntry(ContentsFile).Open();
                    await JsonSerializer.SerializeAsync(contents, new Contents(Format, FormatVersion, profile.ApiLevel, backup.Created, [.. packed]), Json, cancel);
                }
                output.Flush(flushToDisk: true);
            }
            File.Move(temp, file, overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>Legt den Inhalt als Sicherung ab. In Android ändert sich erst etwas, wenn man sie zurückspielt.</summary>
    public async Task<Backup> ImportAsync(string file, DateTime now, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        try
        {
            using var zip = ZipFile.OpenRead(file);
            var contents = await ReadContentsAsync(zip, cancel);
            if (contents.ApiLevel != profile.ApiLevel)
                throw new PlayException(Runtime.AndroidProfile.All.FirstOrDefault(p => p.ApiLevel == contents.ApiLevel) is { } other
                    ? F($"Diese Datei gehört zu {other.Name}. Wähle das zuerst unten in der Bibliothek und öffne dann wieder „Sicherungen“.")
                    : T("Diese Datei gehört zu einem Android, das Andromedock nicht kennt."));
            // Das Gerät selbst muss es hier schon geben, denn seine Einstellungen passen zu diesem PC.
            if (!File.Exists(sdk.AvdConfig(profile)))
                throw new PlayException(F($"{profile.Name} ist auf diesem PC noch nicht eingerichtet. Öffne einmal den Android-Desktop und lies die Datei danach ein."));
            if (target is not null && !Directory.Exists(target))
                throw new PlayException(F($"Der Ordner für Sicherungen ist nicht da: {target}. Schließ das Laufwerk an oder wähle einen anderen Ort."));

            long total = contents.Files.Sum(f => f.Bytes);
            string folder = NewFolder(Home, now), temp = folder + Unfinished;
            try
            {
                Directory.CreateDirectory(temp);
                CheckSpace(temp, total, contents.Files.Max(f => f.Bytes));
                var report = Counter(progress, total);
                foreach (var packed in contents.Files)
                {
                    string path = Path.Combine([temp, .. packed.Name.Split('/')]);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    await using var from = (zip.GetEntry(packed.Name) ?? throw new InvalidDataException(packed.Name)).Open();
                    await using var to = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.Asynchronous);
                    var (bytes, hash) = await CopyAsync(from, to, packed.Bytes, report, cancel);
                    if (bytes != packed.Bytes || hash != packed.Sha256) throw new InvalidDataException(packed.Name);
                    to.Flush(flushToDisk: true);
                }
                File.Copy(sdk.AvdConfig(profile), Path.Combine(temp, "config.ini"));
                Relocate(temp, foreign: true);
                var backup = new Backup(folder, contents.Created, total, BackupKind.Imported);
                WriteInfo(temp, backup);
                Directory.Move(temp, folder);
                return backup;
            }
            catch { TryDelete(temp); throw; }
        }
        catch (Exception e) when (e is InvalidDataException or JsonException or EndOfStreamException) { throw new PlayException(T("Diese Datei ist beschädigt oder keine Sicherung von Andromedock.")); }
    }

    private static async Task<Contents> ReadContentsAsync(ZipArchive zip, CancellationToken cancel)
    {
        if (zip.GetEntry(ContentsFile) is not { Length: <= MaxContentsBytes } entry) throw new InvalidDataException(ContentsFile);
        byte[] text = new byte[entry.Length];
        await using (var stream = entry.Open()) await stream.ReadExactlyAsync(text, cancel);
        var contents = JsonSerializer.Deserialize<Contents>(text, Json);
        if (contents is not { Format: Format }) throw new InvalidDataException(ContentsFile);
        if (contents.Version > FormatVersion) throw new PlayException(T("Diese Datei stammt aus einer neueren Version. Aktualisiere zuerst Andromedock."));
        bool valid = contents.Created != default && contents.Files is { Length: > 0 and <= MaxFiles } files && files.All(f => f is { Bytes: >= 0 and < 1L << 40, Sha256: not null } && IsSafe(f.Name))
            && files.DistinctBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Count() == files.Length && files.Any(f => f.Name == DataFile);
        return valid ? contents : throw new InvalidDataException(ContentsFile);
    }

    /// <summary>Kein Name darf aus dem Ordner der Sicherung hinausführen oder eine unserer eigenen Dateien ersetzen.</summary>
    internal static bool IsSafe(string? name) => name is { Length: <= 200 } && SafeName().IsMatch(name) && !LocalFiles.Contains(name, StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"\A[A-Za-z0-9_\-][A-Za-z0-9_\-.]*(/[A-Za-z0-9_\-][A-Za-z0-9_\-.]*)*(?<!\.)\z")]
    private static partial Regex SafeName();

    /// <summary>
    /// Trägt in alle Platten ein, wo ihre Vorlagen auf diesem PC liegen. Meist nennt der Emulator nur den Dateinamen, das passt überall.
    /// Nur was einen ganzen Pfad enthält, muss sich ändern.
    /// </summary>
    /// <param name="foreign">Von einem anderen PC. Dann darf keine Platte auf etwas anderes als Teile von Android zeigen.</param>
    private void Relocate(string folder, bool foreign)
    {
        string images = sdk.PackagePath(profile.SystemImage);
        foreach (var disk in Files(folder))
        {
            if (foreign && Qcow2.HasExternalData(disk.FullName)) throw new InvalidDataException(disk.Name);
            string? old = null;
            try { old = Qcow2.BackingOf(disk.FullName); }
            catch (InvalidDataException) when (!foreign) { } // eine eigene Sicherung im Zweifel unverändert zurückspielen
            if (old is null) continue;
            if (!foreign && Path.IsPathRooted(old) && File.Exists(old)) continue;
            string name = old[(old.LastIndexOfAny(['/', '\\']) + 1)..];
            string? path = !SafeName().IsMatch(name) || name == disk.Name ? null
                : File.Exists(Path.Combine(folder, name)) ? name
                : File.Exists(Path.Combine(images, name)) ? Path.Combine(images, name) : null;
            if (path == old) continue;
            if (path is not null) Qcow2.SetBacking(disk.FullName, path);
            else if (foreign) throw new InvalidDataException(disk.Name);
        }
    }

    private static async Task<(long Bytes, string Hash)> CopyAsync(Stream from, Stream to, long limit, Action<int> report, CancellationToken cancel)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[1 << 20];
        long bytes = 0;
        int read;
        while ((read = await from.ReadAsync(buffer, cancel)) > 0)
        {
            if ((bytes += read) > limit) throw new InvalidDataException();
            hash.AppendData(buffer, 0, read);
            await to.WriteAsync(buffer.AsMemory(0, read), cancel);
            report(read);
        }
        return (bytes, Convert.ToHexString(hash.GetHashAndReset()));
    }

    private static Action<int> Counter(IProgress<double>? progress, long total)
    {
        long done = 0;
        return read => progress?.Report(total == 0 ? 1 : (double)(done += read) / total);
    }
}
