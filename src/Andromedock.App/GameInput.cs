using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using System.Windows.Input;
using Andromedock.Core.Play;

namespace Andromedock.App;

/// <summary>
/// Tastatur und Gamepad für das Spiel. Greift nur ein, solange das Spielfenster vorn ist, und verarbeitet nur belegte Tasten.
/// Alles andere geht unverändert an Windows und den Emulator.
/// </summary>
public sealed class GameInput : IDisposable
{
    private const int KeyboardHook = 13, KeyDown = 0x0100, KeyUp = 0x0101, SysKeyDown = 0x0104, SysKeyUp = 0x0105, Quit = 0x0012;
    private const uint LeftDown = 0x0002, LeftUp = 0x0004;

    /// <summary>A, B und Menü haben feste Aufgaben: Zeiger, Zurück und Bedienleiste.</summary>
    private static readonly PadButton[] Mappable =
    [
        PadButton.X, PadButton.Y, PadButton.LB, PadButton.RB, PadButton.LT, PadButton.RT, PadButton.View, PadButton.LS, PadButton.RS,
        PadButton.Up, PadButton.Down, PadButton.Left, PadButton.Right,
    ];

    /// <summary>Welche Beschriftung zum zuletzt gefundenen Gamepad passt.</summary>
    private static volatile bool _isPlayStation;

    private readonly nint _game;
    private readonly Func<PixelRect> _screen;
    private readonly int _width, _height;
    private readonly Func<Contact[], Task> _send;
    private readonly Channel<Func<TouchMapper, long, Contact[]>> _changes = Channel.CreateUnbounded<Func<TouchMapper, long, Contact[]>>(new() { SingleReader = true });
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private readonly CancellationTokenSource _stop = new();
    private readonly HashSet<int> _swallowed = [];
    private readonly HookCallback _callback; // Feld, damit der Garbage Collector den Rückruf nicht einsammelt
    private volatile HashSet<int> _keys = [];
    private volatile TouchMapper _mapper;
    private volatile bool _paused;
    private uint _hookThread;

    /// <param name="send">Schickt Berührungen an Android.</param>
    /// <param name="screen">Lage des Spielbilds, wenn es nicht das Fenster des Emulators selbst ist.</param>
    public GameInput(nint game, int width, int height, Func<Contact[], Task> send, Func<PixelRect>? screen = null)
    {
        _screen = screen ?? (() => EmulatorWindow.ScreenOf(game) ?? EmulatorWindow.BoundsOf(game));
        (_game, _width, _height, _send, _callback) = (game, width, height, send, OnKey);
        _mapper = new TouchMapper([], width, height);
        _ = Task.Run(SendAsync);
        new Thread(RunHook) { IsBackground = true, Name = "Tastatur" }.Start();
        new Thread(RunPad) { IsBackground = true, Name = "Gamepad" }.Start();
    }

    public event Action? BackPressed, MenuPressed;

    /// <summary>Ein belegbarer Knopf des Gamepads, auch während der Bearbeitung der Belegung.</summary>
    public event Action<string>? PadPressed;

    /// <summary>Während der Bearbeitung der Belegung sollen Tasten nicht im Spiel landen.</summary>
    public bool Paused
    {
        get => _paused;
        set
        {
            _paused = value;
            if (value) _changes.Writer.TryWrite((mapper, _) => mapper.ReleaseAll());
        }
    }

    public void Use(IReadOnlyList<TouchBinding> bindings)
    {
        // Der alte hebt erst seine Finger ab, sonst blieben sie auf dem Bildschirm liegen.
        _changes.Writer.TryWrite((mapper, _) =>
        {
            _mapper = new TouchMapper(bindings, _width, _height);
            return mapper.ReleaseAll();
        });
        _keys = [.. bindings.SelectMany(b => b.Keys)];
    }

    /// <summary>F8 bis F11, Esc und die Umschalttasten haben schon eine Aufgabe.</summary>
    public static bool CanBind(Key key) => key is not (Key.None or Key.F8 or Key.F9 or Key.F10 or Key.F11 or Key.Escape or Key.LWin or Key.RWin or Key.LeftAlt or Key.RightAlt
        or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.System or Key.ImeProcessed or Key.DeadCharProcessed);

