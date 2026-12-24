using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Andromedock.Core;

/// <param name="Id">Teil von Ordnernamen. Leer bei der ersten Person, ihr gehört alles, was es schon vor den Profilen gab.</param>
/// <param name="MinutesPerDay">Nur bei Kindern, 0 = ohne Grenze.</param>
public sealed partial record Person(string Id, string Name, [property: JsonConverter(typeof(Person.CarefulFlag))] bool IsChild = false,
    [property: JsonConverter(typeof(Person.CarefulMinutes))] int MinutesPerDay = 0)
{
    public const int MaxName = 30, MaxMinutes = 12 * 60, UsualMinutes = 60;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }

    internal bool IsValid => Id is not null && IdPattern().IsMatch(Id) && Name is { Length: > 0 and <= MaxName } && MinutesPerDay is >= 0 and <= MaxMinutes && !(Id.Length == 0 && IsChild);

    /// <summary>Ein unbrauchbarer Name oder eine unmögliche Spielzeit darf niemanden samt seinen Spielständen verschwinden lassen.</summary>
    internal Person Repaired() => this with
    {
        Name = Name is not { Length: > 0 } ? $"{T("Profil")} {Id}".Trim() : Name.Length > MaxName ? Name[..MaxName] : Name,
        MinutesPerDay = MinutesPerDay < 0 ? UsualMinutes : Math.Min(MinutesPerDay, MaxMinutes),
        IsChild = IsChild && Id is not "", // die erste Person ist nie ein Kind
    };

    [GeneratedRegex(@"\A([a-z0-9]{1,16})?\z")]
    private static partial Regex IdPattern();

    /// <summary>Ist die Angabe beschädigt, bleibt der Schutz lieber an.</summary>
    internal sealed class CarefulFlag : JsonConverter<bool>
    {
        public override bool Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            bool isChild = reader.TokenType != JsonTokenType.False;
            reader.Skip();
            return isChild;
        }

        public override void Write(Utf8JsonWriter writer, bool value, JsonSerializerOptions options) => writer.WriteBooleanValue(value);
    }

    /// <summary>0 hieße ohne Grenze, das darf aus einer beschädigten Angabe nicht werden.</summary>
    internal sealed class CarefulMinutes : JsonConverter<int>
    {
        public override int Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            int minutes = reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int value) ? value : UsualMinutes;
            reader.Skip();
            return minutes;
        }

        public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
    }
}

/// <summary>
/// Wer Andromedock an diesem PC benutzt. Jede Person hat ihr eigenes Android mit eigenem Google-Konto und eigenen Spielständen.
/// Die PIN hält Kinder ab, ist aber kein Schloss: Wer sich mit Windows auskennt, kann diese Datei löschen.
/// </summary>
public sealed record People
{
    public const int MinPin = 4;
    private const int Rounds = 100_000;

    public static string DefaultPath => Path.Combine(Root, "people.json");
    private static string Root => Path.GetDirectoryName(AppSettings.DefaultPath)!;

    [JsonInclude]
    public Person[] All { get; private init; } = [];

    /// <summary>Salz und Prüfwert, nie die PIN selbst.</summary>
    [JsonInclude]
    public string? Pin { get; private init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }

    public bool HasPin => Pin is not null;
    public bool HasChildren => All.Any(p => p.IsChild);

    public Person Find(string? id) => All.FirstOrDefault(p => p.Id == id) ?? All[0];

    private static string CopyOf(string path) => path + ".kopie";

    /// <summary>Ist die Datei nicht zu lesen, gilt die letzte lesbare Fassung. Ohne sie wären alle Profile und der Schutz der Kinder weg.</summary>
    public static People Load(string path)
    {
        if (!SettingsFile.TryLoad(path, out People people)) people = SettingsFile.Load<People>(CopyOf(path));
        else Remember(path);
        return people.Clean();
    }

