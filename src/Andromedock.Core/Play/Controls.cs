using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Andromedock.Core.Apk;

namespace Andromedock.Core.Play;

/// <summary>Was eine Taste auf dem Bildschirm macht.</summary>
public enum BindingKind
{
    /// <summary>Der Finger liegt auf, solange die Taste gedrückt ist.</summary>
    Hold,
    /// <summary>Einmal drücken legt den Finger auf, noch einmal hebt ihn ab.</summary>
    Latch,
    /// <summary>Tippt schnell hintereinander, solange die Taste gedrückt ist.</summary>
    Rapid,
    /// <summary>Wischt von der Stelle zum Ziel.</summary>
    Swipe,
    /// <summary>Hält den Steuerkreis eines Spiels und zieht ihn in die gewünschte Richtung.</summary>
    Stick,
    /// <summary>Tippt nacheinander auf mehrere Stellen. Ein Druck spielt die Folge einmal ab.</summary>
    Macro,
}

/// <param name="Wait">Millisekunden vom vorigen Tippen bis zu diesem.</param>
public sealed record MacroStep(double X, double Y, int Wait);

/// <param name="Input">"Key:" und der Tastencode von Windows, "Pad:" und der Name des Knopfs oder "Stick:" und Wasd, Arrows oder Pad.</param>
/// <param name="X">Lage auf dem Android-Bildschirm von 0 bis 1, damit sie bei jeder Auflösung stimmt.</param>
public sealed partial record TouchBinding(string Input, double X, double Y)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public BindingKind Kind { get; init; }

    /// <summary>Beim Wischen das Ziel, beim Stick ein Punkt auf dem Rand des Kreises.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ToX { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ToY { get; init; }

    /// <summary>Beim Makro alles nach dem ersten Tippen.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MacroStep[]? Steps { get; init; }

    public const int MaxSteps = 11, MinWait = 100, MaxWait = 10_000;

    /// <summary>Tasten für oben, links, unten, rechts. Leer beim Stick des Gamepads.</summary>
    internal static int[] KeysOf(string input) => input switch { "Stick:Wasd" => [87, 65, 83, 68], "Stick:Arrows" => [38, 37, 40, 39], _ => [] };

    /// <summary>Alle Tastencodes, die diese Belegung benutzt.</summary>
    [JsonIgnore]
    public IReadOnlyList<int> Keys => Input.StartsWith("Key:", StringComparison.Ordinal) ? [int.Parse(Input[4..])] : KeysOf(Input);

    /// <summary>Beide hören auf dieselbe Taste.</summary>
    public bool Collides(TouchBinding other) => Input == other.Input || Keys.Intersect(other.Keys).Any();

    internal bool IsValid => Input is not null && Enum.IsDefined(Kind) && IsPart(X) && IsPart(Y)
        && (Kind == BindingKind.Stick ? StickName() : InputName()).IsMatch(Input)
        && (Kind is BindingKind.Swipe or BindingKind.Stick
            ? ToX is { } x && ToY is { } y && IsPart(x) && IsPart(y) && (x, y) != (X, Y)
            : ToX is null && ToY is null)
        && (Kind == BindingKind.Macro
            ? Steps is { Length: >= 1 and <= MaxSteps } && Steps.All(s => s is { Wait: >= MinWait and <= MaxWait } && IsPart(s.X) && IsPart(s.Y))
            : Steps is null);

    private static bool IsPart(double value) => value is >= 0 and <= 1;

    [GeneratedRegex(@"\A(Key:([1-9]|[1-9]\d|1\d\d|2[0-4]\d|25[0-4])|Pad:[A-Za-z]{1,12})\z")]
    private static partial Regex InputName();

    [GeneratedRegex(@"\AStick:(Wasd|Arrows|Pad)\z")]
    private static partial Regex StickName();
}

