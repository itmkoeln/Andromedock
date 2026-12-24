using System.Diagnostics;
using Andromedock.Core.Apk;
using Andromedock.Core.Runtime;

namespace Andromedock.Core.Play;

/// <summary>Der Emulator hat sich beim Start beendet, ohne einen bekannten Grund zu nennen.</summary>
internal sealed class EmulatorCrashedException()
    : PlayException(T("Android ist beim Start abgestürzt. Der Bericht enthält die Einzelheiten."));

/// <summary>Startet Android, installiert eine App, öffnet sie und misst die Bildrate.</summary>
public sealed class GameSession(AndroidSdk sdk)
{
    private static readonly TimeSpan BootLimit = TimeSpan.FromMinutes(6);

    private const int BlankLimit = 150; // Kilobyte

    private readonly EmulatorLog _log = new();
    private Process? _emulator;
    private AdbClient? _adb;
    private AndroidProfile? _profile;
    private HardwarePlan? _plan;
    private string? _package;
    private string _graphics = "";
    private long _measuredFrom;
    private double? _cpuBefore;
    private bool _fullSpeed, _pinned;
    private LibrarySync? _sync;
    private EmulatorTouch? _touch;
    private HashSet<int> _foreign = [];

    /// <summary>Bildgröße, in der ein Spiel im Querformat gerendert würde.</summary>
    public static (int Width, int Height) PreviewSize(RenderSettings render, double hostRamGb)
        => render.Size(HardwarePlan.AutoLines(hostRamGb, Environment.ProcessorCount));

    /// <summary>Was Android mit diesen Einstellungen bekäme.</summary>
    public static (int RamMb, int Cores) PreviewHardware(RenderSettings render, AndroidProfile profile, double hostRamGb)
        => HardwarePlan.For(profile.GuestRamMb, AppOrientation.Any, hostRamGb, Environment.ProcessorCount, render) is var plan ? (plan.RamMb, plan.Cores) : default;

    public bool IsRunning => _adb is not null;
    public AndroidProfile? Profile => _profile;
    public string ProfileName => _profile?.Name ?? "";
    public TimeSpan? BootTime { get; private set; }

    /// <summary>Letzte Meldungen des Emulators für den Fehlerbericht.</summary>
    public string Log => _log.ToString();

    /// <summary>Warnungen und Fehler vollständig, vom Rest nur die letzten Zeilen.</summary>
    public string ReportLog => _log.Summarize();

    /// <summary>Medienlautstärke in Android, zum Beispiel "5 von 15".</summary>
    public string Volume { get; private set; } = T("unbekannt");

    public int RefreshRate => _plan?.RefreshRate ?? 0;

    /// <summary>Bildgröße und Bildrate, mit denen Android wirklich läuft.</summary>
    public string RenderLabel => _plan is null ? ""
        : $"{Math.Max(_plan.Width, _plan.Height)} × {Math.Min(_plan.Width, _plan.Height)}, {_plan.RefreshRate} Hz";

    /// <summary>Größe des Android-Bildschirms in Pixeln.</summary>
    public (int Width, int Height) ScreenSize => _plan is null ? (0, 0) : (_plan.Width, _plan.Height);

    public IReadOnlyCollection<int> EmulatorProcessIds
    {
        get
        {
            var ids = new List<int>();
            if (IsRunning) EmulatorProcesses.ForEach(sdk.Root, process => ids.Add(process.Id));
            return Own(ids, _foreign, _log.ProcessId);
        }
    }

    /// <summary>Läuft im anderen Fenster auch ein Android, darf dieses hier nicht dessen Fenster greifen.</summary>
    internal static IReadOnlyCollection<int> Own(IReadOnlyCollection<int> running, IReadOnlySet<int> foreign, int? reported)
        => reported is { } id && running.Contains(id) ? [id] : [.. running.Where(i => !foreign.Contains(i))];

    public async Task<string> DescribeSoundAsync(CancellationToken cancel = default)
        => _adb is { } adb ? await adb.DescribeSoundAsync(cancel) : T("Android läuft nicht");

