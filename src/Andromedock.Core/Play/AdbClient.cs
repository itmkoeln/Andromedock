using System.Globalization;
using System.Text.RegularExpressions;

namespace Andromedock.Core.Play;

internal enum InstallSource { None, File, PlayStore }

/// <summary>Spricht über adb mit genau einem Emulator.</summary>
internal sealed partial class AdbClient(AndroidSdk sdk, string serial)
{
    private static readonly TimeSpan Quick = TimeSpan.FromSeconds(15);

    /// <summary>Ohne Umleitung: Sonst hielte der dauerhaft laufende Server unsere Ausgabekanäle offen.</summary>
    public Task StartServerAsync(CancellationToken cancel)
        => ProcessRunner.RunAsync(sdk.Adb, ["start-server"], sdk.Environment, TimeSpan.FromSeconds(30), cancel, redirect: false);

    public Task<ProcessResult> RunAsync(IEnumerable<string> args, TimeSpan timeout, CancellationToken cancel)
        => ProcessRunner.RunAsync(sdk.Adb, ["-s", serial, .. args], sdk.Environment, timeout, cancel);

    public Task<ProcessResult> ShellAsync(string command, CancellationToken cancel) => RunAsync(["shell", command], Quick, cancel);

    public async Task<string?> RunningAvdAsync(CancellationToken cancel)
    {
        var result = await RunAsync(["emu", "avd", "name"], Quick, cancel);
        return result.Ok ? result.Output.Split('\n')[0].Trim() : null;
    }

    public async Task<InstallSource> InstalledFromAsync(string package, CancellationToken cancel)
        => ParseInstallSource((await ShellAsync($"pm list packages -i {package}", cancel)).Output, package);

    /// <summary>Android filtert nach Teilnamen, deshalb zählt nur die Zeile mit genau diesem Paket.</summary>
    internal static InstallSource ParseInstallSource(string list, string package)
    {
        foreach (string line in list.Split('\n'))
        {
            var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (words.Length == 0 || words[0] != $"package:{package}") continue;
            return words.Contains("installer=com.android.vending") ? InstallSource.PlayStore : InstallSource.File;
        }
        return InstallSource.None;
    }

    public async Task UninstallAsync(string package, CancellationToken cancel)
    {
        var result = await RunAsync(["uninstall", package], TimeSpan.FromMinutes(1), cancel);
        if (!result.Ok) throw new PlayException(T("Die bisherige Installation ließ sich nicht entfernen."));
    }

    /// <returns>null bei Erfolg, sonst die Antwort von Android.</returns>
    public async Task<string?> TryOpenStoreAsync(string package, CancellationToken cancel)
    {
        var result = await ShellAsync($"am start -a android.intent.action.VIEW -d 'market://details?id={package}' -p com.android.vending", cancel);
        return result.Ok && !result.Output.Contains("Error", StringComparison.Ordinal) ? null : result.Output;
    }

    /// <summary>Was Android über seine Tonausgabe weiß.</summary>
    public async Task<string> DescribeSoundAsync(CancellationToken cancel)
    {
        string cards = (await ShellAsync("cat /proc/asound/cards 2>&1", cancel)).Output;
        string audio = (await ShellAsync("dumpsys audio", cancel)).Output;
        return SummarizeSound(cards, audio);
    }

    internal static string SummarizeSound(string cards, string audio)
    {
        string card = cards.Contains("no soundcards", StringComparison.OrdinalIgnoreCase) ? T("keine Soundkarte")
            : cards.Contains('[') ? T("Soundkarte vorhanden") : T("Soundkarte nicht lesbar");
        int playing = audio.Split('\n').Count(l => l.Contains("AudioPlaybackConfiguration", StringComparison.Ordinal)
                                                   && l.Contains("state:started", StringComparison.Ordinal));
        int music = audio.IndexOf("- STREAM_MUSIC:", StringComparison.Ordinal);
        string stream = music < 0 ? "" : audio.Substring(music, Math.Min(400, audio.Length - music));
        return F($"{card}, {playing} aktive Wiedergaben{(stream.Contains("Muted: true", StringComparison.Ordinal) ? T(", Medien stummgeschaltet") : "")}");
    }

