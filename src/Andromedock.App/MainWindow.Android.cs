using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Andromedock.Core;
using Andromedock.Core.Play;
using Andromedock.Core.Runtime;

namespace Andromedock.App;

/// <summary>Play Store und Android-Desktop ohne Spiel, dazu die Bedienleiste im Spielfenster.</summary>
public partial class MainWindow
{
    private AndroidProfile _desktop = AndroidProfile.Android14;
    private readonly DispatcherTimer _kioskTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _kiosk, _checkingKiosk;

    private void InitializeAndroid(AppSettings settings)
    {
        // Das zuletzt genutzte Android. Sonst das verträglichste, falls es schon eingerichtet ist, sonst irgendein eingerichtetes.
        _desktop = AndroidProfile.All.FirstOrDefault(p => p.ApiLevel == settings.LastAndroid)
            ?? _library.Load().MaxBy(e => e.LastPlayed)?.Profile
            ?? AndroidProfile.All.OrderBy(p => p == AndroidProfile.Android14 ? 0 : 1).FirstOrDefault(AndroidSdk.Default.IsReady) ?? AndroidProfile.Android14;
        DesktopButtons.First(b => b.Profile == _desktop).Button.IsChecked = true;
        ShowKiosk(settings.Kiosk);
        _kioskTimer.Tick += OnKioskTick;
        _kioskTimer.Start();
    }

    private async void OnKioskTick(object? sender, EventArgs e)
    {
        if (!_kiosk || _checkingKiosk || _starting is not null || _current is null || !_session.IsRunning) return;
        _checkingKiosk = true;
        await TellAndroidAsync(() => _session.KeepInGameAsync(_kiosk));
        _checkingKiosk = false;
    }

    private (RadioButton Button, AndroidProfile Profile)[] DesktopButtons =>
        [(Desktop11, AndroidProfile.Android11), (Desktop14, AndroidProfile.Android14), (Desktop16, AndroidProfile.Android16), (Desktop17, AndroidProfile.Android17)];

    private void OnDesktopProfileChecked(object sender, RoutedEventArgs e)
        => _desktop = DesktopButtons.First(b => ReferenceEquals(b.Button, sender)).Profile;

    private async void OnDesktopClick(object sender, RoutedEventArgs e)
    {
        var profile = _desktop;
        await RunAsync(null, profile, async (progress, cancel) =>
        {
            await _session.OpenDesktopAsync(profile, HardwareInfo.RamGb, progress, Render, cancel);
            return F($"{profile.Name} ist offen.");
        });
    }

    private async void OnStoreHomeClick(object sender, RoutedEventArgs e)
    {
        var profile = _desktop;
        await RunAsync(null, profile, async (progress, cancel) =>
        {
            await _session.OpenStoreAsync(profile, HardwareInfo.RamGb, progress, Render, cancel);
            return F($"Der Play Store ist in {profile.Name} offen.");
        });
    }

    private void OnKioskChecked(object sender, RoutedEventArgs e) => SetKiosk(ReferenceEquals(sender, KioskOn));

    private async void SetKiosk(bool kiosk)
    {
        if (kiosk == _kiosk) return;
        ShowKiosk(kiosk);
        AppSettings.TryUpdate(AppSettings.DefaultPath, s => s with { Kiosk = kiosk });
        if (_starting is null) await TellAndroidAsync(() => _session.KeepInGameAsync(kiosk));
    }

    private void ShowKiosk(bool kiosk)
    {
        _kiosk = kiosk;
        (kiosk ? KioskOn : KioskOff).IsChecked = true;
        ShowBarState();
    }

    private GameBar CreateBar(nint emulator)
    {
        var bar = new GameBar(emulator, () => _game?.Screen ?? EmulatorWindow.BoundsOf(emulator));
        bar.Back += async () => await TellAndroidAsync(() => _session.GoBackAsync());
        bar.Home += async () => await TellAndroidAsync(() => _session.GoHomeAsync());
        bar.CloseGame += CloseGame;
        bar.KioskChanged += SetKiosk;
        bar.ControlsClicked += EditControls;
        bar.FullscreenToggled += ToggleFullscreen;
        bar.Exit += () => OnStopClick(this, new RoutedEventArgs());
        return bar;
    }

    private void ShowBarState() => _bar?.Update(_current is not null, _kiosk, _game?.IsFullscreen ?? false);

    private async void CloseGame()
    {
        if (_starting is not null || _current is not { } app) return;
        (_current, _run) = (null, null);
        UseControls();
        _game?.Show(_session.ProfileName, null);
        _game?.SetFullscreen(false);
        _game?.Minimize();
        ShowBarState();
        SetStatus(F($"{app.Label} wird geschlossen…"));
        ShowMainWindow();
        await TellAndroidAsync(() => _session.CloseGameAsync());
        if (_current is null && _starting is null && _session.IsRunning) SetStatus(F($"{app.Label} ist geschlossen. Android läuft weiter."));
    }

    /// <summary>Ein Befehl an Android darf scheitern, etwa weil es gerade beendet wird.</summary>
    private static async Task TellAndroidAsync(Func<Task> command)
    {
        try { await command(); }
        catch (Exception error) when (error is IOException or InvalidOperationException or Win32Exception) { }
    }
}