    public static string NameOf(string input)
    {
        if (input.StartsWith("Stick:", StringComparison.Ordinal))
            return input switch { "Stick:Wasd" => "WASD", "Stick:Arrows" => "↑←↓→", _ => T("Linker Stick") };
        if (input.StartsWith("Pad:", StringComparison.Ordinal))
            return (input[4..], _isPlayStation) switch
            {
                ("Up", _) => "▲", ("Down", _) => "▼", ("Left", _) => "◀", ("Right", _) => "▶",
                ("X", true) => "□", ("Y", true) => "△", ("LB", true) => "L1", ("RB", true) => "R1", ("LT", true) => "L2", ("RT", true) => "R2",
                ("LS", true) => "L3", ("RS", true) => "R3", ("View", true) => "Share",
                var (name, _) => name,
            };
        var key = KeyInterop.KeyFromVirtualKey(int.Parse(input[4..]));
        return key switch
        {
            >= Key.D0 and <= Key.D9 => $"{key - Key.D0}",
            >= Key.NumPad0 and <= Key.NumPad9 => $"Num {key - Key.NumPad0}",
            Key.Space => T("Leer"),
            Key.Return => "Enter",
            Key.Back => T("Rück"),
            Key.Tab => "Tab",
            Key.Up => "↑", Key.Down => "↓", Key.Left => "←", Key.Right => "→",
            _ => $"{(char)MapVirtualKey((uint)KeyInterop.VirtualKeyFromKey(key), 2)}" is var c && !char.IsControl(c[0]) ? c : $"{key}",
        };
    }

    public void Dispose()
    {
        _stop.Cancel();
        _changes.Writer.TryWrite((mapper, _) => mapper.ReleaseAll());
        _changes.Writer.TryComplete();
        if (_hookThread != 0) PostThreadMessage(_hookThread, Quit, 0, 0);
    }

    private bool IsActive => !_paused && !_stop.IsCancellationRequested && EmulatorWindow.IsForeground(_game);

    private void Press(string input, bool down) => _changes.Writer.TryWrite((mapper, now) => mapper.Change(input, down, now));

    private async Task SendAsync()
    {
        var changes = _changes.Reader;
        Task<bool>? waiting = null;
        while (true)
        {
            waiting ??= changes.WaitToReadAsync().AsTask();
            // Wischen und Schnellfeuer laufen weiter, auch wenn keine Taste kommt.
            if (_mapper.IsMoving) await Task.WhenAny(waiting, Task.Delay(8));
            else await waiting;
            if (waiting.IsCompleted)
            {
                if (!await waiting) return;
                waiting = null;
                while (changes.TryRead(out var change)) await SendAsync(change(_mapper, Environment.TickCount64));
            }
            if (_mapper.IsMoving) await SendAsync(_mapper.Tick(Environment.TickCount64));
        }

        Task SendAsync(Contact[] touches) => touches.Length > 0 ? _send(touches) : Task.CompletedTask;
    }

    // ---- Tastatur ----

    /// <summary>Eigener Thread: Hinge der Rückruf an der Oberfläche, würde deren Ruckeln die Tastatur des ganzen PCs bremsen.</summary>
    private void RunHook()
    {
        _hookThread = GetCurrentThreadId();
        nint hook = SetWindowsHookEx(KeyboardHook, _callback, GetModuleHandle(null), 0);
        if (hook == 0 || _stop.IsCancellationRequested) { if (hook != 0) UnhookWindowsHookEx(hook); return; }
        while (GetMessage(out _, 0, 0, 0) > 0) { }
        UnhookWindowsHookEx(hook);
    }

    private nint OnKey(int code, nint message, ref KeyInfo info)
    {
        if (code >= 0)
        {
            int key = (int)info.Key;
            if (message is KeyUp or SysKeyUp)
            {
                // Loslassen immer verarbeiten, auch wenn das Spiel inzwischen im Hintergrund ist.
                if (_swallowed.Remove(key))
                {
                    Press($"Key:{key}", false);
                    return 1;
                }
            }
            else if (message is KeyDown or SysKeyDown && _keys.Contains(key) && (_swallowed.Contains(key) || (!HasModifier() && IsActive)))
            {
                if (_swallowed.Add(key)) Press($"Key:{key}", true);
                return 1;
            }
        }
        return CallNextHookEx(0, code, message, ref info);

        static bool HasModifier() => IsDown(0x11) || IsDown(0x12) || IsDown(0x5B) || IsDown(0x5C); // Strg, Alt, Windows
        static bool IsDown(int key) => GetAsyncKeyState(key) < 0;
    }

    // ---- Gamepad ----