    public async Task InstallAsync(IReadOnlyList<string> apks, CancellationToken cancel)
    {
        string[] args = apks.Count == 1 ? ["install", "-r", apks[0]] : ["install-multiple", "-r", .. apks];
        var result = await RunAsync(args, TimeSpan.FromMinutes(15), cancel);
        if (!result.Ok || !result.Output.Contains("Success", StringComparison.Ordinal))
            throw new PlayException(ExplainInstallError(result.Output));
    }

    public async Task PushObbAsync(string package, IReadOnlyList<string> files, CancellationToken cancel)
    {
        if (files.Count == 0) return;
        string target = $"/sdcard/Android/obb/{package}";
        await ShellAsync($"mkdir -p {target}", cancel);
        foreach (string file in files)
        {
            var result = await RunAsync(["push", file, $"{target}/{Path.GetFileName(file)}"], TimeSpan.FromMinutes(15), cancel);
            if (!result.Ok) throw new PlayException(T("Die Zusatzdaten des Spiels ließen sich nicht kopieren."));
        }
    }

    /// <returns>null bei Erfolg, sonst die Antwort von Android.</returns>
    public async Task<string?> TryLaunchAsync(string package, string? knownActivity, CancellationToken cancel)
    {
        // Android selbst fragen: Eine Fassung aus dem Play Store kann anders starten als die Datei, die wir kennen.
        var resolved = await ShellAsync("cmd package resolve-activity --brief -a android.intent.action.MAIN " +
                                        $"-c android.intent.category.LAUNCHER {package}", cancel);
        string? component = ParseComponent(resolved.Output, package)
            ?? (knownActivity is not null && ActivityName().IsMatch(knownActivity) ? $"{package}/{knownActivity}" : null);
        if (component is null) return F($"Kein Startbildschirm gefunden: {resolved.Output}");

        // Einfache Anführungszeichen, weil "$" in Klassennamen vorkommt und die Android-Shell es sonst ersetzt.
        var result = await RunAsync(["shell", $"am start -W -n '{component}'"], TimeSpan.FromSeconds(60), cancel);
        if (result.ExitCode == ProcessRunner.TimedOut) return null; // "-W" wartet auf das erste Bild, große Spiele laden länger
        return result.Ok && !result.Output.Contains("Error", StringComparison.Ordinal) ? null : result.Output;
    }

    /// <summary>
    /// Beendet die App ganz. Läuft sie in einem Snapshot weiter, fehlt ihr nach dem Laden womöglich
    /// die Verbindung zur Grafikkarte, und sie zeichnet nur noch Schwarz.
    /// </summary>
    public async Task CloseAppAsync(string package, bool letItSave, CancellationToken cancel)
    {
        if (letItSave)
        {
            await ShellAsync("input keyevent KEYCODE_HOME", cancel); // die App geht in den Hintergrund und speichert
            await Task.Delay(1500, cancel);
        }
        await ShellAsync($"am force-stop {package}", cancel);
    }

    public Task PressAsync(string key, CancellationToken cancel) => ShellAsync($"input keyevent {key}", cancel);

    /// <summary>
    /// Heftet die App an wie "App anheften" in Android: Home, Zurück, Benachrichtigungen und fremde Apps sind gesperrt.
    /// Ein Wisch von unten führt bei Android 14 und 16 trotzdem zum Startbildschirm, und Android meldet weiter "PINNED".
    /// Deshalb zählt zusätzlich, welches Fenster vorn ist. Regelmäßig aufrufen.
    /// </summary>
    /// <param name="onlyVisible">Eine App im Hintergrund nicht nach vorn holen.</param>
    /// <returns>true, wenn die App angeheftet ist.</returns>
    public async Task<bool> PinAsync(string package, bool onlyVisible, CancellationToken cancel)
    {
        var state = await ShellAsync("dumpsys activity activities | grep mLockTaskModeState; dumpsys window | grep mCurrentFocus", cancel);
        if (!state.Ok) return false;
        if (state.Output.Contains("mLockTaskModeState=PINNED", StringComparison.Ordinal)
            && !IsAtHome(state.Output, package)) return true;
        return ParseTask((await ShellAsync("am stack list", cancel)).Output, package, onlyVisible) is { } task && (await ShellAsync($"am task lock {task}", cancel)).Ok;
    }

