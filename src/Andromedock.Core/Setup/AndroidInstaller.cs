using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using Andromedock.Core.Play;
using Andromedock.Core.Runtime;

namespace Andromedock.Core.Setup;

/// <param name="Fraction">Gesamtfortschritt von 0 bis 1.</param>
public sealed record SetupProgress(string Text, double Fraction);

/// <summary>Was für eine Android-Version noch fehlt.</summary>
public sealed record SetupPlan(AndroidProfile Profile, IReadOnlyList<AndroidPackage> Packages)
{
    public long DownloadBytes => Packages.Sum(p => p.Size);

    /// <summary>
    /// Freier Platz, der zum Einrichten nötig ist: entpackte Dateien und 20 GB, die der Emulator beim ersten Start verlangt.
    /// Belegt wird danach deutlich weniger.
    /// </summary>
    public long DiskBytes => (long)(DownloadBytes * 2.5) + (20L << 30);

    public IReadOnlyList<string> Licenses => [.. Packages.Select(p => p.LicenseText).Distinct()];
}

/// <summary>Lädt Emulator und Android von Google und legt das virtuelle Gerät an. Braucht weder Java noch Android Studio.</summary>
public sealed class AndroidInstaller(AndroidSdk sdk, HttpClient http, Uri? repositoryRoot = null)
{
    private readonly AndroidRepository _repository = new(http, repositoryRoot);

    public async Task<SetupPlan> PlanAsync(AndroidProfile profile, CancellationToken cancel = default)
    {
        var packages = new List<AndroidPackage>();
        foreach (string path in new[] { "platform-tools", "emulator", profile.SystemImage })
            if (!sdk.HasPackage(path)) packages.Add(await _repository.FindAsync(path, cancel));
        return new SetupPlan(profile, packages);
    }

    /// <summary>Nur aufrufen, nachdem der Nutzer den Lizenzen in <see cref="SetupPlan.Licenses"/> zugestimmt hat.</summary>
    public async Task InstallAsync(SetupPlan plan, IProgress<SetupProgress> progress, CancellationToken cancel = default)
    {
        Directory.CreateDirectory(sdk.Root);
        long free = new DriveInfo(Path.GetFullPath(sdk.Root)).AvailableFreeSpace;
        if (plan.Packages.Count > 0 && free < plan.DiskBytes)
            throw new PlayException(F($"Auf dem Laufwerk sind nur {free >> 30} GB frei, nötig sind etwa {(plan.DiskBytes >> 30) + 1} GB."));

        long done = 0;
        foreach (var package in plan.Packages)
        {
            long before = done;
            string name = package.Path.StartsWith("system-images", StringComparison.Ordinal) ? plan.Profile.Name : package.Path;
            await InstallPackageAsync(package, name, bytes => (double)(before + bytes) / plan.DownloadBytes, progress, cancel);
            done += package.Size;
        }
        CreateDevice(plan.Profile);
    }

    private async Task InstallPackageAsync(AndroidPackage package, string name, Func<long, double> fraction,
        IProgress<SetupProgress> progress, CancellationToken cancel)
    {
        string downloads = Directory.CreateDirectory(Path.Combine(sdk.Root, ".download")).FullName;
        string archive = Path.Combine(downloads, package.Sha1 + ".zip"); // nach Prüfsumme benannt, so passt ein Rest immer zum Paket
        await DownloadAsync(package, archive, bytes => progress.Report(new SetupProgress(
            F($"{name} wird geladen… {bytes >> 20} von {package.Size >> 20} MB"), fraction(bytes))), cancel);

        progress.Report(new SetupProgress(F($"{name} wird geprüft und entpackt…"), fraction(package.Size)));
        await using (var file = File.OpenRead(archive))
        {
            if (!Convert.ToHexString(await SHA1.HashDataAsync(file, cancel)).Equals(package.Sha1, StringComparison.OrdinalIgnoreCase))
            {
                file.Close();
                File.Delete(archive);
                throw new PlayException(F($"Der Download von {name} ist beschädigt. Starte die Einrichtung noch einmal."));
            }
        }

        string target = sdk.PackagePath(package.Path), unpacked = Path.Combine(downloads, package.Sha1);
        DeleteDirectory(unpacked);
        await Task.Run(() => ZipFile.ExtractToDirectory(archive, unpacked), cancel);
        // Googles Archive enthalten genau einen Ordner. Erst der fertige Ordner kommt an seinen Platz.
        var content = Directory.GetDirectories(unpacked);
        if (content.Length != 1) throw new PlayException(F($"Das Paket {name} hat einen unerwarteten Aufbau."));
        DeleteDirectory(target);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        Directory.Move(content[0], target);
        DeleteDirectory(unpacked);
        File.Delete(archive);
    }

    /// <summary>Setzt einen abgebrochenen Download fort.</summary>
    private async Task DownloadAsync(AndroidPackage package, string file, Action<long> report, CancellationToken cancel)
    {
        long have = File.Exists(file) ? new FileInfo(file).Length : 0;
        if (have > package.Size) { File.Delete(file); have = 0; }
        if (have == package.Size) return;

        using var request = new HttpRequestMessage(HttpMethod.Get, package.Url);
        if (have > 0) request.Headers.Range = new RangeHeaderValue(have, null);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
        response.EnsureSuccessStatusCode();
        if (response.StatusCode != HttpStatusCode.PartialContent) have = 0;

        await using var source = await response.Content.ReadAsStreamAsync(cancel);
        await using var target = new FileStream(file, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write);
        var buffer = new byte[1 << 17];
        long reported = -1;
        while (true)
        {
            // Bricht die Verbindung still weg, soll der Download nicht ewig hängen.
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            stall.CancelAfter(TimeSpan.FromSeconds(60));
            int read;
            try { read = await source.ReadAsync(buffer, stall.Token); }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw Interrupted(); }
            if (read == 0) break;
            await target.WriteAsync(buffer.AsMemory(0, read), cancel);
            have += read;
            if (have > package.Size) throw new PlayException(T("Der Download ist größer als angekündigt und wurde abgebrochen."));
            if (have >> 20 != reported) report((reported = have >> 20) << 20);
        }
        if (have < package.Size) throw Interrupted();

        static IOException Interrupted() => new(T("Die Verbindung zu Google ist abgebrochen. Starte die Einrichtung noch einmal, sie macht dort weiter."));
    }

    public void CreateDevice(AndroidProfile profile)
    {
        string config = sdk.AvdConfig(profile), folder = Path.GetDirectoryName(config)!, name = AndroidSdk.AvdName(profile);
        if (File.Exists(config)) return;
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("avd-config.ini")!;
        using var reader = new StreamReader(stream);
        string target = profile.SystemImage.Split(';')[1];
        string image = profile.SystemImage.Replace(';', '\\') + '\\';

        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(sdk.AvdHome, name + ".ini"), $"avd.ini.encoding=UTF-8\npath={folder}\ntarget={target}\n");
        File.WriteAllText(config, reader.ReadToEnd().ReplaceLineEndings("\n") + $"image.sysdir.1={image}\ntarget={target}\n");
    }

    private static void DeleteDirectory(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
    }
}
