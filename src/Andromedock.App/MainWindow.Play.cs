using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Andromedock.Core;
using Andromedock.Core.Apk;
using Andromedock.Core.Play;
using Andromedock.Core.Runtime;

namespace Andromedock.App;

/// <summary>Der Teil des Fensters, der Android steuert.</summary>
public partial class MainWindow
{
    private readonly GameSession _session = new(AndroidSdk.Default);
    private readonly DispatcherTimer _fpsTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly List<TestRun> _runs = [];
    private TestRun? _run;
    private CancellationTokenSource? _starting;
    private ApkInfo? _app;
    private ApkInfo? _current; // was in Android offen ist, unabhängig von der angezeigten Seite
    private Func<Task>? _retry;
    private AndroidProfile? _profile;
    private RenderResolution _resolution;
    private Supersampling _supersampling;
    private bool _matchRefreshRate;
    private SoundOutput _sound;
    private HostAudioState? _loudest;
    private string _playing = "";
    private string _lastError = "";
    private string _upscaling = T("aus");
    private int _stalled;
    private bool _hasDrawn, _wasFresh;
    private bool _measuring, _closing;

    private void InitializePlay()
    {
        var settings = AppSettings.Load(AppSettings.DefaultPath);
        (_resolution, _supersampling, _matchRefreshRate) = (settings.Resolution, settings.Supersampling, settings.MatchRefreshRate);
        RefreshMonitor.Content = F($"Monitor ({HardwareInfo.RefreshRate} Hz)");
        _sound = settings.Sound == SoundOutput.WinAudio ? SoundOutput.WinAudio : SoundOutput.DirectSound;
        (_sound switch
        {
            SoundOutput.WinAudio => SoundWin,
            _ => SoundDirect,
        }).IsChecked = true;
        (_matchRefreshRate ? RefreshMonitor : Refresh60).IsChecked = true;
        (_resolution switch
        {
            RenderResolution.Fhd => FhdResolution,
            RenderResolution.Qhd => QhdResolution,
            RenderResolution.Uhd => UhdResolution,
            _ => AutoResolution,
        }).IsChecked = true;
        (_supersampling switch
        {
            Supersampling.X15 => Super15,
            Supersampling.X2 => Super2,
            _ => SuperOff,
        }).IsChecked = true;
        ShowRenderSize();
        InitializeGame(settings);
        RepairDevices();
        InitializeAndroid(settings);
        InitializeSync();
        _fpsTimer.Tick += OnFpsTick;
        Closing += OnClosing;
    }

    private void ShowPlayFor(ApkInfo app, AndroidProfile? best)
    {
        _app = app;
        var reports = CompatibilityAdvisor.Evaluate(app, HardwareInfo.RamGb);
        foreach (var (button, profile) in ProfileButtons)
        {
            button.IsEnabled = reports.Any(r => r.Profile == profile && r.Level != CompatibilityLevel.Blocked);
            button.IsChecked = profile == best;
        }
        SelectProfile(best);
        ShowComparison();
    }

    private (RadioButton Button, AndroidProfile Profile)[] ProfileButtons =>
        [(Android11, AndroidProfile.Android11), (Android14, AndroidProfile.Android14), (Android16, AndroidProfile.Android16), (Android17, AndroidProfile.Android17)];

    private void OnProfileChecked(object sender, RoutedEventArgs e)
        => SelectProfile(ProfileButtons.FirstOrDefault(p => ReferenceEquals(p.Button, sender)).Profile);

    private void SelectProfile(AndroidProfile? profile)
    {
        _profile = profile;
        PlayButton.Content = profile is null ? T("Nicht spielbar") : F($"Mit {profile.Name} starten");
        PlayButton.IsEnabled = StoreButton.IsEnabled = profile is not null && _starting is null;
    }

