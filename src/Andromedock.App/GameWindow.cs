using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Andromedock.Core.Play;

namespace Andromedock.App;

/// <summary>
/// Macht aus dem Emulator-Fenster das Spielfenster: Name und Icon des Spiels, keine Leiste, Vollbild mit F11.
/// Das Fenster bleibt eigenständig. In ein fremdes Fenster eingebettet, zeigt der Emulator kein Bild mehr.
/// </summary>
internal sealed class GameWindow : IDisposable
{
    public const int HotkeyMessage = 0x0312;
    /// <summary>Kennung und zugleich Tastencode: F8, F9, F10 und F11.</summary>
    public const int ScreenshotKey = 0x77, RecordKey = 0x78, ReplayKey = 0x79, FullscreenKey = 0x7A;
    private const int NoRepeat = 0x4000, MaxCorrections = 3, SteadyTicks = 4;

    private readonly nint _window, _hotkeyOwner;
    private nint _icon;
    private string _title = "";
    private readonly int _screenWidth, _screenHeight;
    private readonly Func<Contact[], Task> _send;
    private nint _framedStyle;
    private PixelRect _windowedBounds;
    private PixelRect _lastWindow, _lastScreen;
    private int _corrections, _steady;
    private bool _hotkeyActive;
    private Window? _backdrop;
    private UpscaleWindow? _upscale;
    private string _upscaleError = "";

    /// <param name="send">Schickt Berührungen an Android, wenn das hochgerechnete Bild den Emulator verdeckt.</param>
    /// <param name="hotkeyOwner">Unser eigenes Fenster. Die Tasten landen sonst im Emulator, einem fremden Prozess.</param>
    public GameWindow(nint window, int screenWidth, int screenHeight, nint hotkeyOwner, Func<Contact[], Task> send)
    {
        (_window, _screenWidth, _screenHeight, _hotkeyOwner, _send) = (window, screenWidth, screenHeight, hotkeyOwner, send);
    }

    public nint Handle => _window;
    public bool IsAlive => EmulatorWindow.IsAlive(_window);
    public bool IsFullscreen { get; private set; }

    /// <summary>Lage des Android-Bilds auf dem Monitor.</summary>
    public PixelRect Screen => _upscale?.Area ?? EmulatorWindow.ScreenOf(_window) ?? EmulatorWindow.BoundsOf(_window);

    /// <summary>Im Vollbild mit FSR auf die Größe des Monitors hochrechnen, falls das Spiel kleiner zeichnet.</summary>
    public bool Upscale { get; set; }

    /// <summary>Solange die Belegung über dem Spiel offen ist, hat unser eigenes Fenster den Fokus.</summary>
    public bool IsEditing { get; set; }

    /// <summary>Für den Bericht.</summary>
    public string DescribeUpscaling() => _upscale is { } big ? F($"FSR, {big.Upscaler.Frames} Bilder gezeigt")
        : _upscaleError.Length > 0 ? _upscaleError : T("aus");

    public void Activate() => EmulatorWindow.Activate(_window);
    public void Minimize() => EmulatorWindow.Minimize(_window);

    /// <summary>Name und Icon dessen, was gerade offen ist. Android läuft beim Wechsel des Spiels weiter.</summary>
    public void Show(string title, string? iconFile)
    {
        nint old = _icon;
        _icon = iconFile is null ? 0 : EmulatorWindow.LoadIcon(iconFile);
        _title = title;
        EmulatorWindow.SetTitle(_window, title);
        if (_icon != 0) EmulatorWindow.SetIcon(_window, _icon);
        if (_icon != 0) EmulatorWindow.FreeIcon(old);
        else if (old != 0) _icon = old; // bis zum nächsten Spiel behalten, das Fenster zeigt es noch an
    }

    /// <summary>Regelmäßig aufrufen: Der Emulator setzt Titel, Icon und Leiste gelegentlich zurück.</summary>
    public void Update(IReadOnlyCollection<int> processIds)
    {
        if (EmulatorWindow.SetTitle(_window, _title) && _icon != 0) EmulatorWindow.SetIcon(_window, _icon);
        EmulatorWindow.HideToolbar(processIds);
        SetHotkey(EmulatorWindow.IsForeground(_window));
        if (!IsFullscreen) return;

        if (_upscale is { } big)
        {
            big.Update(IsEditing || EmulatorWindow.IsForeground(_window));
            if (big.Error is { } error)
            {
                _upscaleError = error;
                StopUpscaling();
                ShowPlain(EmulatorWindow.MonitorOf(_window));
            }
        }
        if (_backdrop is not null)
        {
            bool visible = !EmulatorWindow.IsMinimized(_window);
            _backdrop.Visibility = visible ? Visibility.Visible : Visibility.Hidden;
            if (visible) EmulatorWindow.PlaceBehind(new WindowInteropHelper(_backdrop).Handle, _window, EmulatorWindow.MonitorOf(_window));
        }
        AlignScreen();
    }

