using System.ComponentModel;
using System.Diagnostics;

namespace Andromedock.Core.Play;

internal static class EmulatorProcesses
{
    /// <summary>Führt die Aktion für jeden Prozess unseres eigenen Emulators aus, nicht für den von Android Studio.</summary>
    public static void ForEach(string sdkRoot, Action<Process> action)
    {
        string emulators = Path.GetFullPath(Path.Combine(sdkRoot, "emulator")) + Path.DirectorySeparatorChar;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                if (!process.ProcessName.StartsWith("qemu-system-", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    if (process.MainModule?.FileName.StartsWith(emulators, StringComparison.OrdinalIgnoreCase) == true) action(process);
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
            }
        }
    }
}