    public static bool TryUpdate(string path, Func<People, People> change)
    {
        using var gate = new SettingsFile.Gate(path); // das zweite Fenster stellt vielleicht gerade dieselbe Datei wieder her
        if (File.Exists(CopyOf(path)) && SettingsFile.IsBroken<People>(path) && SettingsFile.TryLoad(CopyOf(path), out People saved))
        {
            SettingsFile.KeepCopy(path);
            if (!SettingsFile.TrySave(path, saved)) return false;
        }
        bool done = SettingsFile.TryUpdate<People>(path, p => change(p.Clean()));
        if (done) Remember(path);
        return done;
    }

    private static void Remember(string path)
    {
        try
        {
            if (File.Exists(path) && File.GetLastWriteTimeUtc(path) != File.GetLastWriteTimeUtc(CopyOf(path))) File.Copy(path, CopyOf(path), overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // beim nächsten Mal wieder
    }

    /// <summary>Wer in diesem Programm spielt. Einmal beim Start gesetzt, denn ein zweites Fenster gehört jemand anderem.</summary>
    public static string? ActiveId { get; set; }

    /// <summary>Wer gerade spielt.</summary>
    public static Person Current => Load(DefaultPath).Find(ActiveId ?? AppSettings.Load(AppSettings.DefaultPath).Person);

    /// <summary>Ordner für Bibliothek und Spielzeit einer Person.</summary>
    public static string HomeOf(string id) => id.Length == 0 ? Root : Path.Combine(Root, "people", id);

    public People With(Person person) => this with { All = All.Any(p => p.Id == person.Id) ? [.. All.Select(p => p.Id == person.Id ? person : p)] : [.. All, person] };

    /// <summary>Die erste Person lässt sich nicht entfernen.</summary>
    public People Without(string id) => id.Length == 0 ? this : this with { All = [.. All.Where(p => p.Id != id)] };

    public static string NewId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();

    public static bool IsPin(string pin) => pin.Length is >= MinPin and <= 12 && pin.All(char.IsAsciiDigit);

    public People WithPin(string pin)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        return this with { Pin = $"{Convert.ToBase64String(salt)}:{Convert.ToBase64String(Hash(pin, salt))}" };
    }

    public bool Matches(string pin)
    {
        if (Pin?.Split(':') is not [var salt, var expected]) return false;
        try { return CryptographicOperations.FixedTimeEquals(Hash(pin, Convert.FromBase64String(salt)), Convert.FromBase64String(expected)); }
        catch (FormatException) { return false; }
    }

    private static byte[] Hash(string pin, byte[] salt) => Rfc2898DeriveBytes.Pbkdf2(pin, salt, Rounds, HashAlgorithmName.SHA256, 32);

    /// <summary>Die erste Person gibt es immer, und zwar vorn.</summary>
    private People Clean()
    {
        var valid = (All ?? []).Where(p => p is not null).Select(p => p.Repaired()).Where(p => p.IsValid).DistinctBy(p => p.Id).ToList();
        var first = valid.Find(p => p.Id.Length == 0) ?? new Person("", T("Ich"));
        return this with { All = [first, .. valid.Where(p => p.Id.Length > 0)] };
    }
}

/// <summary>Spielzeit eines Kindes am heutigen Tag.</summary>
public sealed record DayUse
{
    public DateOnly Day { get; init; }
    public double Seconds { get; init; }
    /// <summary>Von den Eltern zusätzlich erlaubt.</summary>
    public int ExtraMinutes { get; init; }

    public static string PathOf(Person person) => Path.Combine(People.HomeOf(person.Id), "heute.json");

    /// <summary>Am nächsten Tag beginnt alles von vorn.</summary>
    public static DayUse Load(string path, DateOnly today) => SettingsFile.Load<DayUse>(path) is var use && use.Day == today ? use : new DayUse { Day = today };

    public static bool TryUpdate(string path, DateOnly today, Func<DayUse, DayUse> change)
        => SettingsFile.TryUpdate<DayUse>(path, u => change(u.Day == today ? u : new DayUse { Day = today }));

    /// <returns>null ohne Grenze, sonst nie unter 0.</returns>
    public TimeSpan? Left(Person person)
    {
        if (!person.IsChild || person.MinutesPerDay == 0) return null;
        double left = (person.MinutesPerDay + ExtraMinutes) * 60 - Seconds;
        return TimeSpan.FromSeconds(Math.Max(0, left));
    }
}