    public void SetFullscreen(bool fullscreen)
    {
        if (fullscreen == IsFullscreen || !IsAlive) return;
        IsFullscreen = fullscreen;
        if (!fullscreen)
        {
            StopUpscaling();
            CloseBackdrop();
            EmulatorWindow.RestoreFrame(_window, _framedStyle);
            EmulatorWindow.Move(_window, _windowedBounds);
            return;
        }

        var monitor = EmulatorWindow.MonitorOf(_window);
        _framedStyle = EmulatorWindow.RemoveFrame(_window);
        _windowedBounds = EmulatorWindow.BoundsOf(_window);
        if (!Upscale || !TryUpscale(monitor)) ShowPlain(monitor);
        EmulatorWindow.Activate(_window);
    }

    /// <summary>Der Emulator füllt den Monitor selbst.</summary>
    private void ShowPlain(PixelRect monitor)
    {
        var target = monitor.Fit(_screenWidth, _screenHeight);
        if (target.Width < monitor.Width - 2 || target.Height < monitor.Height - 2) ShowBackdrop(monitor);
        EmulatorWindow.Move(_window, target);
        _corrections = _steady = 0;
    }

    private bool TryUpscale(PixelRect monitor)
    {
        if (monitor.Fit(_screenWidth, _screenHeight).Width <= _screenWidth) return false; // schon in voller Auflösung
        EmulatorWindow.Move(_window, Native(monitor));
        _corrections = _steady = 0;
        try
        {
            _upscale = new UpscaleWindow(_window, monitor, (_screenWidth, _screenHeight), _send);
            _upscaleError = "";
            return true;
        }
        // Je nach Treiber und Windows-Version sehr verschiedene Fehler. Das normale Vollbild geht immer.
        catch (Exception e)
        {
            _upscaleError = e.Message;
            return false;
        }
    }

    private void StopUpscaling()
    {
        _upscale?.Dispose();
        _upscale = null;
    }

    /// <summary>Jeder Bildpunkt von Android genau ein Bildpunkt auf dem Monitor, nur so hat FSR das unverfälschte Bild.</summary>
    private PixelRect Native(PixelRect monitor) => new(monitor.Left, monitor.Top, monitor.Left + _screenWidth, monitor.Top + _screenHeight);

    public void Dispose()
    {
        SetHotkey(false);
        StopUpscaling();
        CloseBackdrop();
        EmulatorWindow.FreeIcon(_icon);
    }

    /// <summary>
    /// Der Emulator lässt einen Rand um das Bild, der im Vollbild aus dem Monitor geschoben wird.
    /// Er zeichnet nach einer Größenänderung erst verzögert neu, deshalb zählt nur eine zur Ruhe gekommene Messung.
    /// </summary>
    private void AlignScreen()
    {
        if (_corrections >= MaxCorrections || EmulatorWindow.IsMinimized(_window) || EmulatorWindow.ScreenOf(_window) is not { } screen) return;
        var window = EmulatorWindow.BoundsOf(_window);
        _steady = window == _lastWindow && screen == _lastScreen ? _steady + 1 : 0;
        (_lastWindow, _lastScreen) = (window, screen);
        if (_steady < SteadyTicks) return;

        var target = _upscale is { } big ? Native(big.Monitor) : EmulatorWindow.MonitorOf(_window).Fit(_screenWidth, _screenHeight);
        if (PixelRect.WindowFor(target, window, screen) is not { } wanted || wanted.IsClose(window)) return;
        _corrections++;
        _steady = 0;
        EmulatorWindow.Move(_window, wanted);
    }

    /// <summary>Schwarze Fläche hinter dem Spiel, wenn der Monitor ein anderes Seitenverhältnis hat.</summary>
    private void ShowBackdrop(PixelRect monitor)
    {
        _backdrop = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Background = Brushes.Black,
            ShowInTaskbar = false, ShowActivated = false, Focusable = false, Width = 1, Height = 1,
        };
        _backdrop.Show();
        nint handle = new WindowInteropHelper(_backdrop).Handle;
        const int exStyle = -20;
        const long noActivate = 0x08000000; // ein Klick auf Schwarz darf das Spiel nicht verdecken
        SetWindowLongPtr(handle, exStyle, (nint)(GetWindowLongPtr(handle, exStyle) | noActivate));
        EmulatorWindow.PlaceBehind(handle, _window, monitor);
    }

    private void CloseBackdrop()
    {
        _backdrop?.Close();
        _backdrop = null;
    }

    private void SetHotkey(bool active)
    {
        if (active == _hotkeyActive) return;
        _hotkeyActive = active;
        foreach (int key in new[] { ScreenshotKey, RecordKey, ReplayKey, FullscreenKey })
        {
            if (active) RegisterHotKey(_hotkeyOwner, key, NoRepeat, key);
            else UnregisterHotKey(_hotkeyOwner, key);
        }
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint window, int id, int modifiers, int key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window, int id);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
}
