using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Andromedock.Core;
using Andromedock.Core.Apk;
using Andromedock.Core.Play;

namespace Andromedock.App;

/// <summary>Einstellungen für alle Spiele oder nur für eines, dazu die Spielzeit.</summary>
public partial class MainWindow
{
    private static readonly TimeSpan LongestTick = TimeSpan.FromSeconds(10);
    private readonly GameStore _games = GameStore.Default;
    private PlayOptions _shown = new(); // was die offene Seite zeigt
    private PlayOptions _active = new(); // was für das laufende Spiel gilt
    private string? _countedPackage;
    private long _countedAt;
    private double _uncounted;

    /// <param name="app">null für Android selbst.</param>
    private PlayOptions OptionsFor(ApkInfo? app)
    {
        var options = (app is null ? null : _games.Load(app.PackageName).Options) ?? AppSettings.Load(AppSettings.DefaultPath).Options;
        return options with
        {
            Sound = options.Sound == SoundOutput.WinAudio ? SoundOutput.WinAudio : SoundOutput.DirectSound,
            Kiosk = options.Kiosk || IsLocked, // Kinder bleiben im Spiel
        };
    }

    private bool HasOwnOptions(ApkInfo? app) => app is not null && _games.Load(app.PackageName).Options is not null;

    private void ChangeOptions(ApkInfo? app, Func<PlayOptions, PlayOptions> change)
    {
        if (IsLocked)
        {
            ShowBarState(); // der Schalter in der Leiste springt zurück
            return;
        }
        if (HasOwnOptions(app)) _games.TryUpdate(app!.PackageName, g => g with { Options = change(g.Options ?? OptionsFor(app)) });
        else AppSettings.TryUpdate(AppSettings.DefaultPath, s => s.With(change(s.Options)));
        ApplyOptions();
    }

    /// <summary>Zeigt die Einstellungen der Seite und gibt geänderte an das laufende Spiel weiter.</summary>
    private async void ApplyOptions()
    {
        ShowOptions();
        var before = _active;
        _active = OptionsFor(_current);
        ShowBarState();
        if (before.Upscale != _active.Upscale && _game is { } game)
        {
            game.Upscale = _active.Upscale;
            if (game.IsFullscreen)
            {
                game.SetFullscreen(false); // gleich in der neuen Fassung wieder öffnen
                game.SetFullscreen(true);
            }
        }
        if (before.Kiosk != _active.Kiosk && _starting is null) await TellAndroidAsync(() => _session.KeepInGameAsync(_active.Kiosk));
    }

    /// <summary>Unter „Mehr“ ist etwas verstellt. Das soll niemand suchen müssen.</summary>
    private bool HasSpecialOptions => _shown is not { Supersampling: Supersampling.Off, Kiosk: false, Sound: SoundOutput.DirectSound, RamGb: 0, Cores: 0 };

    private void ShowMore(bool show)
    {
        MorePanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        MoreButton.Content = show ? T("Weniger Einstellungen") : T("Mehr Einstellungen");
    }

    private void OnMoreClick(object sender, RoutedEventArgs e) => ShowMore(MorePanel.Visibility != Visibility.Visible);

    private void OnVersionsClick(object sender, RoutedEventArgs e)
    {
        VersionItems.Visibility = VersionItems.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        VersionItems.UpdateLayout();
        if (VersionItems.Visibility == Visibility.Visible) VersionItems.BringIntoView();
    }

    private void ShowOptions()
    {
        // Erst merken, dann ankreuzen: So erkennen die Ereignisse unten, dass der Nutzer nichts geändert hat.
        _shown = OptionsFor(_app);
        (HasOwnOptions(_app) ? ScopeOwn : ScopeAll).IsChecked = true;
        (_shown.Resolution switch
        {
            RenderResolution.Fhd => FhdResolution,
            RenderResolution.Qhd => QhdResolution,
            RenderResolution.Uhd => UhdResolution,
            _ => AutoResolution,
        }).IsChecked = true;
        (_shown.Supersampling switch
        {
            Supersampling.X15 => Super15,
            Supersampling.X2 => Super2,
            _ => SuperOff,
        }).IsChecked = true;
        (_shown.MatchRefreshRate ? RefreshMonitor : Refresh60).IsChecked = true;
        (_shown.Sound == SoundOutput.WinAudio ? SoundWin : SoundDirect).IsChecked = true;
        (_shown.Upscale ? UpscaleOn : UpscaleOff).IsChecked = true;
        (_shown.Kiosk ? KioskOn : KioskOff).IsChecked = true;
        Check(RamChoices, _shown.RamGb);
        Check(CoreChoices, _shown.Cores);
        ShowRenderSize();

        static void Check(Panel choices, int value)
        {
            var buttons = choices.Children.OfType<RadioButton>().ToList();
            (buttons.Find(b => (string)b.Tag == $"{value}") ?? buttons[0]).IsChecked = true;
        }
    }

