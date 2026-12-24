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
    public int Cores { get; init => field = Math.Clamp(value, 0, Play.HardwarePlan.MaxCores); }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }
}

/// <param name="Options">null = es gelten die gemeinsamen.</param>
public sealed record GameData(PlayOptions? Options, double PlayedSeconds)
{
    public const int KeptDays = 60;

    public GameData() : this(null, 0) { }

    /// <summary>Sekunden je Tag, nur für die letzten Wochen. PlayedSeconds zählt schon länger und enthält sie mit.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<DateOnly, double>? Days { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }

    /// <summary>Leer unter einer Minute.</summary>
    public string Played => Describe(PlayedSeconds);

    internal double SecondsOn(DateOnly day) => Days?.GetValueOrDefault(day) is { } seconds && double.IsFinite(seconds) ? Math.Clamp(seconds, 0, 86400) : 0;

    public GameData Add(double seconds, DateOnly today)
    {
        var days = (Days ?? []).Where(d => d.Key > today.AddDays(-KeptDays) && d.Key <= today).ToDictionary();
        days[today] = SecondsOn(today) + seconds;
        return this with { PlayedSeconds = PlayedSeconds + seconds, Days = days };
    }

    public GameData WithoutTime() => this with { PlayedSeconds = 0, Days = null };

    /// <returns>Leer unter einer Minute.</returns>
    public static string Describe(double seconds) => double.IsFinite(seconds) && seconds >= 60 && TimeSpan.FromSeconds(Math.Min(seconds, 1e9)) is var time
        ? time.TotalHours >= 1 ? F($"{(int)time.TotalHours} Std. {time.Minutes} Min.") : F($"{time.Minutes} Min.") : "";
}

/// <summary>Eigene Einstellungen und Spielzeit je Spiel. Übersteht das Entfernen aus der Bibliothek.</summary>
public sealed class GameStore(string directory)
{
    public static GameStore Default => new(Path.Combine(People.HomeOf(People.Current.Id), "games"));

    private string FileOf(string package) => Path.Combine(directory, $"{package}.json");

    public GameData Load(string package) => ApkReader.IsValidPackageName(package) ? SettingsFile.Load<GameData>(FileOf(package)) : new();

    public IReadOnlyList<(string Package, GameData Data)> LoadAll()
    {
        try
        {
            return Directory.Exists(directory) ? [.. Directory.EnumerateFiles(directory, "*.json").Select(f => Path.GetFileNameWithoutExtension(f))
                .Where(ApkReader.IsValidPackageName).Select(p => (p, Load(p)))] : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    public bool TryUpdate(string package, Func<GameData, GameData> change)
        => ApkReader.IsValidPackageName(package) && SettingsFile.TryUpdate(FileOf(package), change);
}
