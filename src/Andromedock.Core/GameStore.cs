using System.Text.Json;
using System.Text.Json.Serialization;
using Andromedock.Core.Apk;

namespace Andromedock.Core;

/// <summary>Was sich für alle Spiele gemeinsam oder für jedes einzeln einstellen lässt.</summary>
public sealed record PlayOptions
{
    public RenderResolution Resolution { get; init; }
    public Supersampling Supersampling { get; init; }
    public bool MatchRefreshRate { get; init; }
    public SoundOutput Sound { get; init; }
    public bool Upscale { get; init; }
    public bool Kiosk { get; init; }
    /// <summary>0 = passend zum PC.</summary>
    public int RamGb { get; init; }
    /// <summary>0 = passend zum PC.</summary>
    public int Cores { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }
}

/// <param name="Options">null = es gelten die gemeinsamen.</param>
public sealed record GameData(PlayOptions? Options, double PlayedSeconds)
{
    public GameData() : this(null, 0) { }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }

    /// <summary>Leer unter einer Minute.</summary>
    public string Played => double.IsFinite(PlayedSeconds) && PlayedSeconds >= 60 && TimeSpan.FromSeconds(Math.Min(PlayedSeconds, 1e9)) is var time
        ? time.TotalHours >= 1 ? F($"{(int)time.TotalHours} Std. {time.Minutes} Min.") : F($"{time.Minutes} Min.") : "";
}

/// <summary>Eigene Einstellungen und Spielzeit je Spiel. Übersteht das Entfernen aus der Bibliothek.</summary>
public sealed class GameStore(string directory)
{
    public static GameStore Default => new(Path.Combine(Path.GetDirectoryName(AppSettings.DefaultPath)!, "games"));

    private string FileOf(string package) => Path.Combine(directory, $"{package}.json");

    public GameData Load(string package) => ApkReader.IsValidPackageName(package) ? SettingsFile.Load<GameData>(FileOf(package)) : new();

    public bool TryUpdate(string package, Func<GameData, GameData> change)
        => ApkReader.IsValidPackageName(package) && SettingsFile.TryUpdate(FileOf(package), change);
}