    /// <summary>Was der PC nicht hergibt, lässt sich nicht wählen.</summary>
    private void LimitHardware()
    {
        foreach (var button in RamChoices.Children.OfType<RadioButton>()) button.IsEnabled = int.Parse((string)button.Tag) <= Math.Round(HardwareInfo.RamGb) / 2;
        foreach (var button in CoreChoices.Children.OfType<RadioButton>()) button.IsEnabled = int.Parse((string)button.Tag) <= Environment.ProcessorCount;
    }

    private void OnScopeChecked(object sender, RoutedEventArgs e)
    {
        bool own = ReferenceEquals(sender, ScopeOwn);
        if (_app is not { } app || own == HasOwnOptions(app)) return;
        var start = _shown; // beginnt mit dem, was bisher galt
        _games.TryUpdate(app.PackageName, g => g with { Options = own ? start : null });
        ApplyOptions();
    }

    private void OnResolutionChecked(object sender, RoutedEventArgs e)
    {
        if (TryTag(sender, out RenderResolution choice) && choice != _shown.Resolution) ChangeOptions(_app, o => o with { Resolution = choice });
    }

    private void OnSupersamplingChecked(object sender, RoutedEventArgs e)
    {
        if (TryTag(sender, out Supersampling choice) && choice != _shown.Supersampling) ChangeOptions(_app, o => o with { Supersampling = choice });
    }

    private void OnSoundChecked(object sender, RoutedEventArgs e)
    {
        if (TryTag(sender, out SoundOutput choice) && choice != _shown.Sound) ChangeOptions(_app, o => o with { Sound = choice });
    }

    private void OnRefreshRateChecked(object sender, RoutedEventArgs e)
    {
        bool match = ReferenceEquals(sender, RefreshMonitor);
        if (match != _shown.MatchRefreshRate) ChangeOptions(_app, o => o with { MatchRefreshRate = match });
    }

    private void OnUpscaleChecked(object sender, RoutedEventArgs e)
    {
        bool upscale = ReferenceEquals(sender, UpscaleOn);
        if (upscale != _shown.Upscale) ChangeOptions(_app, o => o with { Upscale = upscale });
    }

    private void OnKioskChecked(object sender, RoutedEventArgs e)
    {
        bool kiosk = ReferenceEquals(sender, KioskOn);
        if (kiosk != _shown.Kiosk) ChangeOptions(_app, o => o with { Kiosk = kiosk });
    }

    private void OnRamChecked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } && int.Parse(tag) is var ram && ram != _shown.RamGb) ChangeOptions(_app, o => o with { RamGb = ram });
    }

    private void OnCoresChecked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } && int.Parse(tag) is var cores && cores != _shown.Cores) ChangeOptions(_app, o => o with { Cores = cores });
    }

    private static bool TryTag<T>(object sender, out T choice) where T : struct, Enum
    {
        choice = default;
        return sender is RadioButton { Tag: string tag } && Enum.TryParse(tag, out choice);
    }

    private static RenderSettings ToRender(PlayOptions options) => new(options.Resolution, options.Supersampling,
        Math.Min(HardwareInfo.Display.Width, HardwareInfo.Display.Height), options.MatchRefreshRate ? HardwareInfo.RefreshRate : 60,
        options.Sound, options.RamGb * 1024, options.Cores);

    private void ShowRenderSize()
    {
        var render = ToRender(_shown);
        var (width, height) = GameSession.PreviewSize(render, HardwareInfo.RamGb);
        var display = HardwareInfo.Display;
        string text = F($"Rendert in {width} × {height}, dein Monitor hat {display.Width} × {display.Height}.");
        if (_profile is { } profile && GameSession.PreviewHardware(render, profile, HardwareInfo.RamGb) is var (ram, cores))
            text += F($" Android bekommt {ram / 1024.0:0.#} GB Arbeitsspeicher und {cores} Kerne.");
        if (_session.IsRunning) text += T(" Gilt nach erneutem Start des Spiels.");
        else if (height > 2160) text += T(" Das braucht eine sehr starke Grafikkarte.");
        if (_shown.Upscale)
            text += Math.Min(width, height) < Math.Min(display.Width, display.Height)
                ? T(" Im Vollbild rechnet FSR das Bild auf die Größe des Monitors hoch.")
                : T(" Zum Hochskalieren muss die Auflösung unter der des Monitors liegen.");
        RenderSizeText.Text = text;
    }

    /// <summary>Zählt nur, solange das Spiel wirklich Bilder zeichnet. Alle paar Sekunden aufrufen.</summary>
    private void CountPlaytime(string? package)
    {
        if (package != _countedPackage) SavePlaytime();
        if (package is not null && package == _countedPackage)
        {
            // Nach dem Ruhezustand des PCs wäre die Lücke Stunden lang.
            _uncounted += Math.Min(Stopwatch.GetElapsedTime(_countedAt).TotalSeconds, LongestTick.TotalSeconds);
            if (_uncounted >= 60) SavePlaytime();
        }
        (_countedPackage, _countedAt) = (package, Stopwatch.GetTimestamp());
    }

    private void SavePlaytime()
    {
        if (_countedPackage is not { } package || _uncounted <= 0) return;
        double seconds = _uncounted;
        if (_games.TryUpdate(package, g => g with { PlayedSeconds = g.PlayedSeconds + seconds })) _uncounted = 0;
    }
}
