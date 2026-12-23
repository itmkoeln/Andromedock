using System.Runtime.InteropServices;
using System.Threading.Channels;
using Andromedock.Core.Play;

namespace Andromedock.App;

/// <summary>
/// Vollbild mit dem hochgerechneten Bild. Darunter liegt der Emulator in seiner eigentlichen Größe und behält den Fokus,
/// Tasten gehen also weiter direkt an ihn. Die Maus schickt dieses Fenster umgerechnet als Berührung an Android.
/// </summary>
internal sealed class UpscaleWindow : IDisposable
{
    private const string ClassName = "AndromedockUpscale";
    private const int MouseFinger = 0;

    // Die Klasse gilt für den ganzen Prozess, der Rückruf darf deshalb nie eingesammelt werden.
    private static readonly WindowProcedure Procedure = OnMessage;
    private static readonly Dictionary<nint, UpscaleWindow> Open = [];
    private static bool _registered;

    private readonly nint _source, _window;
    private readonly PixelRect _monitor, _area;
    private readonly (int Width, int Height) _android;
    private readonly Channel<Contact> _touches = Channel.CreateUnbounded<Contact>(new() { SingleReader = true });
    private readonly Upscaler _upscaler;
    private bool _pressed, _visible;
    private bool? _front;

    /// <param name="android">Größe des Android-Bildschirms.</param>
    public UpscaleWindow(nint source, PixelRect monitor, (int Width, int Height) android, Func<Contact[], Task> send)
    {
        (_source, _monitor, _android) = (source, monitor, android);
        _area = monitor.Fit(android.Width, android.Height);
        Register();
        const uint popup = 0x80000000, noActivate = 0x08000000, toolWindow = 0x80;
        _window = CreateWindowEx(noActivate | toolWindow, ClassName, "Andromedock", popup, monitor.Left, monitor.Top, monitor.Width, monitor.Height, 0, 0, GetModuleHandle(null), 0);
        if (_window == 0) throw new InvalidOperationException(T("Das Fenster für das Vollbild ließ sich nicht anlegen."));
        Open[_window] = this;
        try
        {
            _upscaler = new Upscaler(source, _window, (monitor.Width, monitor.Height),
                new PixelRect(_area.Left - monitor.Left, _area.Top - monitor.Top, _area.Right - monitor.Left, _area.Bottom - monitor.Top));
        }
        catch
        {
            Open.Remove(_window);
            DestroyWindow(_window);
            throw;
        }
        _ = Task.Run(() => SendAsync(send));
        Update(true);
    }

    /// <summary>Lage des Spielbilds auf dem Monitor.</summary>
    public PixelRect Area => _area;
    public PixelRect Monitor => _monitor;
    public string? Error => _upscaler.Error;
    public Upscaler Upscaler => _upscaler;

    /// <summary>
    /// Regelmäßig aufrufen. Ist das Spiel vorn, liegt das Bild über allem samt Taskleiste. Sonst bleibt es direkt über dem Emulator,
    /// damit es auf einem zweiten Monitor sichtbar bleibt und andere Programme trotzdem davor passen.
    /// </summary>
    public void Update(bool front)
    {
        bool visible = !EmulatorWindow.IsMinimized(_source);
        if (EmulatorWindow.ScreenOf(_source) is not { } screen) screen = EmulatorWindow.BoundsOf(_source);
        const int extendedFrameBounds = 9; // darauf bezieht sich das abgegriffene Bild, ohne den unsichtbaren Rand
        if (DwmGetWindowAttribute(_source, extendedFrameBounds, out var frame, Marshal.SizeOf<PixelRect>()) != 0) frame = EmulatorWindow.BoundsOf(_source);
        _upscaler.Use(new PixelRect(screen.Left - frame.Left, screen.Top - frame.Top, screen.Right - frame.Left, screen.Bottom - frame.Top));
        if (visible != _visible)
        {
            _visible = visible;
            ShowWindow(_window, visible ? 8 : 0); // zeigen, ohne den Fokus zu nehmen
            if (!visible) Lift();
        }
        if (!visible) return;

        const uint keepPlace = 0x0001 | 0x0002 | 0x0010; // weder Größe noch Lage noch Fokus ändern
        const int previous = 3;
        if (front != _front)
        {
            _front = front;
            SetWindowPos(_window, front ? -1 : -2, 0, 0, 0, 0, keepPlace);
            MarkFullscreen(front);
        }
        if (!front && GetWindow(_source, previous) is var above && above != _window) SetWindowPos(_window, above, 0, 0, 0, 0, keepPlace);
    }

