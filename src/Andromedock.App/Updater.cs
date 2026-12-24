using System.Diagnostics;
using System.IO;
using System.Reflection;
using Andromedock.Core;
using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace Andromedock.App;

/// <summary>Holt neue Versionen aus dem öffentlichen Release-Repo. Ohne Zutun des Nutzers wird nichts geladen oder installiert.</summary>
internal sealed class Updater
{
    private UpdateManager? _manager;
    private UpdateInfo? _update;

    /// <summary>Etwa "0.15.0" oder "0.15.0-preview.1". Der Teil hinter "+" ist nur die Kennung des Quellcodes.</summary>
    public static string CurrentVersion { get; } =
        (typeof(Updater).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "").Split('+')[0];

    /// <summary>So heißt die App überall in Windows, auch ihre Datei. Vergeben wird der Name in tools/pack.ps1.</summary>
    public static string AppName { get; } = $"Andromedock {CurrentVersion}";

    /// <summary>Neben dem Programmordner legt jedes Update einen Starter mit der Nummer im Namen ab. Die alten bleiben sonst liegen.</summary>
    public static void RemoveOldStarters()
    {
        if (!IsInstalled || Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)) is not { } root) return;
        try
        {
            foreach (string file in Directory.GetFiles(root, "Andromedock*.exe"))
                if (Path.GetFileName(file) != Path.GetFileName(Environment.ProcessPath)) File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // beim nächsten Start wieder
    }

    /// <summary>Wer eine Vorschau installiert hat und nichts anderes wählt, bekommt weitere Vorschauen.</summary>
    public static bool IsPreviewWanted => AppSettings.Load(AppSettings.DefaultPath).UpdateChannel switch
    {
        UpdateChannel.Preview => true,
        UpdateChannel.Stable => false,
        _ => CurrentVersion.Contains('-'),
    };

    /// <summary>false bei einem Start aus dem Ordner des Quellcodes.</summary>
    public static bool IsInstalled => new UpdateManager(new GithubSource(ProblemReport.Repository, null, prerelease: false)).IsInstalled;

    /// <summary>Warum es kein Ergebnis gibt, sonst null.</summary>
    public string? Problem { get; private set; }

    /// <returns>Nummer der neuen Version oder null. Aus Visual Studio gestartet gibt es nie eine.</returns>
    public async Task<string?> CheckAsync()
    {
        Problem = null;
        try
        {
            // Vorschauen sind bei GitHub als "Pre-release" markiert. Der stabile Weg sieht sie gar nicht.
            var manager = new UpdateManager(new GithubSource(ProblemReport.Repository, null, prerelease: IsPreviewWanted));
            if (!manager.IsInstalled)
            {
                Problem = T("Diese Fassung ist nicht installiert und aktualisiert sich nicht.");
                return null;
            }
            (_update, _manager) = (await manager.CheckForUpdatesAsync(), manager);
            if (_update is null && !IsPreviewWanted)
            {
                // GitHub nennt nur die letzten zehn Veröffentlichungen. Waren das lauter Vorschauen, fehlt die stabile darin.
                manager = new UpdateManager(new SimpleWebSource($"{ProblemReport.Repository}/releases/latest/download"));
                (_update, _manager) = (await manager.CheckForUpdatesAsync(), manager);
            }
            return _update?.TargetFullRelease.Version.ToString();
        }
        catch (Exception e)
        {
            // Ohne Internet oder bei einer Störung bei GitHub läuft Andromedock einfach weiter.
            Debug.WriteLine(e);
            Problem = T("GitHub ist gerade nicht erreichbar. Versuche es später noch einmal.");
            return null;
        }
    }

    public Task DownloadAsync(Action<int> percent) => _manager!.DownloadUpdatesAsync(_update!, percent);

    public void RestartIntoUpdate()
    {
        AppSettings.TryUpdate(AppSettings.DefaultPath, s => s with { PreviousVersion = CurrentVersion, SkippedVersion = null });
        _manager!.ApplyUpdatesAndRestart(_update!);
    }

    /// <summary>Lädt die Version vor dem letzten Update und startet sie.</summary>
    /// <returns>Warum es nicht geht. Bei Erfolg endet das Programm.</returns>
    public static async Task<string> GoBackAsync(string version, Action<int> percent)
    {
        try
        {
            var source = new GithubSource(ProblemReport.Repository, null, prerelease: true);
            var manager = new UpdateManager(source);
            if (!manager.IsInstalled) return T("Diese Fassung ist nicht installiert und aktualisiert sich nicht.");
            var feed = await source.GetReleaseFeed(NullVelopackLogger.Instance, manager.AppId, "win");
            if (feed.Assets.FirstOrDefault(a => a.Type == VelopackAssetType.Full && a.Version.ToString() == version) is not { } asset)
                return F($"Version {version} gibt es bei GitHub nicht mehr.");
            var target = new UpdateInfo(asset, isDowngrade: true);
            await manager.DownloadUpdatesAsync(target, percent);
            AppSettings.TryUpdate(AppSettings.DefaultPath, s => s with { PreviousVersion = null, SkippedVersion = CurrentVersion });
            manager.ApplyUpdatesAndRestart(target);
            return "";
        }
        catch (Exception e) { return F($"Der Weg zurück hat nicht geklappt. {e.Message}"); } // Velopack meldet sehr unterschiedliche Fehler
    }
}
