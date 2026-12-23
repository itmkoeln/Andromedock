using System.IO.Compression;
using System.Text.RegularExpressions;
using Andromedock.Core.Apk;

namespace Andromedock.Core.Play;

/// <summary>Stellt die Dateien für adb bereit und räumt entpackte Teile danach wieder auf.</summary>
internal sealed partial class PackageFiles : IDisposable
{
    private readonly string? _temp;

    public IReadOnlyList<string> Apks { get; }
    public IReadOnlyList<string> Obbs { get; }

    private PackageFiles(IReadOnlyList<string> apks, IReadOnlyList<string> obbs, string? temp)
        => (Apks, Obbs, _temp) = (apks, obbs, temp);

    public static PackageFiles Prepare(ApkInfo app)
    {
        if (!app.IsBundle) return new PackageFiles([app.FilePath], [], null);

        string temp = Directory.CreateTempSubdirectory("andromedock-").FullName;
        try
        {
            string? abi = app.Abis.Contains("x86_64") ? "x86_64" : app.Abis.Contains("arm64-v8a") ? "arm64_v8a"
                : app.Abis.Contains("x86") ? "x86" : app.Abis.Contains("armeabi-v7a") ? "armeabi_v7a" : null;
            var apks = new List<string>();
            var obbs = new List<string>();
            var splits = new HashSet<string>();
            using var zip = ZipFile.OpenRead(app.FilePath);

            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.EndsWith(".obb", StringComparison.OrdinalIgnoreCase))
                {
                    // Der Name wird auf beiden Seiten zum Dateipfad, also nur harmlose Zeichen zulassen.
                    if (!ObbName().IsMatch(entry.Name)) continue;
                    string obb = Path.Combine(temp, entry.Name);
                    entry.ExtractToFile(obb, overwrite: true);
                    obbs.Add(obb);
                    continue;
                }
                if (!entry.FullName.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)
                    || entry.FullName.StartsWith("standalones/", StringComparison.Ordinal)) continue;

                string file = Path.Combine(temp, $"{apks.Count + splits.Count}.apk");
                entry.ExtractToFile(file, overwrite: true);
                if (ApkReader.ReadSplitName(file) is not { } split) continue;
                string? splitAbi = AbiSuffix().Match(split).Groups[1].Value is { Length: > 0 } found ? found : null;
                if (splitAbi is not null && abi is not null && splitAbi != abi) continue;
                if (splits.Add(split)) apks.Add(file);
            }
            return new PackageFiles(apks, obbs, temp);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    public void Dispose() { if (_temp is not null) TryDelete(_temp); }

    private static void TryDelete(string directory)
    {
        try { Directory.Delete(directory, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    [GeneratedRegex(@"\A[\w.-]+\.obb\z")]
    private static partial Regex ObbName();

    [GeneratedRegex(@"config\.(x86_64|x86|arm64_v8a|armeabi_v7a|armeabi)$")]
    private static partial Regex AbiSuffix();
}