    /// <summary>Zeigt, ob Android selbst ein Bild hat oder nur das Fenster schwarz bleibt.</summary>
    public async Task<string> DescribeScreenAsync(CancellationToken cancel = default)
        => _adb is not { } adb ? T("Android läuft nicht")
            : await adb.ScreenshotKilobytesAsync(cancel) is { } size ? F($"Bildschirmfoto {size} KB{(size < BlankLimit ? T(", vermutlich einfarbig") : "")}") : T("nicht abfragbar");

    public async Task<bool> IsScreenBlankAsync(CancellationToken cancel = default)
        => _adb is { } adb && await adb.ScreenshotKilobytesAsync(cancel) is < BlankLimit;

    /// <summary>Tonausgabe, mit der Android wirklich läuft. Eine geänderte Einstellung gilt erst nach einem Neustart.</summary>
    public SoundOutput? Sound => IsRunning ? _plan?.Sound : null;

    public string Setup => _profile is null || _plan is null ? T("kein Android gestartet")
        : F($"{_profile.Name}, {_plan.RamMb} MB RAM, {_plan.Cores} Kerne, {_plan.Width}×{_plan.Height}, {_plan.RefreshRate} Hz, Grafik {_graphics}, Sparmodus {(_fullSpeed ? T("aus") : T("unverändert"))}");

    public async Task PlayAsync(ApkInfo app, AndroidProfile profile, double hostRamGb, IProgress<string> progress,
        RenderSettings? render = null, bool reuseInstalled = false, bool fresh = false, CancellationToken cancel = default)
    {
        if (fresh) await StopAsync();
        var adb = await EnsureAndroidAsync(app, profile, hostRamGb, progress, render, cancel, fresh);
        // Installationen aus dem Play Store verwaltet Google samt Zusatzdaten und Updates, die fassen wir nicht an.
        var source = await adb.InstalledFromAsync(app.PackageName, cancel);
        bool fromStore = source == InstallSource.PlayStore;
        if (!fromStore && !(reuseInstalled && source == InstallSource.File))
        {
            if (!File.Exists(app.FilePath))
                throw new PlayException(app.FilePath.Length == 0
                    ? F($"{app.Label} ist in {profile.Name} nicht installiert. Installiere es über „Im Play Store öffnen“.")
                    : F($"{app.Label} ist in {profile.Name} nicht installiert, und die App-Datei gibt es nicht mehr. Zieh sie noch einmal ins Fenster."));
            progress.Report(F($"{app.Label} wird installiert…"));
            using var files = await Task.Run(() => PackageFiles.Prepare(app), cancel);
            await adb.InstallAsync(files.Apks, cancel);
            await adb.PushObbAsync(app.PackageName, files.Obbs, cancel);
        }

        progress.Report(F($"{app.Label} wird geöffnet…"));
        await adb.CloseAppAsync(app.PackageName, letItSave: false, cancel);
        await RetryAsync("Spielstart", T("Die App ist installiert, ließ sich aber nicht starten. Der Bericht enthält Androids Antwort."),
            () => adb.TryLaunchAsync(app.PackageName, app.LaunchActivity, cancel), cancel);
        await StartMeasuringAsync(adb, app, cancel);
    }

    /// <summary>Öffnet die Seite der App im Play Store von Android.</summary>
    /// <param name="confirmRemoval">Wird gefragt, bevor eine aus einer Datei installierte Fassung samt Daten entfernt wird.</param>
    /// <returns>false, wenn das Entfernen abgelehnt wurde.</returns>
    public async Task<bool> OpenStoreAsync(ApkInfo app, AndroidProfile profile, double hostRamGb, IProgress<string> progress,
        Func<bool> confirmRemoval, RenderSettings? render = null, CancellationToken cancel = default)
    {
        var adb = await EnsureAndroidAsync(app, profile, hostRamGb, progress, render, cancel);
        if (await adb.InstalledFromAsync(app.PackageName, cancel) == InstallSource.File)
        {
            // Sonst bietet der Play Store nur "Öffnen" an und das Spiel bleibt ohne Lizenz.
            if (!confirmRemoval()) return false;
            await adb.UninstallAsync(app.PackageName, cancel);
        }
        progress.Report(T("Play Store wird geöffnet…"));
        await RetryAsync("Play Store", T("Der Play Store ließ sich nicht öffnen. Öffne ihn über das Symbol in Android."),
            () => adb.TryOpenStoreAsync(app.PackageName, cancel), cancel);
        await StartMeasuringAsync(adb, app, cancel);
        return true;
    }

