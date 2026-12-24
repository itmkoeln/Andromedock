using System.IO;
using System.Net.Http;
using System.Windows;
using Andromedock.Core;

namespace Andromedock.App;

/// <summary>Erfahrungen anderer mit einem Spiel.</summary>
public partial class MainWindow
{
    private static readonly TimeSpan ListAge = TimeSpan.FromHours(12);
    private IReadOnlyList<GameReport> _reports = [];

    /// <summary>
    /// Lädt immer die ganze Liste, so erfährt niemand, welche Spiele hier installiert sind.
    /// Die letzte Fassung bleibt auf dem PC, damit sie auch ohne Internet da ist.
    /// </summary>
    public async Task LoadReportsAsync()
    {
        string cache = Path.Combine(Path.GetDirectoryName(AppSettings.DefaultPath)!, "kompatibilitaet.json");
        try
        {
            if (File.Exists(cache)) Use(await File.ReadAllTextAsync(cache));
            if (File.Exists(cache) && DateTime.UtcNow - File.GetLastWriteTimeUtc(cache) is { Ticks: >= 0 } age && age < ListAge) return;
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var response = await Http.GetAsync(GameReport.ListAddress, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength is > GameReport.MaxListBytes) return;
            string text = await response.Content.ReadAsStringAsync(limit.Token);
            Use(text);
            await File.WriteAllTextAsync(cache, text);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException) { } // nur eine Zugabe

        void Use(string text)
        {
            _reports = GameReport.ReadList(text);
            ShowExperience();
        }
    }

    private void ShowExperience()
    {
        ExperienceText.Text = _app is { } app ? GameReport.Describe(_reports, app.PackageName) : "";
        ExperienceText.Visibility = ExperienceText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        // Wer noch nicht gespielt hat, kann noch nichts sagen.
        ExperienceButton.Visibility = !IsLocked && _app is { } known && _library.Find(known.PackageName) is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnExperienceClick(object sender, RoutedEventArgs e)
    {
        if (_app is not { } app || _library.Find(app.PackageName) is not { } entry) return;
        var report = new GameReport(app.PackageName, app.Label, GameResult.Good, entry.ApiLevel, GameReport.MakerOf(HardwareInfo.Describe()), Updater.CurrentVersion, "", Today);
        new ExperienceWindow(report, entry.Profile.Name) { Owner = this }.ShowDialog();
    }
}