    public void Dispose()
    {
        Lift();
        _touches.Writer.TryComplete();
        _upscaler.Dispose();
        Open.Remove(_window);
        DestroyWindow(_window);
    }

    /// <summary>Sonst legt sich die Taskleiste darüber, denn den Fokus hat ja das kleinere Fenster des Emulators.</summary>
    private void MarkFullscreen(bool fullscreen)
    {
        try
        {
            var taskbar = (ITaskbarList2)new TaskbarList();
            taskbar.HrInit();
            taskbar.MarkFullscreenWindow(_window, fullscreen);
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { }
    }

    private async Task SendAsync(Func<Contact[], Task> send)
    {
        while (await _touches.Reader.WaitToReadAsync())
        {
            var waiting = new List<Contact>();
            while (_touches.Reader.TryRead(out var next))
            {
                // Von mehreren Bewegungen zählt nur die letzte, sonst läuft das Spiel der Maus hinterher.
                if (next.Down && waiting is [.., { Down: true }] && waiting.Count > 1) waiting[^1] = next;
                else waiting.Add(next);
            }
            foreach (var contact in waiting) await send([contact]);
        }
    }

    private void Touch(int x, int y, bool down)
    {
        double left = (double)(x + _monitor.Left - _area.Left) / _area.Width, top = (double)(y + _monitor.Top - _area.Top) / _area.Height;
        if (down && !_pressed && (left is < 0 or > 1 || top is < 0 or > 1)) return; // auf dem schwarzen Rand
        _pressed = down;
        _touches.Writer.TryWrite(new Contact(Scale(left, _android.Width), Scale(top, _android.Height), MouseFinger, down));

        static int Scale(double part, int size) => Math.Clamp((int)(part * size), 0, size - 1);
    }

    private void Lift()
    {
        if (_pressed) Touch(_area.Left - _monitor.Left, _area.Top - _monitor.Top, false);
    }

    private static nint OnMessage(nint window, uint message, nint w, nint l)
    {
        const uint mouseActivate = 0x21, eraseBackground = 0x14, move = 0x200, leftDown = 0x201, leftUp = 0x202, leftDouble = 0x203, captureLost = 0x215;
        if (message == mouseActivate) return 3; // Klick annehmen, Fokus nicht
        if (message == eraseBackground) return 1;
        if (Open.TryGetValue(window, out var self))
        {
            int x = (short)(l & 0xFFFF), y = (short)(l >> 16 & 0xFFFF);
            switch (message)
            {
                case leftDown or leftDouble:
                    SetCapture(window);
                    self.Touch(x, y, true);
                    return 0;
                case move when self._pressed:
                    self.Touch(x, y, true);
                    return 0;
                case leftUp when self._pressed:
                    self.Touch(x, y, false);
                    ReleaseCapture();
                    return 0;
                case captureLost:
                    self.Lift();
                    return 0;
            }
        }
        return DefWindowProc(window, message, w, l);
    }

    private static void Register()
    {
        if (_registered) return;
        const int arrow = 32512;
        var type = new WindowClass
        {
            Size = Marshal.SizeOf<WindowClass>(), Procedure = Marshal.GetFunctionPointerForDelegate(Procedure),
            Instance = GetModuleHandle(null), Cursor = LoadCursor(0, arrow), Name = ClassName,
        };
        _registered = RegisterClassEx(ref type) != 0;
    }

    private delegate nint WindowProcedure(nint window, uint message, nint w, nint l);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public int Size, Style;
        public nint Procedure;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public string? Menu, Name;
        public nint SmallIcon;
    }

    [ComImport, Guid("56FDF344-FD6D-11D0-958A-006097C9A090")]
    private class TaskbarList;

    [ComImport, Guid("602D4995-B13A-429B-A66E-1935E44F4317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList2
    {
        void HrInit();
        void AddTab(nint window);
        void DeleteTab(nint window);
        void ActivateTab(nint window);
        void SetActiveAlt(nint window);
        void MarkFullscreenWindow(nint window, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
    }

    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, int relation);
    [DllImport("user32.dll", EntryPoint = "RegisterClassExW", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassEx(ref WindowClass type);
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(uint extended, string type, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")] private static extern nint DefWindowProc(nint window, uint message, nint w, nint l);
    [DllImport("user32.dll")] private static extern nint SetCapture(nint window);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll", EntryPoint = "LoadCursorW")] private static extern nint LoadCursor(nint instance, nint name);
    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandle(string? name);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out PixelRect value, int size);
}