    /// <summary>Zeigt den Startbildschirm von Android, mit allen installierten Apps.</summary>
    public async Task OpenDesktopAsync(AndroidProfile profile, double hostRamGb, IProgress<string> progress,
        RenderSettings? render = null, CancellationToken cancel = default)
    {
        var adb = await EnsureAndroidAsync(null, profile, hostRamGb, progress, render, cancel);
        await adb.PressAsync("KEYCODE_HOME", cancel);
    }

    /// <summary>Öffnet die Startseite des Play Store.</summary>
    public async Task OpenStoreAsync(AndroidProfile profile, double hostRamGb, IProgress<string> progress,
        RenderSettings? render = null, CancellationToken cancel = default)
    {
        var adb = await EnsureAndroidAsync(null, profile, hostRamGb, progress, render, cancel);
        progress.Report(T("Play Store wird geöffnet…"));
        await RetryAsync("Play Store", T("Der Play Store ließ sich nicht öffnen. Öffne ihn über das Symbol in Android."),
            () => adb.TryLaunchAsync("com.android.vending", null, cancel), cancel);
    }

    /// <summary>Hält das Spiel im Vordergrund oder gibt Android wieder frei. Im Kiosk-Modus regelmäßig aufrufen.</summary>
    public async Task KeepInGameAsync(bool kiosk, CancellationToken cancel = default)
    {
        if (_adb is not { } adb) return;
        // Beim ersten Mal warten, bis das Spiel zu sehen ist: Vorher ist vielleicht noch der Play Store offen.
        if (kiosk && _package is { } package) _pinned |= await adb.PinAsync(package, onlyVisible: !_pinned, cancel);
        else if (_pinned) await UnpinAsync(adb, cancel);
    }

    /// <summary>Nimmt neu installierte Apps in die Bibliothek auf und entfernt deinstallierte.</summary>
    public async Task<SyncResult> SyncLibraryAsync(LibraryStore library, CancellationToken cancel = default)
        => _adb is { } adb && _profile is { } profile && !HasStopped && BootTime is not null
            ? await (_sync ??= new LibrarySync(library)).RunAsync(adb, profile, cancel) : new([], false);

    /// <returns>null bei Erfolg, sonst der Grund.</returns>
    public async Task<string?> TouchAsync(Contact[] touches)
    {
        if (!IsRunning) return null;
        if ((_touch ??= _log.ControlFile is { } file ? EmulatorTouch.Open(file) : null) is not { } touch) return T("Der Emulator bietet die Schnittstelle nicht an.");
        try { return await touch.SendAsync(touches); }
        catch (ObjectDisposedException) { return null; } // Android wird gerade beendet
    }

    public Task GoBackAsync(CancellationToken cancel = default) => _adb?.PressAsync("KEYCODE_BACK", cancel) ?? Task.CompletedTask;

    public Task GoHomeAsync(CancellationToken cancel = default) => _adb?.PressAsync("KEYCODE_HOME", cancel) ?? Task.CompletedTask;

    /// <summary>Beendet nur das Spiel. Android läuft weiter, der nächste Start dauert dann wenige Sekunden.</summary>
    public async Task CloseGameAsync(CancellationToken cancel = default)
    {
        if (_adb is not { } adb || _package is not { } package) return;
        _package = null;
        await UnpinAsync(adb, cancel);
        await adb.CloseAppAsync(package, letItSave: true, cancel);
    }

    private Task UnpinAsync(AdbClient adb, CancellationToken cancel)
    {
        _pinned = false;
        return adb.UnpinAsync(cancel);
    }

    /// <summary>Direkt nach dem Hochfahren nimmt Android manche Befehle noch nicht an.</summary>
    private async Task RetryAsync(string name, string failure, Func<Task<string?>> attempt, CancellationToken cancel)
    {
        for (int i = 1; await attempt() is { } answer; i++)
        {
            _log.Add($"{name} failed, Versuch {i}: {answer.ReplaceLineEndings(" ")}");
            if (i == 6) throw new PlayException(failure);
            await Task.Delay(TimeSpan.FromSeconds(3), cancel);
        }
    }

