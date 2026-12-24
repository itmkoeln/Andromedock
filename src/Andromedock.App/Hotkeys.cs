using System.Runtime.InteropServices;

namespace Andromedock.App;

/// <summary>
/// Tasten, die Windows an unser Fenster schickt, obwohl der Emulator den Fokus hat. Jede kann nur einem Programm gehören:
/// Beim Wechsel zwischen zwei Spielen hält das andere Fenster sie noch einen Augenblick fest, deshalb wird es weiter versucht.
/// </summary>
/// <param name="owner">Unser Fenster. Es bekommt die Kennung, die zugleich der Tastencode ist.</param>
internal sealed class Hotkeys(nint owner, params int[] keys)
{
    private const int NoRepeat = 0x4000, Patience = 10;
    private readonly HashSet<int> _mine = [];
    private int _tries;

    /// <summary>Tasten, die auch nach mehreren Versuchen ein anderes Programm behält.</summary>
    public IReadOnlyList<int> Blocked => _tries >= Patience ? [.. keys.Where(k => !_mine.Contains(k))] : [];

    /// <summary>Regelmäßig aufrufen.</summary>
    public void Update(bool active)
    {
        if (!active)
        {
            foreach (int key in _mine) UnregisterHotKey(owner, key);
            _mine.Clear();
            _tries = 0;
            return;
        }
        if (_mine.Count == keys.Length) return;
        foreach (int key in keys)
            if (!_mine.Contains(key) && RegisterHotKey(owner, key, NoRepeat, key)) _mine.Add(key);
        _tries = _mine.Count == keys.Length ? 0 : Math.Min(Patience, _tries + 1);
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint window, int id, int modifiers, int key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window, int id);
}