    /// <summary>Es zählt nur das Paket: Viele Spiele nennen ihre eigene Startansicht "AndroidLauncher".</summary>
    internal static bool IsAtHome(string windows, string package)
        => FocusedPackage().Matches(windows).Any(m => m.Groups[1].Value != package && m.Groups[1].Value.Contains("launcher", StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex(@"mCurrentFocus=.*?([\w.]+)/")]
    private static partial Regex FocusedPackage();

    public Task UnpinAsync(CancellationToken cancel) => ShellAsync("am task lock stop", cancel);

    internal static int? ParseTask(string list, string package, bool onlyVisible)
    {
        foreach (Match match in TaskLine().Matches(list))
            if (match.Groups[2].Value == package && (!onlyVisible || match.Value.Contains(" visible=true", StringComparison.Ordinal)))
                return int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        return null;
    }

    [GeneratedRegex(@"taskId=(\d{1,9}): ([\w.]+)/.*")]
    private static partial Regex TaskLine();

    /// <summary>Größe eines Bildschirmfotos. Ein schwarzes Bild lässt sich als PNG auf wenige Kilobyte packen.</summary>
    public async Task<int?> ScreenshotKilobytesAsync(CancellationToken cancel)
    {
        const string file = "/data/local/tmp/andromedock.png";
        var result = await ShellAsync($"screencap -p {file} && stat -c %s {file}; rm -f {file}", cancel);
        return int.TryParse(result.Output.Split('\n')[^1].Trim(), CultureInfo.InvariantCulture, out int bytes) ? bytes / 1024 : null;
    }

    internal static string? ParseComponent(string output, string package)
        => output.Split('\n', StringSplitOptions.TrimEntries).LastOrDefault(l => l.StartsWith(package + "/", StringComparison.Ordinal)
                                                                               && ActivityName().IsMatch(l[(package.Length + 1)..]));

    /// <summary>Nach dem Hochfahren entsperrt Android erst noch den Speicher der Apps.</summary>
    public async Task WaitUntilUnlockedAsync(CancellationToken cancel)
    {
        for (int i = 0; i < 30; i++)
        {
            var state = await ShellAsync("getprop sys.user.0.ce_available", cancel);
            if (state.Output.Trim() == "true") return;
            await Task.Delay(1000, cancel);
        }
    }

    public Task ResetFramesAsync(CancellationToken cancel) => ShellAsync("dumpsys SurfaceFlinger --timestats -clear -enable", cancel);

    /// <summary>Gezeichnete Bilder der App seit dem letzten Zurücksetzen.</summary>
    public async Task<int?> CountFramesAsync(string package, CancellationToken cancel)
    {
        var result = await ShellAsync("dumpsys SurfaceFlinger --timestats -dump", cancel);
        return result.Ok ? ParseFrames(result.Output, package) : null;
    }

    /// <summary>Hebt die Medienlautstärke an, falls sie auf null steht. Eine gewählte Lautstärke bleibt unverändert.</summary>
    public async Task<string> EnsureAudibleAsync(CancellationToken cancel)
    {
        const string volume = "cmd media_session volume --stream 3";
        var current = ParseVolume((await ShellAsync($"{volume} --get", cancel)).Output);
        if (current is not { } found) return await EnsureAudibleOnAndroid11Async(cancel);
        if (found.Level > 0) return F($"{found.Level} von {found.Max}");
        int level = Math.Max(1, found.Max * 2 / 3);
        await ShellAsync($"{volume} --set {level}", cancel);
        return F($"{level} von {found.Max}, war stumm");
    }

    /// <summary>Android 11 kennt den Befehl nicht. Die Lautstärke steht dort in den Einstellungen, lauter wird es über die Taste.</summary>
    private async Task<string> EnsureAudibleOnAndroid11Async(CancellationToken cancel)
    {
        const int steps = 10;
        if (await Read() is not { } level) return T("unbekannt"); // noch nie verstellt, also Androids Vorgabe
        if (level > 0) return F($"{level} von 15");
        await ShellAsync("input keyevent " + string.Join(' ', Enumerable.Repeat("KEYCODE_VOLUME_UP", steps)), cancel);
        await Task.Delay(1000, cancel);
        return F($"{await Read()} von 15, war stumm"); // die ersten Tastendrücke öffnen nur die Anzeige

        async Task<int?> Read() => int.TryParse((await ShellAsync("settings get system volume_music_speaker", cancel)).Output.Trim(), CultureInfo.InvariantCulture, out int value) ? value : null;
    }

    internal static (int Level, int Max)? ParseVolume(string output)
        => VolumeLine().Match(output) is { Success: true } match
            ? (int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture))
            : null;

