using System.IO;
using System.Net.Http;
using System.Windows;
using Andromedock.Core.Play;
using Andromedock.Core.Runtime;
using Andromedock.Core.Setup;

namespace Andromedock.App;

/// <summary>Einrichtung von Android und Updates von Andromedock.</summary>
public partial class MainWindow
{
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan }; // große Downloads, Stillstand erkennt AndroidInstaller

    private readonly Updater _updater = new();
    private AndroidProfile? _missing;

    private void OfferSetup(AndroidProfile profile)
    {
        _missing = profile;
        SetupButton.Content = $"{profile.Name} einrichten";
        SetupButton.Visibility = Visibility.Visible;
        SetStatus($"{profile.Name} ist noch nicht eingerichtet. Andromedock lädt es einmalig von Google.");
    }

    private async void OnSetupClick(object sender, RoutedEventArgs e)
    {
        if (_missing is not { } profile || _starting is not null) return;
        _starting = new CancellationTokenSource();
        PlayButton.IsEnabled = StoreButton.IsEnabled = AndroidBar.IsEnabled = false;
        SetupButton.Visibility = ReportButton.Visibility = Visibility.Collapsed;
        StopButton.Content = "Abbrechen";
        StopButton.Visibility = Visibility.Visible;
        bool ready = false;
        try
        {
            SetStatus("Paketliste von Google wird gelesen…");
            var installer = new AndroidInstaller(AndroidSdk.Default, Http);
            var plan = await installer.PlanAsync(profile, _starting.Token);
            if (plan.Packages.Count > 0 && new LicenseWindow(plan) { Owner = this }.ShowDialog() != true)
            {
                SetStatus("Ohne Zustimmung zur Lizenz kann Andromedock Android nicht laden.");
                return;
            }
            SetupBar.Visibility = Visibility.Visible;
            await installer.InstallAsync(plan, new Progress<SetupProgress>(p =>
            {
                SetupBar.Value = p.Fraction;
                SetStatus(p.Text);
            }), _starting.Token);
            ready = true;
        }
        catch (OperationCanceledException) { SetStatus("Einrichtung angehalten. Beim nächsten Mal geht der Download dort weiter."); }
        catch (Exception error) when (error is PlayException or IOException or HttpRequestException or UnauthorizedAccessException or InvalidDataException)
        {
            _lastError = error.Message;
            SetStatus(error is HttpRequestException ? "Google ist gerade nicht erreichbar. Prüfe deine Internetverbindung." : error.Message);
        }
        finally
        {
            _starting.Dispose();
            _starting = null;
            SetupBar.Visibility = Visibility.Collapsed;
            SetupButton.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
            ShowIdleButtons();
        }
        if (ready && _retry is { } retry) await retry();
    }

    public async Task CheckForUpdateAsync()
    {
        if (await _updater.CheckAsync() is not { } version) return;
        UpdateText.Text = $"Andromedock {version} ist da.";
        UpdateBar.Visibility = Visibility.Visible;
    }

    private async void OnUpdateClick(object sender, RoutedEventArgs e)
    {
        if (_starting is not null)
        {
            UpdateText.Text = "Gerade läuft noch etwas. Warte es ab oder brich es ab, dann lässt sich das Update installieren.";
            return;
        }
        if (_session.IsRunning)
        {
            if (MessageBox.Show(this, $"Für das Update wird {_current?.Label ?? _session.ProfileName} beendet.\n\nJetzt beenden und aktualisieren?",
                    "Andromedock", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            CloseAfterGame = false; // sonst schlösse sich die App vor dem Update
            await EndAsync("Android ist beendet.");
        }
        UpdateButton.IsEnabled = false;
        try
        {
            await _updater.DownloadAsync(percent => Dispatcher.InvokeAsync(() => UpdateText.Text = $"Update wird geladen… {percent} %"));
            if (_session.IsRunning || _starting is not null)
            {
                UpdateText.Text = "Das Update ist geladen. Klicke noch einmal, sobald du fertig bist.";
                return;
            }
            _updater.RestartIntoUpdate();
        }
        catch (Exception error) // Velopack meldet je nach Ursache sehr unterschiedliche Fehler
        {
            UpdateText.Text = $"Das Update hat nicht geklappt. {error.Message}";
        }
        finally { UpdateButton.IsEnabled = true; }
    }
}