    private void RunPad()
    {
        PadButton before = PadButton.None;
        bool dragging = false, pushed = false;
        (double X, double Y) stick = default;
        long last = Stopwatch.GetTimestamp();
        (double X, double Y) pointer = default;
        (int X, int Y) shown = (int.MinValue, 0);
        using var pads = new ConnectedPad();
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                if (!pads.TryRead(out var state))
                {
                    Release();
                    Steer(0, 0);
                    before = PadButton.None;
                    if (!pads.TryFind(out bool playStation) && _stop.Token.WaitHandle.WaitOne(2000)) return; // die Suche ist teuer
                    _isPlayStation = playStation;
                    continue;
                }

                double seconds = Math.Min(0.05, Stopwatch.GetElapsedTime(last).TotalSeconds);
                last = Stopwatch.GetTimestamp();
                bool active = IsActive;
                var now = active || _paused ? state.Buttons : PadButton.None;
                Buttons(now, before, active);
                before = now;
                bool steers = _mapper.UsesPadStick;
                Steer(active && steers ? state.X : 0, active && steers ? state.Y : 0);
                if (active) Point(steers ? state with { X = 0, Y = 0 } : state, seconds, (now & PadButton.A) != 0);
                else Release();
                bool far = Math.Abs(state.X) + Math.Abs(state.Y) > 0.7;
                if (far && !pushed) Tell(() => PadPressed?.Invoke("Stick:Pad"));
                pushed = far;
                _stop.Token.WaitHandle.WaitOne(active ? 7 : 60);
            }
        }
        finally { Release(); }

        void Steer(double x, double y)
        {
            // Kleines Zittern nicht weitergeben, die Mitte aber immer genau treffen.
            if (Math.Abs(x) + Math.Abs(y) < 0.2) (x, y) = (0, 0);
            if ((x, y) == stick || ((x, y) != (0, 0) && Math.Abs(x - stick.X) + Math.Abs(y - stick.Y) < 0.03)) return;
            stick = (x, y);
            _changes.Writer.TryWrite((mapper, _) => mapper.MovePadStick(x, y));
        }

        void Point(PadState state, double seconds, bool press)
        {
            var screen = _screen();
            GetCursorPos(out var real);
            if ((real.X, real.Y) != shown) pointer = (real.X, real.Y); // die Maus wurde bewegt
            var (x, y) = (state.X, state.Y);
            if (Math.Abs(x) + Math.Abs(y) > 0.2)
            {
                pointer = StickPointer.Step(x, y, seconds, pointer.X, pointer.Y, screen);
                shown = ((int)pointer.X, (int)pointer.Y);
                if (shown != (real.X, real.Y)) SetCursorPos(shown.X, shown.Y);
            }
            if (press == dragging) return;
            dragging = press;
            mouse_event(press ? LeftDown : LeftUp, 0, 0, 0, 0);
        }

        void Release()
        {
            if (!dragging) return;
            dragging = false;
            mouse_event(LeftUp, 0, 0, 0, 0);
        }

        void Buttons(PadButton now, PadButton old, bool active)
        {
            if (now == old) return;
            foreach (var button in Mappable)
            {
                bool down = (now & button) != 0;
                if (down == ((old & button) != 0)) continue;
                if (down) Tell(() => PadPressed?.Invoke($"Pad:{button}"));
                if (active || !down) Press($"Pad:{button}", down);
            }
            if (!active) return;
            var fresh = now & ~old;
            if ((fresh & PadButton.B) != 0) Tell(() => BackPressed?.Invoke());
            if ((fresh & PadButton.Menu) != 0) Tell(() => MenuPressed?.Invoke());
        }
    }

    private void Tell(Action action) => _ui?.Post(_ => action(), null);

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyInfo { public uint Key, Scan, Flags, Time; public nint Extra; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Position { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message { public nint Window; public uint Id; public nint W, L; public uint Time; public Position At; }

    private delegate nint HookCallback(int code, nint message, ref KeyInfo info);

    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)] private static extern nint SetWindowsHookEx(int kind, HookCallback callback, nint module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint message, ref KeyInfo info);
    [DllImport("user32.dll", EntryPoint = "GetMessageW")] private static extern int GetMessage(out Message message, nint window, uint first, uint last);
    [DllImport("user32.dll", EntryPoint = "PostThreadMessageW")] private static extern bool PostThreadMessage(uint thread, uint message, nint w, nint l);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")] private static extern uint MapVirtualKey(uint code, uint kind);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Position position);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint x, uint y, uint data, nuint extra);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandle(string? name);
}