/// <summary>Belegung je Spiel. Liegt neben der Bibliothek, übersteht aber das Entfernen daraus.</summary>
public sealed class ControlStore(string directory)
{
    public const int Limit = 40;
    internal static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter(allowIntegerValues: false) } };

    public static ControlStore Default => new(Path.Combine(Path.GetDirectoryName(AppSettings.DefaultPath)!, "controls"));

    private string FileOf(string package) => Path.Combine(directory, $"{package}.json");

    public IReadOnlyList<TouchBinding> Load(string package)
    {
        if (!ApkReader.IsValidPackageName(package)) return [];
        try { return Read(JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(FileOf(package)))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    /// <summary>Einzelne unbekannte oder ungültige Belegungen fallen weg, der Rest bleibt.</summary>
    internal static IReadOnlyList<TouchBinding> Read(JsonElement list)
    {
        var result = new List<TouchBinding>();
        if (list.ValueKind != JsonValueKind.Array) return result;
        foreach (var item in list.EnumerateArray())
        {
            TouchBinding? binding;
            try { binding = item.Deserialize<TouchBinding>(Json); }
            catch (JsonException) { continue; }
            if (binding is { IsValid: true } && result.Count < Limit && !result.Exists(binding.Collides)) result.Add(binding);
        }
        return result;
    }

    private static bool IsBroken(string file)
    {
        try { return File.Exists(file) && JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(file)).ValueKind != JsonValueKind.Array; }
        catch (JsonException) { return true; }
    }

    public bool TrySave(string package, IReadOnlyList<TouchBinding> bindings)
    {
        if (!ApkReader.IsValidPackageName(package)) return false;
        try
        {
            if (IsBroken(FileOf(package))) SettingsFile.KeepCopy(FileOf(package));
            if (bindings.Count == 0) { File.Delete(FileOf(package)); return true; }
            return SettingsFile.TryWrite(FileOf(package), JsonSerializer.Serialize(bindings, Json));
        }
        catch (DirectoryNotFoundException) when (bindings.Count == 0) { return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}

/// <summary>
/// Macht aus gedrückten Tasten Finger auf dem Bildschirm. Jede Belegung bekommt ihren eigenen, so gehen mehrere zugleich.
/// Wischen, Schnellfeuer und Makros laufen über die Zeit weiter, dafür Tick aufrufen, solange IsMoving gilt.
/// </summary>
public sealed class TouchMapper(IReadOnlyList<TouchBinding> bindings, int width, int height)
{
    internal const int RapidMs = 50, SwipeMs = 120, TapMs = 60;
    private const int FirstFinger = 1; // 0 gehört der Maus
    private const double DeadZone = 0.2;
    private readonly Dictionary<TouchBinding, Finger> _fingers = [];
    private readonly HashSet<string> _pressed = [];

    /// <summary>Der linke Stick des Gamepads steuert das Spiel statt des Zeigers.</summary>
    public bool UsesPadStick { get; } = bindings.Any(b => b.Input == "Stick:Pad");

    public bool IsAnyDown => _fingers.Count > 0;
    public bool IsMoving => _fingers.Any(f => f.Key.Kind is BindingKind.Rapid or BindingKind.Swipe or BindingKind.Macro || f.Value.Next is not null);

    /// <param name="now">Fortlaufende Zeit in Millisekunden.</param>
    /// <returns>Leer, wenn die Taste nicht belegt ist oder sich nichts ändert, etwa bei der Tastenwiederholung.</returns>
    public Contact[] Change(string input, bool down, long now)
    {
        if (down ? !_pressed.Add(input) : !_pressed.Remove(input)) return [];
        if (bindings.FirstOrDefault(b => b.Kind == BindingKind.Stick && b.Keys.Any(k => input == $"Key:{k}")) is { } stick)
        {
            bool[] held = [.. stick.Keys.Select(k => _pressed.Contains($"Key:{k}"))]; // oben, links, unten, rechts
            return MoveStick(stick, (held[3] ? 1 : 0) - (held[1] ? 1 : 0), (held[0] ? 1 : 0) - (held[2] ? 1 : 0));
        }
        if (bindings.FirstOrDefault(b => b.Input == input) is not { } binding) return [];
        bool lies = _fingers.ContainsKey(binding);
        return (binding.Kind, down) switch
        {
            (BindingKind.Latch, true) => lies ? Lift(binding) : Press(binding, now),
            (BindingKind.Latch, false) or (BindingKind.Swipe or BindingKind.Macro, false) => [], // Wisch und Makro laufen immer bis zum Ende
            (_, true) => lies ? [] : Press(binding, now),
            _ => lies ? Lift(binding) : [],
        };
    }

    /// <param name="x">Linker Stick des Gamepads von -1 bis 1, rechts ist positiv.</param>
    /// <param name="y">Oben ist positiv.</param>
    public Contact[] MovePadStick(double x, double y) => bindings.FirstOrDefault(b => b.Input == "Stick:Pad") is { } stick ? MoveStick(stick, x, y) : [];

    public Contact[] Tick(long now)
    {
        var changes = new List<Contact>();
        foreach (var (binding, finger) in _fingers.ToList())
        {
            long passed = now - finger.Since;
            if (finger.Next is { } next)
            {
                finger.Next = null;
                Move(finger, next);
            }
            else if (binding.Kind == BindingKind.Rapid && finger.IsDown != (passed / RapidMs % 2 == 0))
            {
                finger.IsDown = !finger.IsDown;
                changes.Add(finger.Contact);
            }
            else if (binding.Kind == BindingKind.Macro)
            {
                long since = now - finger.StepAt;
                if (finger.IsDown && since >= TapMs)
                {
                    if (finger.Step == binding.Steps!.Length) { changes.AddRange(Lift(binding)); continue; }
                    finger.IsDown = false;
                    changes.Add(finger.Contact);
                }
                else if (!finger.IsDown && binding.Steps![finger.Step] is var step && since >= step.Wait)
                {
                    (finger.IsDown, finger.At, finger.StepAt) = (true, At(step.X, step.Y), now);
                    finger.Step++;
                    changes.Add(finger.Contact);
                }
            }
            else if (binding.Kind == BindingKind.Swipe)
            {
                var (from, to) = (At(binding.X, binding.Y), At(binding.ToX!.Value, binding.ToY!.Value));
                if (finger.At == to) changes.AddRange(Lift(binding)); // erst nach dem Zielpunkt abheben
                else if (Math.Min(1, (double)passed / SwipeMs) is var part)
                    Move(finger, ((int)Math.Round(from.X + (to.X - from.X) * part), (int)Math.Round(from.Y + (to.Y - from.Y) * part)));
            }
        }
        return [.. changes];

        void Move(Finger finger, (int, int) at)
        {
            if (finger.At == at) return;
            finger.At = at;
            changes.Add(finger.Contact);
        }
    }

    public Contact[] ReleaseAll()
    {
        Contact[] lifted = [.. _fingers.Values.Where(f => f.IsDown).Select(f => f.Contact with { Down = false })];
        _fingers.Clear();
        _pressed.Clear();
        return lifted;
    }

    private Contact[] MoveStick(TouchBinding stick, double x, double y)
    {
        double length = Math.Sqrt(x * x + y * y);
        if (length < DeadZone) return _fingers.ContainsKey(stick) ? Lift(stick) : [];
        var center = At(stick.X, stick.Y);
        double radius = Math.Sqrt(Math.Pow((stick.ToX!.Value - stick.X) * width, 2) + Math.Pow((stick.ToY!.Value - stick.Y) * height, 2)) / Math.Max(1, length);
        var target = Inside(center.X + x * radius, center.Y - y * radius);
        if (_fingers.TryGetValue(stick, out var finger))
        {
            if (finger.Next is not null) { finger.Next = target; return []; }
            if (finger.At == target) return [];
            finger.At = target;
            return [finger.Contact];
        }
        // Erst in der Mitte aufsetzen, dann ziehen: Viele Spiele nehmen den ersten Punkt als Mittelpunkt.
        var first = Press(stick, 0);
        _fingers[stick].Next = target;
        return first;
    }

    private Contact[] Press(TouchBinding binding, long now)
    {
        int number = FirstFinger;
        while (_fingers.Values.Any(f => f.Number == number)) number++;
        var finger = _fingers[binding] = new Finger { Number = number, Since = now, StepAt = now, At = At(binding.X, binding.Y) };
        return [finger.Contact];
    }

    private Contact[] Lift(TouchBinding binding) => _fingers.Remove(binding, out var finger) && finger.IsDown ? [finger.Contact with { Down = false }] : [];

    private (int X, int Y) At(double x, double y) => Inside(x * width, y * height);

    private (int X, int Y) Inside(double x, double y)
        => (Math.Clamp((int)Math.Round(x), 0, Math.Max(0, width - 1)), Math.Clamp((int)Math.Round(y), 0, Math.Max(0, height - 1)));

    private sealed class Finger
    {
        public required int Number { get; init; }
        public required long Since { get; init; }
        /// <summary>Beim Makro: wann das letzte Tippen begann und wie viele Schritte schon dran waren.</summary>
        public long StepAt { get; set; }
        public int Step { get; set; }
        public (int X, int Y) At { get; set; }
        /// <summary>Wohin es beim nächsten Tick geht.</summary>
        public (int X, int Y)? Next { get; set; }
        public bool IsDown { get; set; } = true;
        public Contact Contact => new(At.X, At.Y, Number, IsDown);
    }
}

/// <summary>Bewegt den Zeiger mit einem Stick.</summary>
public static class StickPointer
{
    private const double DeadZone = 0.2, ScreensPerSecond = 1.1;

    /// <param name="x">Auslenkung von -1 bis 1, y nach oben positiv.</param>
    public static (double X, double Y) Step(double x, double y, double seconds, double left, double top, PixelRect screen)
    {
        double length = Math.Min(1, Math.Sqrt(x * x + y * y));
        if (length > DeadZone)
        {
            // Quadratisch: kleine Ausschläge zielen genau, volle sind schnell.
            double strength = (length - DeadZone) / (1 - DeadZone), distance = strength * strength * ScreensPerSecond * screen.Height * seconds;
            left += x / length * distance;
            top -= y / length * distance;
        }
        return (Math.Clamp(left, screen.Left, screen.Right - 1), Math.Clamp(top, screen.Top, screen.Bottom - 1));
    }
}
