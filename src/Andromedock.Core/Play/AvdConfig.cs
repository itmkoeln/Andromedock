using Andromedock.Core.Apk;

namespace Andromedock.Core.Play;

internal sealed record HardwarePlan(int RamMb, int Cores, int Width, int Height, int Dpi, int RefreshRate = 60,
    SoundOutput Sound = SoundOutput.Standard)
{
    /// <summary>Mehr nimmt der Emulator nicht. Bis 0.30.0 ließen sich 8 wählen.</summary>
    public const int MaxCores = 6;

    /// <summary>Spiele profitieren von 4 GB, auf kleinen PCs muss aber genug für Windows übrig bleiben.</summary>
    public static HardwarePlan For(int minimumRamMb, AppOrientation orientation, double hostRamGb, int logicalCores,
        RenderSettings? render = null)
    {
        bool strong = IsStrong(hostRamGb, logicalCores);
        int ram = strong ? 8192 : hostRamGb >= 11 ? 4096 : hostRamGb >= 7 ? 3072 : 2048;
        int cores = strong && logicalCores >= 20 ? 6 : Math.Clamp(logicalCores / 2, 2, 4);
        if (render is { RamMb: > 0 }) ram = Math.Min(render.RamMb, (int)Math.Round(hostRamGb) * 1024 / 2); // die Hälfte bleibt Windows
        if (render is { Cores: > 0 }) cores = Math.Clamp(render.Cores, 1, Math.Clamp(logicalCores, 1, MaxCores));
        var (length, lines) = (render ?? RenderSettings.Default).Size(AutoLines(hostRamGb, logicalCores));
        bool portrait = orientation == AppOrientation.Portrait;
        // Die Dichte wächst mit, damit Schrift und Schaltflächen gleich groß bleiben und nur schärfer werden.
        return new HardwarePlan(Math.Max(ram, minimumRamMb), cores, portrait ? lines : length, portrait ? length : lines, lines / 3,
            Math.Clamp(render?.RefreshRate ?? 60, 60, 240), render?.Sound ?? SoundOutput.Standard);
    }

    public static int AutoLines(double hostRamGb, int logicalCores) => IsStrong(hostRamGb, logicalCores) ? 1080 : 720;

    private static bool IsStrong(double hostRamGb, int logicalCores) => hostRamGb >= 30 && logicalCores >= 16;
}

internal static class AvdConfig
{
    /// <summary>
    /// Der Emulator kennt nur feste Dichtestufen und verweigert bei anderen womöglich den Start.
    /// Den genauen Wert setzt GameSession nach dem Hochfahren in Android selbst.
    /// </summary>
    internal static int BootDensity(int dpi)
        => new[] { 120, 160, 213, 240, 280, 320, 360, 400, 420, 440, 480, 560, 640 }.MinBy(d => Math.Abs(d - dpi));

    /// <summary>Ändert nur unsere Werte und lässt alles andere stehen, was der AVD-Manager geschrieben hat.</summary>
    public static string Patch(string config, HardwarePlan plan)
    {
        var values = new Dictionary<string, string>
        {
            ["hw.lcd.width"] = $"{plan.Width}",
            ["hw.lcd.height"] = $"{plan.Height}",
            ["hw.lcd.density"] = $"{BootDensity(plan.Dpi)}",
            ["hw.lcd.vsync"] = $"{plan.RefreshRate}",
            ["hw.ramSize"] = $"{plan.RamMb}",
            ["hw.cpu.ncore"] = $"{plan.Cores}",
            ["hw.gpu.enabled"] = "yes",
            ["hw.gpu.mode"] = "host",
            ["hw.keyboard"] = "yes",
            // Beide an: Ohne Eingang blieb im Test auch die Ausgabe stumm. Das Mikrofon des PCs
            // gibt der Emulator erst frei, wenn man es in seinen Einstellungen ausdrücklich erlaubt.
            ["hw.audioInput"] = "yes",
            ["hw.audioOutput"] = "yes",
            ["hw.camera.back"] = "none",
            ["hw.camera.front"] = "none",
            ["disk.dataPartition.size"] = "16G",
            ["showDeviceFrame"] = "no",
            ["skin.dynamic"] = "yes",
        };
        // Alte Rahmenangaben würden unsere Auflösung überschreiben.
        string[] removed = ["skin.name", "skin.path"];
        var lines = config.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0)
            .Where(l => l.Split('=')[0].Trim() is var key && !values.ContainsKey(key) && !removed.Contains(key));
        return string.Join('\n', lines.Concat(values.Select(v => $"{v.Key}={v.Value}"))) + "\n";
    }
}
