using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Andromedock.App;

/// <summary>Eckdaten des PCs für den Testbericht. Enthält bewusst keine Namen, Pfade oder Seriennummern.</summary>
internal static class HardwareInfo
{
    public static double RamGb => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (double)(1L << 30);

    /// <summary>Hauptmonitor in echten Pixeln, unabhängig von der Skalierung in Windows.</summary>
    public static (int Width, int Height) Display => (GetSystemMetrics(0), GetSystemMetrics(1));

    /// <summary>Aktuelle Bildwiederholrate des Hauptmonitors.</summary>
    public static int RefreshRate
    {
        get
        {
            // DEVMODEW: 220 Bytes, dmSize an Stelle 68, dmDisplayFrequency an Stelle 184.
            var mode = new byte[220];
            BitConverter.TryWriteBytes(mode.AsSpan(68), (ushort)mode.Length);
            const int currentSettings = -1;
            int rate = EnumDisplaySettings(null, currentSettings, mode) ? BitConverter.ToInt32(mode, 184) : 0;
            return Math.Clamp(rate, 60, 240);
        }
    }

    public static string Describe()
    {
        string cpu = Read(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString") ?? T("unbekannt");
        var gpus = Enumerable.Range(0, 8)
            .Select(i => Read($@"SYSTEM\CurrentControlSet\Control\Class\{{4d36e968-e325-11ce-bfc1-08002be10318}}\{i:0000}", "DriverDesc"))
            .OfType<string>().Distinct();
        return F($"{cpu}, {string.Join(" + ", gpus)}, {RamGb:0} GB RAM, Monitor {Display.Width}×{Display.Height} mit {RefreshRate} Hz, Windows {Environment.OSVersion.Version}");
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplaySettings(string? device, int mode, [In, Out] byte[] result);

    private static string? Read(string key, string name)
        => (Registry.GetValue($@"HKEY_LOCAL_MACHINE\{key}", name, null) as string)?.Trim();
}
