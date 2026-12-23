using System.Text.Json;
using System.Text.RegularExpressions;
using Andromedock.Core.Apk;

namespace Andromedock.Core.Play;

/// <param name="Input">"Key:" und der Tastencode von Windows oder "Pad:" und der Name des Knopfs.</param>
/// <param name="X">Lage auf dem Android-Bildschirm von 0 bis 1, damit sie bei jeder Auflösung stimmt.</param>
public sealed record TouchBinding(string Input, double X, double Y);

/// <summary>Belegung je Spiel. Liegt neben der Bibliothek, übersteht aber das Entfernen daraus.</summary>
public sealed partial class ControlStore(string directory)
{
    public const int Limit = 40;
    public static ControlStore Default => new(Path.Combine(Path.GetDirectoryName(AppSettings.DefaultPath)!, "controls"));

    private string FileOf(string package) => Path.Combine(directory, $"{package}.json");

    public IReadOnlyList<TouchBinding> Load(string package)
    {
        if (!ApkReader.IsValidPackageName(package)) return [];
        try
        {
            var read = JsonSerializer.Deserialize<List<TouchBinding?>>(File.ReadAllText(FileOf(package))) ?? [];
            return [.. read.OfType<TouchBinding>().Where(IsValid).DistinctBy(b => b.Input).Take(Limit)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    public bool TrySave(string package, IReadOnlyList<TouchBinding> bindings)
    {
        if (!ApkReader.IsValidPackageName(package)) return false;
        try
        {
            if (bindings.Count == 0) { File.Delete(FileOf(package)); return true; }
            Directory.CreateDirectory(directory);
            string temp = FileOf(package) + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(bindings));
            File.Move(temp, FileOf(package), overwrite: true);
            return true;
        }
        catch (DirectoryNotFoundException) when (bindings.Count == 0) { return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static bool IsValid(TouchBinding b) => b.Input is not null && InputName().IsMatch(b.Input) && b.X is >= 0 and <= 1 && b.Y is >= 0 and <= 1;

    [GeneratedRegex(@"\A(Key:\d{1,3}|Pad:[A-Za-z]{1,12})\z")]
    private static partial Regex InputName();
}

/// <summary>Macht aus gedrückten Tasten Finger auf dem Bildschirm. Jede Taste bekommt ihren eigenen, so gehen mehrere zugleich.</summary>
public sealed class TouchMapper(IReadOnlyList<TouchBinding> bindings, int width, int height)
{
    private const int FirstFinger = 1; // 0 gehört der Maus
    private readonly Dictionary<string, Contact> _down = [];

    public bool IsAnyDown => _down.Count > 0;

    /// <returns>null, wenn die Taste nicht belegt ist oder sich nichts ändert, etwa bei der Tastenwiederholung.</returns>
    public Contact? Change(string input, bool down)
    {
        if (!down) return _down.Remove(input, out var held) ? held with { Down = false } : null;
        if (_down.ContainsKey(input) || bindings.FirstOrDefault(b => b.Input == input) is not { } binding) return null;
        int finger = FirstFinger;
        while (_down.Values.Any(t => t.Finger == finger)) finger++;
        return _down[input] = new Contact(Scale(binding.X, width), Scale(binding.Y, height), finger, true);

        static int Scale(double part, int size) => Math.Clamp((int)Math.Round(part * size), 0, Math.Max(0, size - 1));
    }

    public Contact[] ReleaseAll()
    {
        Contact[] lifted = [.. _down.Values.Select(t => t with { Down = false })];
        _down.Clear();
        return lifted;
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
