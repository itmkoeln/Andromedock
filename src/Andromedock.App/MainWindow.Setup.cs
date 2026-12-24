using System.IO;
using System.Net.Http;
using System.Windows;
using Andromedock.Core;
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
    private Notice? _notice;

    private void OfferSetup(AndroidProfile profile)
    {
        _missing = profile;
        SetupButton.Content = F($"{profile.Name} einrichten");
        SetupButton.Visibility = Visibility.Visible;
        SetStatus(F($"{profile.Name} ist noch nicht eingerichtet. Andromedock lädt es einmalig von Google."));
    }

    private async void OnSetupClick(object sender, RoutedEventArgs e)
    {
        if (_missing is not { } profile || _starting is not null) return;
        _starting = new CancellationTokenSource();
        if (GuideView.Visibility == Visibility.Visible) RefreshGuide();
        PlayButton.IsEnabled = StoreButton.IsEnabled = AndroidBar.IsEnabled = false;
        SetupButton.Visibility = ReportButton.Visibility = Visibility.Collapsed;
        StopButton.Content = T("Abbrechen");
        StopButton.Visibility = Visibility.Visible;
        bool ready = false;
        try
        {
            SetStatus(T("Paketliste von Google wird gelesen…"));
            var installer = new AndroidInstaller(AndroidSdk.Default, Http);
            var plan = await installer.PlanAsync(profile, _starting.Token);
            if (plan.Packages.Count > 0 && new LicenseWindow(plan) { Owner = this }.ShowDialog() != true)
            {
                SetStatus(T("Ohne Zustimmung zur Lizenz kann Andromedock Android nicht laden."));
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
        catch (OperationCanceledException) { SetStatus(T("Einrichtung angehalten. Beim nächsten Mal geht der Download dort weiter.")); }
        catch (Exception error) when (error is PlayException or IOException or HttpRequestException or UnauthorizedAccessException or InvalidDataException)
        {
            _lastError = error.Message;
            SetStatus(error is HttpRequestException ? T("Google ist gerade nicht erreichbar. Prüfe deine Internetverbindung.") : error.Message);
        }
        finally
        {
            _starting.Dispose();
            _starting = null;
            SetupBar.Visibility = Visibility.Collapsed;
            SetupButton.Visibility = ready || GuideView.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            ShowIdleButtons();
        }
        if (ready && _retry is { } retry) await retry();
    }

    /// <returns>Ergebnis für das Hilfefenster.</returns>
    public async Task<string> CheckForUpdateAsync(bool automatic = false)
    {
        string? version = await _updater.CheckAsync();
        if (automatic && version is not null && version == AppSettings.Load(AppSettings.DefaultPath).SkippedVersion) return "";
        if (version is null)
        {
            UpdateBar.Visibility = Visibility.Collapsed; // vielleicht stand dort noch eine Version des anderen Wegs
            return _updater.Problem ?? T("Du hast die neueste Version.");
        }
        UpdateText.Text = F($"Andromedock {version} ist da.");
        UpdateBar.Visibility = Visibility.Visible;
        return F($"Andromedock {version} ist da. Installieren kannst du es im Hauptfenster.");
    }

    private void OnHelpClick(object sender, RoutedEventArgs e) => new HelpWindow(() => CheckForUpdateAsync(), GoBackAsync, MoveAndroidAsync, () => OnProblemClick(this, new RoutedEventArgs()),
        ChangeLanguage, OpenTestRound) { Owner = this }.ShowDialog();

    private TestRoundWindow? _testRound;

    /// <summary>Bleibt neben dem Spiel offen. Deshalb kein Dialog und ohne Owner: Mit dem Hauptfenster verschwände es beim Spielstart.</summary>
    private void OpenTestRound()
    {
        if (_testRound is not null)
        {
            _testRound.Activate();
            return;
        }
        _testRound = new TestRoundWindow(TestRound.DefaultPath, BuildReportAsync, () => ShowReport(_testRound!));
        _testRound.Closed += (_, _) => _testRound = null;
        _testRound.Show();
    }

    private void OnProblemClick(object sender, RoutedEventArgs e) => ShowReport(this);

    private async void ShowReport(Window owner)
    {
        var window = new ReportWindow(await BuildReportAsync());
        if (owner.IsLoaded) window.Owner = owner; // inzwischen vielleicht geschlossen
        window.ShowDialog();
    }

    /// <summary>Sichert vor einem Versionswechsel jedes Android, in dem sich seit der letzten Sicherung etwas getan hat.</summary>
    /// <returns>false, wenn der Nutzer nach einem Fehler lieber nicht wechseln will.</returns>
    private async Task<bool> SecureAsync(Action<string> report)
    {
        // Startete jetzt ein Spiel, passten die kopierten Dateien nicht mehr zueinander.
        var secure = _starting = new CancellationTokenSource();
        PlayButton.IsEnabled = StoreButton.IsEnabled = AndroidBar.IsEnabled = false;
        try { return await SecureAsync(report, secure.Token); }
        catch (OperationCanceledException) { return false; } // das Fenster wird geschlossen
        finally
        {
            secure.Dispose();
            _starting = null;
            ShowIdleButtons();
        }
    }

    private async Task<bool> SecureAsync(Action<string> report, CancellationToken cancel)
    {
        foreach (var (person, profile) in People.Load(People.DefaultPath).All.SelectMany(p => AndroidProfile.All.Select(a => (p, a))))
        {
            var backups = BackupsOf(profile, person.Id);
            if (!backups.HasChanged) continue;
            try
            {
                await backups.CreateAsync(BackupKind.BeforeUpdate, DateTime.Now,
                    new Progress<double>(part => report(F($"{profile.Name} wird vorher gesichert… {part * 100:0} %"))), cancel);
            }
            catch (Exception error) when (error is PlayException or IOException or UnauthorizedAccessException)
            {
                if (MessageBox.Show(this, F($"{profile.Name} ließ sich nicht sichern. {error.Message}\n\nTrotzdem die Version wechseln?"),
                        "Andromedock", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes) continue;
                report(T("Abgebrochen, es wurde nichts verändert."));
                return false;
            }
        }
        return true;
    }

    private async Task<string> GoBackAsync(string version, Action<string> report)
    {
        if (_starting is not null || _session.IsRunning) return T("Beende zuerst Android.");
        if (OtherWindow is { } other) return other;
        if (!await SecureAsync(report)) return T("Abgebrochen, es wurde nichts verändert.");
        _reserved = true; // gleich startet das Programm neu, ein Spiel darf dabei nicht laufen
        try { return await Updater.GoBackAsync(version, percent => Dispatcher.InvokeAsync(() => report(F($"Version {version} wird geladen… {percent} %")))); }
        finally { _reserved = false; }
    }

    /// <summary>Zeigt eine Warnung des Entwicklers. Ohne Internet oder ohne Hinweis passiert nichts.</summary>
    public async Task CheckForNoticeAsync()
    {
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var response = await Http.GetAsync(Notice.Address, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength is > Notice.MaxBytes) return;
            ShowNotice(Notice.Select(await response.Content.ReadAsStringAsync(limit.Token), Updater.CurrentVersion, AppSettings.Load(AppSettings.DefaultPath).DismissedNotices.Split(' ')));
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException) { }
    }

    private void ShowNotice(Notice? notice)
    {
        _notice = notice;
        NoticeText.Text = notice?.Text ?? "";
        NoticeLink.Visibility = notice?.Link is null ? Visibility.Collapsed : Visibility.Visible;
        NoticeBar.Visibility = notice is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnNoticeLinkClick(object sender, RoutedEventArgs e)
    {
        if (_notice?.Link is { } link) ReportWindow.OpenLink(link);
    }

    private void OnNoticeCloseClick(object sender, RoutedEventArgs e)
    {
        if (_notice is { } notice)
            AppSettings.TryUpdate(AppSettings.DefaultPath, s => s with { DismissedNotices = string.Join(' ', s.DismissedNotices.Split(' ').TakeLast(20).Append(notice.Id)) });
        ShowNotice(null);
    }

    private async void OnUpdateClick(object sender, RoutedEventArgs e)
    {
        if (_starting is not null)
        {
            UpdateText.Text = T("Gerade läuft noch etwas. Warte es ab oder brich es ab, dann lässt sich das Update installieren.");
            return;
        }
        if (_session.IsRunning)
        {
            if (MessageBox.Show(this, F($"Für das Update wird {_current?.Label ?? _session.ProfileName} beendet.\n\nJetzt beenden und aktualisieren?"),
                    "Andromedock", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            CloseAfterGame = false; // sonst schlösse sich die App vor dem Update
            await EndAsync(T("Android ist beendet."));
        }
        if (OtherWindow is { } other)
        {
            UpdateText.Text = other;
            return;
        }
        UpdateButton.IsEnabled = false;
        try
        {
            if (!await SecureAsync(text => UpdateText.Text = text)) return;
            await _updater.DownloadAsync(percent => Dispatcher.InvokeAsync(() => UpdateText.Text = F($"Update wird geladen… {percent} %")));
            if (_session.IsRunning || _starting is not null)
            {
                UpdateText.Text = T("Das Update ist geladen. Klicke noch einmal, sobald du fertig bist.");
                return;
            }
            _updater.RestartIntoUpdate();
        }
        catch (Exception error) // Velopack meldet je nach Ursache sehr unterschiedliche Fehler
        {
            UpdateText.Text = F($"Das Update hat nicht geklappt. {error.Message}");
        }
        finally { UpdateButton.IsEnabled = true; }
    }
}