    private async Task StartMeasuringAsync(AdbClient adb, ApkInfo app, CancellationToken cancel)
    {
        await adb.ResetFramesAsync(cancel);
        (_cpuBefore, _measuredFrom) = (null, Stopwatch.GetTimestamp());
        _package = app.PackageName;
    }

    private string DeviceOf(AndroidProfile profile) => Path.GetDirectoryName(sdk.AvdConfig(profile))!;

    private async Task<AdbClient> EnsureAndroidAsync(ApkInfo? app, AndroidProfile profile, double hostRamGb, IProgress<string> progress,
        RenderSettings? render, CancellationToken cancel, bool fresh = false)
    {
        sdk.EnsureReady(profile);
        _package = null;

        var plan = HardwarePlan.For(profile.GuestRamMb, app?.Orientation ?? AppOrientation.Any, hostRamGb, Environment.ProcessorCount, render);
        // Desktop und Play Store sind mit jeder Auflösung zufrieden, dafür lohnt kein Neustart.
        if (app is null && IsRunning && _profile == profile) plan = _plan!;
        else if (app is null && LastRun.Load(DeviceOf(profile)) is { Saved: true } last) plan = last.Plan with { Sound = plan.Sound }; // so gelingt der Schnellstart
        if (IsRunning && (_profile != profile || _plan != plan || _emulator is { HasExited: true })) await StopAsync();
        if (!IsRunning)
        {
            try
            {
                try { await BootAsync(profile, plan, "host", fresh, progress, cancel); }
                catch (EmulatorCrashedException)
                {
                    // Manche Treiber vertragen die direkte Grafikausgabe nicht. Dann wählt der Emulator selbst.
                    await StopAsync();
                    progress.Report(T("Der Grafiktreiber macht Probleme, zweiter Versuch…"));
                    await BootAsync(profile, plan, "auto", fresh, progress, cancel);
                }
            }
            catch { await StopAsync(); throw; }
        }
        // Angeheftet ließe sich keine andere App öffnen. Auch ein gespeicherter Zustand kann noch angeheftet sein.
        await UnpinAsync(_adb!, cancel);
        return _adb!;
    }

    /// <summary>Durchschnitt seit der letzten Messung; null, solange die App nichts zeichnet.</summary>
    public async Task<Sample?> MeasureAsync(CancellationToken cancel = default)
    {
        if (_adb is not { } adb || _package is not { } package) return null;
        int? frames = await adb.CountFramesAsync(package, cancel);
        double seconds = Stopwatch.GetElapsedTime(_measuredFrom).TotalSeconds;
        double? cpu = await adb.CpuSecondsAsync(package, cancel);
        double? used = cpu - _cpuBefore;
        _cpuBefore = cpu;
        await adb.ResetFramesAsync(cancel);
        _measuredFrom = Stopwatch.GetTimestamp();
        return frames is > 0 and var count && seconds > 0.5
            ? new Sample(count / seconds, used is >= 0 ? used / seconds : null) : null;
    }

    /// <summary>Dateien in Downloads, Bilder und Videos von Android, neueste zuerst.</summary>
    public Task<IReadOnlyList<AndroidFile>> ListFilesAsync(CancellationToken cancel = default) => AndroidFiles.ListAsync(Running, cancel);

    public Task SendFilesAsync(IReadOnlyList<string> files, IProgress<string> progress, CancellationToken cancel = default) => AndroidFiles.SendAsync(Running, files, progress, cancel);

    public Task FetchFileAsync(AndroidFile file, string target, CancellationToken cancel = default) => AndroidFiles.FetchAsync(Running, file, target, cancel);

    private AdbClient Running => _adb ?? throw new PlayException(T("Android läuft nicht"));

    public bool HasStopped => _emulator is { HasExited: true };

