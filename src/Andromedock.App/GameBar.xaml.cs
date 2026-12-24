using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Andromedock.Core.Play;

namespace Andromedock.App;

/// <summary>
/// Leiste am oberen Rand des Spielfensters. Sie erscheint, wenn die Maus dort kurz verweilt, und nimmt dem Spiel nie den Fokus.
/// </summary>
public partial class GameBar : Window
{
    private const int EdgeHeight = 10, Reach = 300, Tolerance = 12, DwellTicks = 2;
    private static readonly TimeSpan Linger = TimeSpan.FromMilliseconds(700), Introduction = TimeSpan.FromSeconds(6);

    private readonly nint _game;
    private readonly Func<PixelRect> _screen;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly DispatcherTimer _question = new() { Interval = TimeSpan.FromSeconds(4) };
    private DateTime _hideAt, _saidUntil;
    private long? _recordingSince;
    private Button? _asked;
    private bool _confirm;
    private int _dwell;

    /// <param name="screen">Lage des Spielbilds, wenn es nicht das Fenster des Emulators selbst ist.</param>
    public GameBar(nint game, Func<PixelRect>? screen = null)
    {
        InitializeComponent();
        _game = game;
        _screen = screen ?? (() => EmulatorWindow.ScreenOf(game) ?? EmulatorWindow.BoundsOf(game));
        _timer.Tick += OnTick;
        _question.Tick += (_, _) => ResetQuestion();
        ResetQuestion();
        ShowRecording(false, false);
        Closed += (_, _) =>
        {
            _timer.Stop();
            _question.Stop();
        };
        _timer.Start();
    }

    public event Action<bool>? KeysToggled;
    public event Action? Back, Home, CloseGame, ControlsClicked, FullscreenToggled, ScreenshotClicked, RecordToggled, ReplayClicked, Exit;
    public event Action<bool>? KioskChanged;

    /// <param name="hasGame">false, wenn nur der Android-Desktop oder der Play Store offen ist.</param>
    public void Update(bool hasGame, bool kiosk, bool fullscreen)
    {
        CloseGameButton.Visibility = KioskToggle.Visibility = ControlsButton.Visibility = KeysToggle.Visibility = RecordButton.Visibility = hasGame ? Visibility.Visible : Visibility.Collapsed;
        HomeButton.Visibility = hasGame && kiosk ? Visibility.Collapsed : Visibility.Visible;
        KioskToggle.IsChecked = kiosk;
        _confirm = hasGame && kiosk;
        ResetQuestion();
        FullscreenButton.Content = fullscreen ? "\uE923" : "\uE922";
    }

    public void ShowRecording(bool recording, bool replay)
    {
        ReplayButton.Visibility = replay ? Visibility.Visible : Visibility.Collapsed;
        if (recording == _recordingSince is not null && RecordButton.Content is not null) return;
        _recordingSince = recording ? Environment.TickCount64 : null;
        RecordButton.Style = (Style)FindResource(recording ? "BarQuestion" : "BarIcon");
        RecordButton.Content = recording ? "\u25A0 0:00" : "\uE7C8";
    }

    /// <summary>Kurze Rückmeldung im Spiel. Auf Videos und Bildschirmfotos ist die Leiste nicht zu sehen.</summary>
    public void Say(string text)
    {
        (SayText.Text, SayText.Visibility) = (text, Visibility.Visible);
        _hideAt = Later(TimeSpan.FromSeconds(3));
        _saidUntil = DateTime.UtcNow + TimeSpan.FromSeconds(3);
    }

    /// <summary>Zeigt die Leiste einige Sekunden, damit man weiß, dass es sie gibt.</summary>
    public void Introduce() => _hideAt = DateTime.UtcNow + Introduction;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        const int exStyle = -20;
        const long noActivate = 0x08000000, toolWindow = 0x00000080;
        nint handle = new WindowInteropHelper(this).Handle;
        SetWindowLongPtr(handle, exStyle, (nint)(GetWindowLongPtr(handle, exStyle) | noActivate | toolWindow));
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (SayText.Visibility == Visibility.Visible && DateTime.UtcNow > _saidUntil) SayText.Visibility = Visibility.Collapsed;
        if (_recordingSince is { } since && TimeSpan.FromMilliseconds(Environment.TickCount64 - since) is var time)
            RecordButton.Content = $"\u25A0 {(int)time.TotalMinutes}:{time.Seconds:00}";
        if (!EmulatorWindow.IsAlive(_game) || !EmulatorWindow.IsForeground(_game) || EmulatorWindow.IsMinimized(_game))
        {
            _dwell = 0;
            if (IsVisible) Hide();
            return;
        }

