using System.Diagnostics;
using Velopack;
using Velopack.Sources;

namespace Andromedock.App;

/// <summary>Holt neue Versionen aus dem öffentlichen Release-Repo. Ohne Zutun des Nutzers wird nichts geladen oder installiert.</summary>
internal sealed class Updater
{
    private const string Releases = "https://github.com/itmkoeln/Andromedock-Releases";

    private readonly UpdateManager _manager = new(new GithubSource(Releases, null, false));
    private UpdateInfo? _update;

    /// <returns>Nummer der neuen Version oder null. Aus Visual Studio gestartet gibt es nie eine.</returns>
    public async Task<string?> CheckAsync()
    {
        if (!_manager.IsInstalled) return null;
        try
        {
            _update = await _manager.CheckForUpdatesAsync();
            return _update?.TargetFullRelease.Version.ToString();
        }
        catch (Exception e)
        {
            // Ohne Internet oder bei einer Störung bei GitHub läuft Andromedock einfach weiter.
            Debug.WriteLine(e);
            return null;
        }
    }

    public Task DownloadAsync(Action<int> percent) => _manager.DownloadUpdatesAsync(_update!, percent);

    public void RestartIntoUpdate() => _manager.ApplyUpdatesAndRestart(_update!);
}