    [GeneratedRegex(@"volume is (\d{1,4}) in range \[\d+\.\.(\d{1,4})\]")]
    private static partial Regex VolumeLine();

    /// <summary>Bisher verbrauchte Prozessorzeit der App in Sekunden.</summary>
    public async Task<double?> CpuSecondsAsync(string package, CancellationToken cancel)
    {
        var result = await ShellAsync($"cat /proc/$(pidof -s {package})/stat", cancel);
        return result.Ok ? ParseCpuSeconds(result.Output) : null;
    }

    internal static double? ParseCpuSeconds(string stat)
    {
        // Der Prozessname in Klammern darf Leerzeichen enthalten, deshalb erst danach zerlegen.
        var fields = stat[(stat.LastIndexOf(')') + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        const double ticksPerSecond = 100;
        return fields.Length > 12 && long.TryParse(fields[11], out long user) && long.TryParse(fields[12], out long system)
            ? (user + system) / ticksPerSecond : null;
    }

    /// <summary>Spiele zeichnen in eine eigene Ebene, deshalb zählt die Ebene mit den meisten Bildern.</summary>
    internal static int? ParseFrames(string dump, string package)
    {
        int? best = null;
        bool ours = false;
        foreach (string line in dump.Split('\n'))
        {
            var parts = line.Split('=', 2, StringSplitOptions.TrimEntries);
            if (parts.Length != 2) continue;
            if (parts[0] == "layerName") ours = parts[1].Contains(package + "/", StringComparison.Ordinal);
            else if (ours && parts[0] == "totalFrames" && int.TryParse(parts[1], CultureInfo.InvariantCulture, out int frames))
                best = Math.Max(best ?? 0, frames);
        }
        return best;
    }

    internal static string ExplainInstallError(string output)
    {
        string code = InstallCode().Match(output).Value;
        return code switch
        {
            "INSTALL_FAILED_NO_MATCHING_ABIS" => T("Dieses Android kann den Programmcode der App nicht ausführen."),
            "INSTALL_FAILED_OLDER_SDK" => T("Die App verlangt eine neuere Android-Version."),
            "INSTALL_FAILED_DEPRECATED_SDK_VERSION" => T("Die App ist zu alt für diese Android-Version."),
            "INSTALL_FAILED_INSUFFICIENT_STORAGE" => T("In Android ist nicht genug Speicher frei."),
            "INSTALL_FAILED_VERSION_DOWNGRADE" => T("Es ist bereits eine neuere Version der App installiert."),
            "INSTALL_FAILED_UPDATE_INCOMPATIBLE" => T("Die installierte App stammt von einem anderen Herausgeber. Deinstalliere sie zuerst, ihre Daten gehen dabei verloren."),
            "INSTALL_FAILED_MISSING_SPLIT" => T("Dem Paket fehlen Teile. Lade die App vollständig neu herunter."),
            "" => T("Die Installation ist fehlgeschlagen. ") + LastLine(output),
            _ => F($"Die Installation ist fehlgeschlagen ({code})."),
        };
    }

    private static string LastLine(string text) => text.Trim().Split('\n')[^1].Trim();

    [GeneratedRegex(@"INSTALL_[A-Z_]+")]
    private static partial Regex InstallCode();

    [GeneratedRegex(@"\A[\w.$]+\z")]
    private static partial Regex ActivityName();
}