        var window = EmulatorWindow.BoundsOf(_game);
        var screen = _screen();
        GetCursorPos(out var mouse);
        bool pressed = GetAsyncKeyState(1) < 0; // beim Ziehen im Spiel oder am Fenster nicht stören
        _dwell = !pressed && IsAtEdge(mouse, window, screen) ? _dwell + 1 : 0;
        if (_dwell >= DwellTicks || IsOver(mouse)) _hideAt = Later(Linger);

        if (DateTime.UtcNow > _hideAt)
        {
            if (IsVisible) Hide();
            return;
        }
        if (!IsVisible)
        {
            Show();
            UpdateLayout();
            const uint keepPlace = 0x0001 | 0x0002 | 0x0010;
            SetWindowPos(new WindowInteropHelper(this).Handle, -1, 0, 0, 0, 0, keepPlace); // auch über das hochgerechnete Vollbild
        }
        PlaceAbove(screen);
    }

    private DateTime Later(TimeSpan time) => DateTime.UtcNow + time is var until && until > _hideAt ? until : _hideAt;

    /// <summary>Mitte der Oberkante, im Fenster samt Titelleiste. Die Ecken bleiben frei, dort liegen oft Knöpfe der Spiele.</summary>
    private static bool IsAtEdge(Position mouse, PixelRect window, PixelRect screen)
        => mouse.Y >= window.Top && mouse.Y < screen.Top + EdgeHeight && Math.Abs(mouse.X - (screen.Left + screen.Width / 2)) <= Math.Min(Reach, screen.Width / 4);

    private bool IsOver(Position mouse)
    {
        if (!IsVisible) return false;
        var bar = EmulatorWindow.BoundsOf(new WindowInteropHelper(this).Handle);
        return mouse.X >= bar.Left - Tolerance && mouse.X < bar.Right + Tolerance && mouse.Y >= bar.Top - Tolerance && mouse.Y < bar.Bottom + Tolerance;
    }

    private void PlaceAbove(PixelRect screen)
    {
        nint handle = new WindowInteropHelper(this).Handle;
        var bar = EmulatorWindow.BoundsOf(handle);
        int left = screen.Left + (screen.Width - bar.Width) / 2;
        const uint noSize = 0x0001, noZOrder = 0x0004, noActivate = 0x0010;
        if (left != bar.Left || screen.Top != bar.Top) SetWindowPos(handle, 0, left, screen.Top, 0, 0, noSize | noZOrder | noActivate);
    }

    private void OnBackClick(object sender, RoutedEventArgs e) => Back?.Invoke();
    private void OnHomeClick(object sender, RoutedEventArgs e) => Home?.Invoke();
    private void OnCloseGameClick(object sender, RoutedEventArgs e) => Confirm(CloseGameButton, T("Wirklich schließen?"), CloseGame);
    private void OnKioskClick(object sender, RoutedEventArgs e) => KioskChanged?.Invoke(KioskToggle.IsChecked == true);
    private void OnKeysClick(object sender, RoutedEventArgs e) => KeysToggled?.Invoke(KeysToggle.IsChecked == true);
    private void OnControlsClick(object sender, RoutedEventArgs e) => ControlsClicked?.Invoke();
    private void OnMinimizeClick(object sender, RoutedEventArgs e) => EmulatorWindow.Minimize(_game);
    private void OnFullscreenClick(object sender, RoutedEventArgs e) => FullscreenToggled?.Invoke();
    private void OnScreenshotClick(object sender, RoutedEventArgs e) => ScreenshotClicked?.Invoke();
    private void OnRecordClick(object sender, RoutedEventArgs e) => RecordToggled?.Invoke();
    private void OnReplayClick(object sender, RoutedEventArgs e) => ReplayClicked?.Invoke();
    private void OnExitClick(object sender, RoutedEventArgs e) => Confirm(ExitButton, T("Wirklich beenden?"), Exit);

    /// <summary>
    /// Im Kiosk-Modus beendet erst der zweite Klick das Spiel. Gefragt wird im Knopf selbst, ein Dialog risse aus dem Spiel.
    /// </summary>
    private void Confirm(Button button, string question, Action? action)
    {
        if (!_confirm || ReferenceEquals(_asked, button))
        {
            ResetQuestion();
            action?.Invoke();
            return;
        }
        ResetQuestion();
        _asked = button;
        button.Style = (Style)FindResource("BarQuestion");
        button.Content = question;
        _hideAt = Later(_question.Interval);
        _question.Start();
    }

    private void ResetQuestion()
    {
        _question.Stop();
        _asked = null;
        CloseGameButton.Style = (Style)FindResource("BarButton");
        CloseGameButton.Content = T("Spiel schließen");
        ExitButton.Style = (Style)FindResource("BarIcon");
        ExitButton.Content = "\uE8BB";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Position { public int X, Y; }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Position position);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
}