    public async Task StopAsync()
    {
        var (adb, emulator, package, profile, plan) = (_adb, _emulator, _package, _profile, _plan);
        (_adb, _emulator, _package) = (null, null, null);
        _touch?.Dispose();
        _touch = null;
        if (adb is not null && emulator is not { HasExited: true })
        {
            if (_pinned) await UnpinAsync(adb, CancellationToken.None);
            if (package is not null) await adb.CloseAppAsync(package, letItSave: true, CancellationToken.None);
            await FlushAsync(adb, CancellationToken.None);
            await adb.RunAsync(["emu", "kill"], TimeSpan.FromSeconds(10), CancellationToken.None);
        }
        if (emulator is not null)
        {
            // Beim Beenden sichert der Emulator den Zustand für den nächsten Schnellstart. Das Warten bringt auch seine letzten Meldungen.
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                await emulator.WaitForExitAsync(limit.Token);
                if (_log.HasSavedState && profile is not null && plan is not null) Note(profile, new LastRun(plan, Saved: true));
            }
            catch (OperationCanceledException) { if (!emulator.HasExited) emulator.Kill(entireProcessTree: true); }
            emulator.Dispose();
        }
    }

    /// <summary>
    /// Android schreibt Neues erst nach und nach auf seine Platte. Der Schnellstart-Zustand merkt sich den Rest,
    /// eine Sicherung und ein frischer Start kennen aber nur die Platte: Ohne dies fehlten dort die letzten Sekunden des Spielstands.
    /// </summary>
    private async Task FlushAsync(AdbClient adb, CancellationToken cancel)
    {
        var result = await adb.RunAsync(["shell", "sync"], TimeSpan.FromSeconds(30), cancel);
        if (!result.Ok) _log.Add($"sync failed: {result.Output.ReplaceLineEndings(" ")}");
    }

    /// <summary>Klappt es nicht, startet Android beim nächsten Mal höchstens langsamer.</summary>
    private void Note(AndroidProfile profile, LastRun run)
    {
        try { run.Save(DeviceOf(profile)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _log.Add($"last run failed: {e.Message}"); }
    }

    private async Task BootAsync(AndroidProfile profile, HardwarePlan plan, string graphics, bool fresh, IProgress<string> progress, CancellationToken cancel)
    {
        int port = AndroidSdk.PortOf(profile, sdk.Slot);
        string avd = sdk.AvdName(profile);
        var adb = new AdbClient(sdk, $"emulator-{port}");
        long started = Stopwatch.GetTimestamp();
        if (graphics == "host") _log.Clear(); // beim zweiten Versuch bleibt der erste Fehler im Bericht
        (_profile, _plan, _graphics, BootTime) = (profile, plan, graphics, null);

        progress.Report(T("Hardwarebeschleunigung wird geprüft…"));
        var acceleration = await ProcessRunner.RunAsync(sdk.Emulator, ["-accel-check"], sdk.Environment, TimeSpan.FromSeconds(30), cancel);
        foreach (string line in acceleration.Output.Split('\n')) _log.Add(line);
        if (!acceleration.Ok) throw new HypervisorMissingException();

        progress.Report(F($"{profile.Name} wird gestartet…"));
        await adb.StartServerAsync(cancel);
        if ((await adb.RunningAvdAsync(cancel))?.StartsWith(AndroidSdk.NamePrefix, StringComparison.Ordinal) == true) await EndLeftoverAsync(adb);
        // Dasselbe Android kann nach einem Absturz auch noch auf dem Platz des anderen Fensters laufen.
        var other = new AdbClient(sdk, $"emulator-{AndroidSdk.PortOf(profile, 1 - sdk.Slot)}");
        if (await other.RunningAvdAsync(cancel) == avd) await EndLeftoverAsync(other);
        var foreign = new HashSet<int>();
        EmulatorProcesses.ForEach(sdk.Root, process => foreign.Add(process.Id));
        _foreign = foreign;

        string config = sdk.AvdConfig(profile);
        await File.WriteAllTextAsync(config, AvdConfig.Patch(await File.ReadAllTextAsync(config, cancel), plan), cancel);

        var last = LastRun.Load(DeviceOf(profile));
        // Der gespeicherte Zustand ist dann älter als die Platte. Geladen setzte er sie samt Spielständen zurück.
        bool crashed = last is { Saved: false };
        string hint = last is null ? T(" Der erste Start dauert am längsten.")
            : crashed ? T(" Android wurde zuletzt nicht sauber beendet, deshalb dauert es länger.")
            : last.Fits(plan) ? "" : T(" Die Einstellungen sind andere als zuletzt, deshalb dauert es länger.");
        new LastRun(plan, Saved: false).Save(DeviceOf(profile)); // ohne diese Notiz lieber gar nicht starten

        _emulator = Process.Start(ProcessRunner.Info(sdk.Emulator,
        [
            "-avd", avd, "-port", $"{port}", "-gpu", graphics, "-accel", "on",
            // Nimmt Berührungen für die Tastenbelegung an, nur auf diesem PC und nur mit Schlüssel.
            "-grpc", $"{port + 3000}", "-grpc-use-token",
            "-memory", $"{plan.RamMb}", "-cores", $"{plan.Cores}", "-no-boot-anim",
            "-audio", plan.Sound == SoundOutput.WinAudio ? "winaudio" : "dsound",
            .. fresh || crashed ? ["-no-snapshot-load"] : (string[])[],
        ], new Dictionary<string, string>(sdk.Environment)
        {
            // Vorgabe des Emulators sind 10 ms Vorlauf. Kommt neuer Ton einen Moment zu spät,
            // spielt der Ringpuffer alten noch einmal ab, und das klingt nach Hall.
            ["QEMU_DSOUND_LATENCY_MILLIS"] = "60",
            ["QEMU_DSOUND_BUFSIZE_OUT"] = "32768",
        }, redirect: true))!;
        _emulator.OutputDataReceived += (_, e) => _log.Add(e.Data);
        _emulator.ErrorDataReceived += (_, e) => _log.Add(e.Data);
        _emulator.BeginOutputReadLine();
        _emulator.BeginErrorReadLine();
        _adb = adb;
        _fullSpeed = false;

        while (true)
        {
            _fullSpeed = _fullSpeed || PowerThrottling.TryDisable(sdk.Root);
            if (_emulator.HasExited) throw StartError(Log);
            var elapsed = Stopwatch.GetElapsedTime(started);
            if (elapsed > BootLimit) throw new PlayException(T("Android ist nach sechs Minuten noch nicht bereit. Der Bericht enthält die Einzelheiten."));

            var state = await adb.ShellAsync("getprop sys.boot_completed", cancel);
            if (state.Ok && state.Output.Trim() == "1") break;
            progress.Report(state.Output.Contains("unauthorized", StringComparison.Ordinal)
                ? T("Bitte im Android-Fenster das Debugging erlauben.")
                : F($"{profile.Name} wird gestartet… {elapsed.TotalSeconds:0} s.") + hint);
            await Task.Delay(1000, cancel);
        }
        await adb.WaitUntilUnlockedAsync(cancel);
        BootTime = Stopwatch.GetElapsedTime(started);
        // Manche Emulator-Versionen runden ungewöhnliche Werte aus der Konfiguration.
        await adb.ShellAsync($"wm density {plan.Dpi}", cancel);
        Volume = await adb.EnsureAudibleAsync(cancel);
    }

    /// <summary>Rest eines früheren Laufs: sauber beenden, damit Auflösung und RAM sicher stimmen.</summary>
    private async Task EndLeftoverAsync(AdbClient adb)
    {
        await FlushAsync(adb, CancellationToken.None);
        await adb.RunAsync(["emu", "kill"], TimeSpan.FromSeconds(10), CancellationToken.None);
        for (int i = 0; i < 30 && await adb.RunningAvdAsync(CancellationToken.None) is not null; i++) await Task.Delay(1000);
    }

    private static PlayException StartError(string log)
    {
        bool Has(string text) => log.Contains(text, StringComparison.OrdinalIgnoreCase);
        if (Has("disk space") || Has("Not enough space")) return new(T("Auf dem Laufwerk ist zu wenig Platz. Beim ersten Start braucht Android etwa 20 GB frei."));
        if (Has("Running multiple emulators")) return new(T("Dieses Android läuft bereits. Schließe das andere Android-Fenster."));
        return new EmulatorCrashedException();
    }
}
