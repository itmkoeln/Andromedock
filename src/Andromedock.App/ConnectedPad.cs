using System.Runtime.InteropServices;
using Andromedock.Core.Play;

namespace Andromedock.App;

/// <summary>
/// Das gerade verbundene Gamepad. Xbox hat Vorrang: Übersetzer wie Steam melden ein PlayStation-Gamepad zusätzlich als Xbox an,
/// und jeder Knopfdruck käme sonst doppelt.
/// </summary>
internal sealed class ConnectedPad : IDisposable
{
    private int _slot = -1;
    private PlayStationReader? _playStation;
    private int _reads;
    private long _skipUntil;

    public bool TryRead(out PadState state)
    {
        state = default;
        if (_slot >= 0)
        {
            if (XInputGetState((uint)_slot, out var raw) != 0) { _slot = -1; return false; }
            var buttons = (PadButton)raw.Buttons;
            if (raw.LeftTrigger >= PadState.TriggerPoint) buttons |= PadButton.LT;
            if (raw.RightTrigger >= PadState.TriggerPoint) buttons |= PadButton.RT;
            state = new PadState(buttons, raw.LeftX / 32767.0, raw.LeftY / 32767.0);
            return true;
        }
        if (_playStation is null) return false;
        // Ab und zu nachsehen, ob inzwischen ein Übersetzer übernommen hat.
        if (_playStation.TryGet(out state) && (++_reads % 500 != 0 || FindXbox() < 0)) return true;
        // Sonst würde es gleich wieder gefunden, und die Suche liefe ohne Pause.
        if (!_playStation.HasReported) _skipUntil = Environment.TickCount64 + 10_000;
        _playStation.Dispose();
        _playStation = null;
        return false;
    }

    public bool TryFind(out bool isPlayStation)
    {
        isPlayStation = false;
        if ((_slot = FindXbox()) >= 0) return true;
        _playStation?.Dispose();
        _playStation = Environment.TickCount64 < _skipUntil ? null : PlayStationReader.Find();
        return isPlayStation = _playStation is not null;
    }

    public void Dispose() => _playStation?.Dispose();

    private static int FindXbox()
    {
        try { return Enumerable.Range(0, 4).FirstOrDefault(i => XInputGetState((uint)i, out _) == 0, -1); }
        catch (DllNotFoundException) { return -1; } // Windows ohne XInput
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XboxState { public uint Packet; public ushort Buttons; public byte LeftTrigger, RightTrigger; public short LeftX, LeftY, RightX, RightY; }

    [DllImport("xinput1_4.dll")] private static extern uint XInputGetState(uint slot, out XboxState state);
}
