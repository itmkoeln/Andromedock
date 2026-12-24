using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Text;

namespace Andromedock.App;

internal enum WhpxResult { Ready, RestartRequired, Declined, Failed }

/// <summary>Schaltet die Windows-Hypervisor-Plattform ein. Startet den PC nie von selbst neu.</summary>
internal static class WhpxSetup
{
    private const int VirtualizationFirmwareEnabled = 21; // PF_VIRT_FIRMWARE_ENABLED
    private const int UacDeclined = 1223;                 // ERROR_CANCELLED
    private const int RestartRequired = 3010;

    /// <summary>Läuft schon ein Hypervisor, meldet Windows das Firmware-Merkmal nicht mehr zuverlässig.</summary>
    public static bool IsVirtualizationOffInFirmware
        => !(X86Base.IsSupported && X86Base.CpuId(1, 0).Ecx < 0) && !IsProcessorFeaturePresent(VirtualizationFirmwareEnabled);

    /// <summary>Fragt Windows selbst, auch wenn der Emulator noch gar nicht da ist.</summary>
    public static bool IsActive
    {
        get
        {
            const int hypervisorPresent = 0;
            try { return WHvGetCapability(hypervisorPresent, out int present, sizeof(int), out _) == 0 && present != 0; }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return false; } // die Funktion ist nicht eingeschaltet
        }
    }

    public static async Task<WhpxResult> EnableAsync()
    {
        // Das Skript steckt in der App, damit niemand die Datei vor dem Start mit Adminrechten austauschen kann.
        using var stream = typeof(WhpxSetup).Assembly.GetManifestResourceStream("enable-whpx.ps1")!;
        using var reader = new StreamReader(stream);
        string script = Convert.ToBase64String(Encoding.Unicode.GetBytes(await reader.ReadToEndAsync()));
        string powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        try
        {
            using var process = Process.Start(new ProcessStartInfo(powershell, $"-NoProfile -NonInteractive -EncodedCommand {script}")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            if (process is null) return WhpxResult.Failed;
            await process.WaitForExitAsync();
            return process.ExitCode switch
            {
                0 => WhpxResult.Ready,
                RestartRequired => WhpxResult.RestartRequired,
                _ => WhpxResult.Failed,
            };
        }
        catch (Win32Exception e)
        {
            return e.NativeErrorCode == UacDeclined ? WhpxResult.Declined : WhpxResult.Failed;
        }
    }

    [DllImport("WinHvPlatform.dll")]
    private static extern int WHvGetCapability(int code, out int value, int size, out int written);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsProcessorFeaturePresent(int feature);
}
