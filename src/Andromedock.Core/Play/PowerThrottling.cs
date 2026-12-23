using System.Runtime.InteropServices;

namespace Andromedock.Core.Play;

/// <summary>
/// Bittet Windows, den Emulator nicht in den Sparmodus zu versetzen. Auf Prozessoren mit schnellen und
/// sparsamen Kernen landet er sonst womöglich auf den sparsamen. Eine offizielle Windows-Schnittstelle, herstellerneutral.
/// </summary>
internal static class PowerThrottling
{
    private const int ProcessPowerThrottling = 4;
    private const uint ExecutionSpeed = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct State
    {
        public uint Version, ControlMask, StateMask;
    }

    /// <returns>true, sobald der eigentliche Emulator-Prozess gefunden und umgestellt ist.</returns>
    public static bool TryDisable(string sdkRoot)
    {
        if (!OperatingSystem.IsWindows()) return false;
        bool done = false;
        EmulatorProcesses.ForEach(sdkRoot, process =>
        {
            var state = new State { Version = 1, ControlMask = ExecutionSpeed, StateMask = 0 };
            done |= SetProcessInformation(process.Handle, ProcessPowerThrottling, ref state, Marshal.SizeOf<State>());
        });
        return done;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessInformation(nint process, int informationClass, ref State state, int size);
}
