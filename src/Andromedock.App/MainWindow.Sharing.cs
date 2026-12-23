using System.IO;
using System.Net.Http;
using System.Windows;
using Andromedock.Core.Play;

namespace Andromedock.App;

/// <summary>Belegungen als Datei und aus der öffentlichen Liste.</summary>
public partial class MainWindow
{
    private void OnMappingsClick(object sender, RoutedEventArgs e)
    {
        if (_app is not { } app) return;
        new SharingWindow(new SharedControls(app.PackageName, app.Label, _controls.Load(app.PackageName)), LoadMappingsAsync, shared => TakeOver(shared)) { Owner = this }.ShowDialog();
    }

    /// <summary>Lädt immer die ganze Liste. So erfährt niemand, um welches Spiel es geht.</summary>
    private static async Task<IReadOnlyList<SharedControls>> LoadMappingsAsync()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var response = await Http.GetAsync(SharedControls.ListAddress, HttpCompletionOption.ResponseHeadersRead, limit.Token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is > SharedControls.MaxListBytes) throw new IOException(T("Die Liste ist zu groß."));
        return SharedControls.ReadList(await response.Content.ReadAsStringAsync(limit.Token));
    }

    private void OpenMapping(string path)
    {
        if (StartView.Visibility == Visibility.Visible) ShowHome();
        try
        {
            if (!TakeOver(SharedControls.ReadFile(path))) return;
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, e.Message, "Andromedock", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Speichert eine fremde Belegung nach Rückfrage. Ein laufendes Spiel nutzt sie sofort.</summary>
    private bool TakeOver(SharedControls shared)
    {
        string question = F($"Belegung für {shared.Game} mit {shared.Bindings.Count} Einträgen übernehmen?");
        if (_controls.Load(shared.Package).Count > 0) question += "\n\n" + T("Deine bisherige Belegung für dieses Spiel wird ersetzt. Speichere sie vorher als Datei, wenn du sie behalten willst.");
        var owner = OwnedWindows.OfType<SharingWindow>().FirstOrDefault() as Window ?? this;
        if (MessageBox.Show(owner, question, "Andromedock", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes) return false;
        _editor?.Close(); // sonst überschriebe die offene Bearbeitung alles wieder
        if (!_controls.TrySave(shared.Package, shared.Bindings))
        {
            MessageBox.Show(owner, T("Die Tastenbelegung ließ sich nicht speichern."), "Andromedock", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        if (_current?.PackageName == shared.Package) UseControls();
        return true;
    }
}
