using System.Diagnostics;
using System.Reflection;
using Andromedock.Core;
using Velopack;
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

    /// <summary>Wer eine Vorschau installiert hat und nichts anderes wählt, bekommt weitere Vorschauen.</summary>
    public static bool IsPreviewWanted => AppSettings.Load(AppSettings.DefaultPath).UpdateChannel switch
    {
        UpdateChannel.Preview => true,
        UpdateChannel.Stable => false,
        _ => CurrentVersion.Contains('-'),
    };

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

    public void RestartIntoUpdate() => _manager!.ApplyUpdatesAndRestart(_update!);
}