    private void ShowComparison()
    {
        string text = _app is null ? "" : Comparison.Describe(_runs, _app.PackageName);
        ComparisonText.Text = text;
        ComparisonText.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnResolutionChecked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tag } || !Enum.TryParse(tag, out RenderResolution choice) || choice == _resolution) return;
        _resolution = choice;
        AppSettings.TryUpdate(AppSettings.DefaultPath, s => s with { Resolution = choice });
        ShowRenderSize();
    }

    private void OnSupersamplingChecked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tag } || !Enum.TryParse(tag, out Supersampling choice) || choice == _supersampling) return;
        _supersampling = choice;
        AppSettings.TryUpdate(AppSettings.DefaultPath, s => s with { Supersampling = choice });
        ShowRenderSize();
    }

    private void OnRefreshRateChecked(object sender, RoutedEventArgs e)
    {
        bool match = ReferenceEquals(sender, RefreshMonitor);
        if (match == _matchRefreshRate) return;
        _matchRefreshRate = match;
        AppSettings.TryUpdate(AppSettings.DefaultPath, s => s with { MatchRefreshRate = match });
        ShowRenderSize();
    }

    private void OnSoundChecked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tag } || !Enum.TryParse(tag, out SoundOutput choice) || choice == _sound) return;
        _sound = choice;
        AppSettings.TryUpdate(AppSettings.DefaultPath, s => s with { Sound = choice });
        ShowRenderSize();
    }

    private RenderSettings Render => new(_resolution, _supersampling, Math.Min(HardwareInfo.Display.Width, HardwareInfo.Display.Height),
        _matchRefreshRate ? HardwareInfo.RefreshRate : 60, _sound);

    private void ShowRenderSize()
    {
        var (width, height) = GameSession.PreviewSize(Render, HardwareInfo.RamGb);
        var display = HardwareInfo.Display;
        string text = F($"Rendert in {width} × {height}, dein Monitor hat {display.Width} × {display.Height}.");
        if (_session.IsRunning) text += T(" Gilt nach erneutem Start des Spiels.");
        else if (height > 2160) text += T(" Das braucht eine sehr starke Grafikkarte.");
        if (_upscale)
            text += Math.Min(width, height) < Math.Min(display.Width, display.Height)
                ? T(" Im Vollbild rechnet FSR das Bild auf die Größe des Monitors hoch.")
                : T(" Zum Hochskalieren muss die Auflösung unter der des Monitors liegen.");
        RenderSizeText.Text = text;
    }

    private async void OnPlayClick(object sender, RoutedEventArgs e) => await PlayAsync();

    private async void OnFreshClick(object sender, RoutedEventArgs e) => await RestartFreshAsync();

    /// <summary>Startet, was die Seite gerade zeigt.</summary>
    private Task PlayAsync(bool fresh = false)
        => _app is { } app && _profile is { } profile ? PlayAsync(app, profile, _installed, fresh) : Task.CompletedTask;

    /// <summary>Betrifft das laufende Spiel, auch wenn inzwischen die Seite eines anderen offen ist.</summary>
    private Task RestartFreshAsync()
        => _current is { } app && _session.Profile is { } profile ? PlayAsync(app, profile, installed: true, fresh: true) : PlayAsync(fresh: true);

    private async Task PlayAsync(ApkInfo app, AndroidProfile profile, bool installed, bool fresh)
    {
        _wasFresh = fresh;
        await RunAsync(app, profile, async (progress, cancel) =>
        {
            await _session.PlayAsync(app, profile, HardwareInfo.RamGb, progress, Render, installed, fresh, cancel);
            Remember(app, profile);
            return _ownWindow ? F($"{app.Label} läuft. Die Bedienleiste erscheint, wenn du mit der Maus oben in die Mitte fährst.") : F($"{app.Label} läuft im Fenster des Emulators.");
        });
    }

    private async void OnStoreClick(object sender, RoutedEventArgs e)
    {
        if (_app is not { } app || _profile is not { } profile) return;
        await RunAsync(app, profile, async (progress, cancel) =>
        {
            bool opened = await _session.OpenStoreAsync(app, profile, HardwareInfo.RamGb, progress, () => ConfirmRemoval(app), Render, cancel);
            return opened
                ? T("Melde dich im Android-Fenster beim Play Store an, installiere das Spiel und öffne es dort. Die Messung läuft dann von selbst.")
                : null;
        });
    }

    private bool ConfirmRemoval(ApkInfo app)
    {
        ShowMainWindow();
        return MessageBox.Show(this,
        F($"{app.Label} wurde aus einer Datei installiert. Für die Installation aus dem Play Store muss diese Fassung samt Spielstand in Android entfernt werden.\n\nJetzt entfernen?"),
        "Andromedock", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    /// <summary>Gemeinsamer Ablauf für alles, was Android startet. Die Aktion liefert den Statustext oder null bei Ablehnung.</summary>
    /// <param name="app">null für Android selbst, dann wird nichts gemessen.</param>
    private async Task RunAsync(ApkInfo? app, AndroidProfile profile, Func<IProgress<string>, CancellationToken, Task<string?>> action)
    {
        if (_starting is not null) return;

        _retry = () => RunAsync(app, profile, action);
        _starting = new CancellationTokenSource();
        _fpsTimer.Stop();
        _run = null;
        _loudest = null;
        _windowInfo = "";
        (_current, _playing, _lastError) = (app, app?.Label ?? profile.Name, "");
        _stalled = 0;
        _hasDrawn = false;
        FreshButton.Visibility = Visibility.Collapsed;
        PlayButton.IsEnabled = StoreButton.IsEnabled = AndroidBar.IsEnabled = false;
        ReportButton.Visibility = WhpxButton.Visibility = SetupButton.Visibility = Visibility.Collapsed;
        StopButton.Content = T("Abbrechen");
        StopButton.Visibility = Visibility.Visible;
        WatchForEmulatorWindow();
        try
        {
            string? status = await action(new Progress<string>(SetStatus), _starting.Token);
            SetStatus(status ?? T("Nichts geändert."));
            DesktopButtons.First(b => b.Profile == profile).Button.IsChecked = true;
            AppSettings.TryUpdate(AppSettings.DefaultPath, s => s with { LastAndroid = profile.ApiLevel });
            if (status is null) return;
            if (app is not null)
            {
                _run = new TestRun(app.PackageName, profile.Name, _session.RenderLabel, _session.Sound ?? _sound);
                _runs.Add(_run);
            }
            _fpsTimer.Start();
            if (_game is { IsAlive: true })
            {
                _game.Activate();
                _bar?.Introduce();
                WindowState = WindowState.Minimized;
            }
        }
        catch (OperationCanceledException) { SetStatus(T("Abgebrochen.")); }
        catch (Exception error) when (error is PlayException or IOException or UnauthorizedAccessException
            or Win32Exception or InvalidDataException)
        {
            _lastError = error.Message;
            SetStatus(error.Message);
            if (error is HypervisorMissingException) OfferWhpx();
            if (error is SetupRequiredException missing) OfferSetup(missing.Profile);
            ShowMainWindow();
        }
        finally
        {
            _starting.Dispose();
            _starting = null;
            if (!_session.IsRunning) StopWatchingWindow();
            ShowIdleButtons();
        }
    }

    private void OfferWhpx()
    {
        if (WhpxSetup.IsVirtualizationOffInFirmware)
        {
            SetStatus(T("Die Virtualisierung ist im BIOS/UEFI ausgeschaltet. Aktiviere dort Intel VT-x oder AMD SVM und versuche es erneut."));
            return;
        }
        WhpxButton.Visibility = Visibility.Visible;
    }

    private async void OnWhpxClick(object sender, RoutedEventArgs e)
    {
        PlayButton.IsEnabled = WhpxButton.IsEnabled = false;
        SetStatus(T("WHPX wird eingerichtet. Das kann ein paar Minuten dauern…"));
        var result = await WhpxSetup.EnableAsync();
        SetStatus(result switch
        {
            WhpxResult.Ready => T("WHPX ist eingeschaltet. Starte das Spiel erneut. Klappt es nicht, starte zuerst den PC neu."),
            WhpxResult.RestartRequired => T("WHPX ist eingerichtet. Speichere deine Arbeit und starte den PC neu, danach kann es losgehen."),
            WhpxResult.Declined => T("Ohne Administratorrechte lässt sich WHPX nicht einrichten."),
            _ => T("WHPX ließ sich nicht einrichten. Aktiviere „Windows-Hypervisor-Plattform“ unter „Windows-Features aktivieren oder deaktivieren“."),
        });
        WhpxButton.IsEnabled = true;
        WhpxButton.Visibility = result is WhpxResult.Declined or WhpxResult.Failed ? Visibility.Visible : Visibility.Collapsed;
        PlayButton.IsEnabled = _profile is not null;
    }

    private async void OnStopClick(object sender, RoutedEventArgs e)
    {
        if (_starting is not null) { _starting.Cancel(); return; }
        await EndAsync(T("Android ist beendet."));
    }

    private async Task EndAsync(string message, bool mayBackup = true)
    {
        _fpsTimer.Stop();
        _current = null;
        PlayButton.IsEnabled = StoreButton.IsEnabled = StopButton.IsEnabled = AndroidBar.IsEnabled = false;
        SetStatus(T("Android wird beendet…"));
        StopWatchingWindow();
        await _sync;
        await SyncLibraryAsync(); // was kurz vor dem Beenden installiert wurde
        SetStatus(T("Android wird beendet…"));
        try { await _session.StopAsync(); }
        catch (Exception error) when (error is IOException or InvalidOperationException or Win32Exception) { (message, mayBackup) = (error.Message, false); }
        if (mayBackup && _session.Profile is { } profile) message = await BackUpWeeklyAsync(profile) ?? message;
        SetStatus(message);
        ShowIdleButtons();
        AfterGame();
    }

    private async void OnFpsTick(object? sender, EventArgs e)
    {
        if (_measuring) return; // eine langsame Messung darf sich nicht stapeln
        if (_session.HasStopped) { await EndAsync(T("Android wurde geschlossen.")); return; }
        _measuring = true;
        try
        {
            if (_run is null) return; // nur Android selbst ist offen
            var audio = HostAudio.Read(_session.EmulatorProcessIds);
            if (audio is not null && audio.Peak >= (_loudest?.Peak ?? 0)) _loudest = audio;
            var sample = await _session.MeasureAsync();
            if (!_fpsTimer.IsEnabled || _run is null) return;
            if (sample is not null) _run?.Add(sample);
            if (sample is not null) (_windowInfo, _upscaling) = (EmulatorWindow.Describe(_session.EmulatorProcessIds), _game?.DescribeUpscaling() ?? T("aus"));
            // Aus dem Play Store: erst merken, wenn das Spiel wirklich installiert ist und läuft.
            if (sample is not null && !_installed && _run?.Package == _app?.PackageName && _current is { } current && _session.Profile is { } running) Remember(current, running);
            // Ein Ladebildschirm darf kurz stehen, 20 Sekunden fast ohne neues Bild sind verdächtig.
            _stalled = sample is null || sample.Fps < 3 ? _stalled + 1 : 0;
            _hasDrawn |= sample is { Fps: >= 3 };
            if (_stalled == 7 && !_hasDrawn && !_wasFresh && await _session.IsScreenBlankAsync() && _fpsTimer.IsEnabled && _starting is null)
            {
                // Von Anfang an schwarz: Der gespeicherte Zustand ist unbrauchbar. Einmal selbst neu starten statt den Nutzer rätseln zu lassen.
                _fpsTimer.Stop();
                _ = RestartFreshAsync();
                return;
            }
            if (_stalled >= 10)
            {
                SetStatus(F($"{_playing} zeichnet kaum noch neue Bilder. Ist das Fenster schwarz, starte Android frisch."));
                FreshButton.Visibility = Visibility.Visible;
            }
            else if (sample is not null) SetStatus(F($"{_playing} läuft mit {sample.Fps:0} Bildern pro Sekunde."));
            ShowComparison();
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or Win32Exception) { }
        finally { _measuring = false; }
    }

    private async Task<string> DescribeSoundAsync()
    {
        string android;
        try { android = await _session.DescribeSoundAsync(); }
        catch (Exception error) when (error is IOException or InvalidOperationException or Win32Exception) { android = T("nicht abfragbar"); }

        string output = _session.Sound is { } used && used != _sound ? F($"{used}, eingestellt ist inzwischen {_sound}")
            : _session.Sound is null ? F($"{_sound} eingestellt, Android läuft nicht") : $"{_sound}";
        var state = _loudest ?? HostAudio.Read(_session.EmulatorProcessIds);
        string windows = state is null ? T("der Emulator hat keine Tonausgabe geöffnet")
            : $"{state.Device}, {(state.Peak > 0.001f ? F($"Signal kommt an (Spitze {state.Peak:0%})") : T("kein Signal"))}, "
              + (state.Muted ? T("im Mixer stumm") : F($"Mixer {state.Volume:0%}"));
        return F($"Android: {android}, Lautstärke {_session.Volume}\nWindows: {windows}\nStandardgerät: {HostAudio.DefaultDevice}\nAusgabeweg: {output}");
    }

    private async Task<string> BuildReportAsync()
    {
        string sound = await DescribeSoundAsync();
        string screen;
        try { screen = await _session.DescribeScreenAsync(); }
        catch (Exception error) when (error is IOException or InvalidOperationException or Win32Exception) { screen = T("nicht abfragbar"); }
        string measured = _app is null ? "" : Comparison.Describe(_runs, _app.PackageName);
        if (_runs.LastOrDefault(r => r.Package == _app?.PackageName) is { } last) measured += "\n" + last.DescribeCircumstances();
        string report = $"""
            Andromedock {Updater.CurrentVersion}
            App: {_playing} {_app?.VersionName}, {string.Join(", ", _app?.Abis ?? [])}
            PC: {HardwareInfo.Describe()}
            Android: {_session.Setup}
            {T("Startzeit")}: {(_session.BootTime is { } boot ? $"{boot.TotalSeconds:0} s" : T("nicht gestartet"))}
            {T("Messungen")}:
            {(measured.Length > 0 ? measured : T("keine"))}
            {T("Ton")}:
            {sound}
            {T("Fenster")} ({(_ownWindow ? "Andromedock" : "Emulator")}{(_fullscreen ? T(", Vollbild") : "")}):
            {(_windowInfo.Length > 0 ? _windowInfo : T("nicht erfasst"))}
            {T("Hochskalieren")}: {_upscaling}
            {T("Android-Bild")}: {screen}
            {T("Fehler")}: {(_lastError.Length > 0 ? _lastError : T("keiner"))}

            {T("Emulator-Meldungen")}:
            {_session.ReportLog}
            """;
        return ProblemReport.Anonymize(report, Environment.UserName, Environment.MachineName);
    }

    private async void OnReportClick(object sender, RoutedEventArgs e)
    {
        string report = await BuildReportAsync();
        try
        {
            Clipboard.SetText(report);
            ReportButton.Content = T("Bericht kopiert");
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            ReportButton.Content = T("Zwischenablage belegt, nochmal klicken");
        }
    }

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_closing || (!_session.IsRunning && _starting is null)) return;
        e.Cancel = true; // erst Android sauber beenden, dann schließen
        _closing = true;
        _starting?.Cancel();
        while (_starting is not null) await Task.Delay(100);
        await EndAsync(T("Android ist beendet."));
        Close();
    }

    private void ShowIdleButtons()
    {
        ShowRenderSize();
        PlayButton.IsEnabled = StoreButton.IsEnabled = _profile is not null && !_closing;
        StopButton.IsEnabled = true;
        AndroidBar.IsEnabled = !_closing;
        StopButton.Content = T("Android beenden");
        StopButton.Visibility = _session.IsRunning ? Visibility.Visible : Visibility.Collapsed;
        ReportButton.Content = T("Bericht kopieren");
        ReportButton.Visibility = Visibility.Visible;
    }

    private void SetStatus(string text) => PlayStatus.Text = text;
}
