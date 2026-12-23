using System.Globalization;
using System.Text.RegularExpressions;
using Andromedock.Core.Apk;
using Andromedock.Core.Runtime;

namespace Andromedock.Core.Play;

/// <param name="Added">Namen der neu aufgenommenen Spiele.</param>
/// <param name="Changed">true, wenn die Startseite neu gezeichnet werden muss.</param>
public sealed record SyncResult(IReadOnlyList<string> Added, bool Changed);

/// <summary>Gleicht die Bibliothek mit den in Android installierten Apps ab, egal ob sie aus dem Play Store oder einer Datei stammen.</summary>
internal sealed partial class LibrarySync(LibraryStore library)
{
    private static readonly TimeSpan PullLimit = TimeSpan.FromMinutes(5);
    private readonly HashSet<(string, uint)> _unusable = []; // nicht alle paar Sekunden dieselbe App ohne Startbildschirm holen

    public async Task<SyncResult> RunAsync(AdbClient adb, AndroidProfile profile, CancellationToken cancel)
    {
        // "-3" lässt alles weg, was zum System gehört. Das "ok" zeigt, dass die Liste vollständig ist.
        var list = await adb.ShellAsync("pm list packages -3 --show-versioncode && echo ok", cancel);
        if (!list.Ok || !list.Output.TrimEnd().EndsWith("ok", StringComparison.Ordinal)) return new([], false);
        var installed = ParseInstalled(list.Output);

        var added = new List<string>();
        bool changed = false;
        foreach (var entry in library.Load().Where(e => e.ApiLevel == profile.ApiLevel && !installed.ContainsKey(e.App.PackageName)))
        {
            library.Remove(entry);
            changed = true;
        }
        library.ForgetHidden(profile.ApiLevel, installed.Keys);

        foreach (var (package, version) in installed)
        {
            var known = library.Find(package);
            // Dasselbe Spiel in zwei Android-Versionen: Es zählt die, in der zuletzt gespielt wurde.
            if (known is not null && (known.ApiLevel != profile.ApiLevel || (uint)known.App.VersionCode == version)) continue;
            if (library.IsHidden(package) || _unusable.Contains((package, version))) continue;
            if (await ReadAsync(adb, package, version, cancel) is not { LaunchActivity: not null } app)
            {
                _unusable.Add((package, version));
                continue;
            }
            var saved = known is null ? new LibraryEntry(app, profile.ApiLevel, DateTime.UtcNow)
                : known with { App = app with { FilePath = known.App.FilePath, IsBundle = known.App.IsBundle } };
            if (!library.TrySave(saved)) continue;
            changed = true;
            if (known is null) added.Add(app.Label);
        }
        return new(added, changed);
    }

    /// <summary>Holt nur den Hauptteil und die Bilder. Spieldaten und Programmcode liegen in anderen Teilen.</summary>
    private static async Task<ApkInfo?> ReadAsync(AdbClient adb, string package, uint version, CancellationToken cancel)
    {
        var paths = ParsePaths((await adb.ShellAsync($"pm path {package}", cancel)).Output);
        if (paths.FirstOrDefault(p => p.EndsWith("/base.apk", StringComparison.Ordinal)) is not { } main) return null;

        string temp = Directory.CreateTempSubdirectory("andromedock-").FullName;
        try
        {
            var files = new List<string>();
            foreach (string path in paths.Where(p => DensitySplit().IsMatch(p)).Prepend(main))
            {
                string file = Path.Combine(temp, $"{files.Count}.apk");
                var pulled = await adb.RunAsync(["pull", path, file], PullLimit, cancel);
                if (pulled.Ok && File.Exists(file)) files.Add(file);
                else if (files.Count == 0) return null;
            }
            var abis = paths.Select(p => AbiSplit().Match(p).Groups[1].Value).Where(a => a.Length > 0).Select(a => a == "arm64_v8a" ? "arm64-v8a" : a == "armeabi_v7a" ? "armeabi-v7a" : a);
            var app = await Task.Run(() => ApkReader.ReadInstalled(files[0], files.Skip(1).ToList(), abis), cancel);
            return app.PackageName == package ? app with { VersionCode = version } : null;
        }
        catch (ApkFormatException) { return null; }
        finally
        {
            try { Directory.Delete(temp, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    internal static Dictionary<string, uint> ParseInstalled(string list)
    {
        var found = new Dictionary<string, uint>();
        foreach (Match match in InstalledLine().Matches(list))
            if (ApkReader.IsValidPackageName(match.Groups[1].Value) && ulong.TryParse(match.Groups[2].Value, CultureInfo.InvariantCulture, out ulong version))
                found[match.Groups[1].Value] = (uint)version;
        return found;
    }

    internal static List<string> ParsePaths(string output) => [.. PathLine().Matches(output).Select(m => m.Groups[1].Value)];

    [GeneratedRegex(@"^package:(\S+) versionCode:(\d+)", RegexOptions.Multiline)]
    private static partial Regex InstalledLine();

    [GeneratedRegex(@"^package:(/data/app/[\w./~=+-]+\.apk)\s*$", RegexOptions.Multiline)]
    private static partial Regex PathLine();

    [GeneratedRegex(@"/split_config\.[a-z]+dpi\.apk$")]
    private static partial Regex DensitySplit();

    [GeneratedRegex(@"config\.(x86_64|x86|arm64_v8a|armeabi_v7a|armeabi)\.apk$")]
    private static partial Regex AbiSplit();
}
