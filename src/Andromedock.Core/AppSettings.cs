using System.Text.Json;
using System.Text.Json.Serialization;

namespace Andromedock.Core;

/// <summary>Auto richtet sich nach der installierten Version.</summary>
public enum UpdateChannel { Auto, Stable, Preview }

public enum ThemeChoice { System, Light, Dark }

/// <summary>Auflösung, in der Android rendert. Auto richtet sich nach dem PC.</summary>
public enum RenderResolution { Auto, Qhd, Uhd, Fhd }

/// <summary>
/// Über welche Windows-Schnittstelle der Emulator Ton ausgibt. Ohne Vorgabe blieb der Emulator im Test stumm,
/// deshalb wird immer eine ausdrücklich gewählt. "Standard" aus älteren Einstellungen gilt als DirectSound.
/// </summary>
public enum SoundOutput { Standard, DirectSound, WinAudio }

/// <summary>Rendert größer als dargestellt. Beim Verkleinern werden Kanten glatter.</summary>
public enum Supersampling { Off, X15, X2 }

/// <param name="DisplayLines">Kurze Seite des Monitors in echten Pixeln.</param>
/// <param name="RefreshRate">Bilder pro Sekunde, die Android höchstens anzeigt.</param>
/// <param name="RamMb">0 = passend zum PC.</param>
/// <param name="Cores">0 = passend zum PC.</param>
public sealed record RenderSettings(RenderResolution Resolution, Supersampling Supersampling, int DisplayLines, int RefreshRate = 60,
    SoundOutput Sound = SoundOutput.Standard, int RamMb = 0, int Cores = 0)
{
    private const int MaxLines = 4320; // 8K, darüber stoßen viele Grafiktreiber an Grenzen

    public static RenderSettings Default { get; } = new(RenderResolution.Auto, Supersampling.Off, 1080);

    /// <summary>Bildgröße im Querformat 16:9.</summary>
    public (int Width, int Height) Size(int autoLines)
    {
        int lines = Resolution switch
        {
            RenderResolution.Uhd => 2160,
            RenderResolution.Qhd => 1440,
            RenderResolution.Fhd => 1080,
            // Automatisch plus Supersampling heißt: über der Auflösung des Monitors.
            _ => Supersampling == Supersampling.Off ? autoLines : Math.Clamp(DisplayLines, 720, 2160),
        };
        double factor = Supersampling switch { Supersampling.X15 => 1.5, Supersampling.X2 => 2, _ => 1 };
        lines = Math.Min((int)(lines * factor), MaxLines) / 2 * 2;
        return (lines * 16 / 9 / 2 * 2, lines);
    }
}

public sealed record AppSettings
{
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Andromedock", "settings.json");

    public LanguageChoice Language { get; init; } = LanguageChoice.System;
    /// <summary>Der geführte erste Start ist erledigt oder übersprungen.</summary>
    public bool GuideDone { get; init; }
    /// <summary>Andromedock beginnt im Wohnzimmer-Modus.</summary>
    public bool OpensRoom { get; init; }
    /// <summary>Kennung der Person, die zuletzt gespielt hat, siehe People.</summary>
    public string Person { get; init; } = "";
    /// <summary>Version vor dem letzten Update, für den Weg zurück.</summary>
    public string? PreviousVersion { get; init; }
    /// <summary>Nach dem Weg zurück nicht gleich wieder dieselbe Version anbieten.</summary>
    public string? SkippedVersion { get; init; }
    /// <summary>Bestätigte Hinweise, durch Leerzeichen getrennt.</summary>
    public string DismissedNotices { get; init; } = "";
    public UpdateChannel UpdateChannel { get; init; } = UpdateChannel.Auto;
    public ThemeChoice Theme { get; init; } = ThemeChoice.System;
    public RenderResolution Resolution { get; init; } = RenderResolution.Auto;
    public Supersampling Supersampling { get; init; } = Supersampling.Off;
    /// <summary>Spiel im Fenster von Andromedock zeigen statt in dem des Emulators.</summary>
    public bool OwnWindow { get; init; } = true;
    public bool Fullscreen { get; init; }
    /// <summary>Belegte Tasten halb durchsichtig über dem Spiel zeigen.</summary>
    public bool ShowsKeys { get; init; }
    /// <summary>Beim Spielen die letzten 30 Sekunden im Arbeitsspeicher bereithalten.</summary>
    public bool KeepReplay { get; init; }
    /// <summary>Im Vollbild mit FSR 1 auf die Größe des Monitors hochrechnen.</summary>
    public bool Upscale { get; init; }
    /// <summary>Spiele in Android anheften, damit Home, Zurück und Wischgesten nicht herausführen.</summary>
    public bool Kiosk { get; init; }
    /// <summary>API-Stufe des Androids, das zuletzt lief. 0 = noch keins.</summary>
    public int LastAndroid { get; init; }
    /// <summary>Eigener Ordner für Sicherungen, etwa auf einem anderen Laufwerk. null = neben Android.</summary>
    public string? BackupFolder { get; init; }
    /// <summary>Android einmal pro Woche nach dem Beenden sichern.</summary>
    public bool WeeklyBackup { get; init; } = true;
    public SoundOutput Sound { get; init; } = SoundOutput.Standard;

    /// <summary>Android mit der Bildwiederholrate des Monitors betreiben statt mit 60 Hz.</summary>
    public bool MatchRefreshRate { get; init; }

    /// <summary>Arbeitsspeicher für Android. 0 = passend zum PC.</summary>
    public int RamGb { get; init; }
    /// <summary>Prozessorkerne für Android. 0 = passend zum PC.</summary>
    public int Cores { get; init => field = Math.Clamp(value, 0, Play.HardwarePlan.MaxCores); }

    /// <summary>Angaben einer neueren Version. Sie bleiben erhalten, wenn man vorübergehend zu dieser zurückgeht.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }

    /// <summary>Gilt für alle Spiele ohne eigene Einstellungen.</summary>
    [JsonIgnore]
    public PlayOptions Options => new()
    {
        Resolution = Resolution, Supersampling = Supersampling, MatchRefreshRate = MatchRefreshRate, Sound = Sound,
        Upscale = Upscale, Kiosk = Kiosk, RamGb = RamGb, Cores = Cores,
    };

    public AppSettings With(PlayOptions options) => this with
    {
        Resolution = options.Resolution, Supersampling = options.Supersampling, MatchRefreshRate = options.MatchRefreshRate, Sound = options.Sound,
        Upscale = options.Upscale, Kiosk = options.Kiosk, RamGb = options.RamGb, Cores = options.Cores,
    };

    public static AppSettings Load(string path) => SettingsFile.Load<AppSettings>(path);

    public static bool TryUpdate(string path, Func<AppSettings, AppSettings> change) => SettingsFile.TryUpdate(path, change);

    public bool TrySave(string path) => SettingsFile.TrySave(path, this);
}
