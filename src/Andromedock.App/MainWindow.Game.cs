using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Andromedock.Core;

namespace Andromedock.App;

/// <summary>Verbindet Android mit dem Spielfenster.</summary>
public partial class MainWindow
{
    private readonly DispatcherTimer _windowTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private IReadOnlyCollection<int> _emulatorIds = [];
    private GameWindow? _game;
    private GameBar? _bar;
    private string _windowInfo = "";
    private bool _ownWindow, _fullscreen;
    private string _toldKeys = "";

    /// <summary>Über eine Verknüpfung gestartet: Mit dem Spiel endet dann auch Andromedock.</summary>
    public bool CloseAfterGame { get; set; }

    private void InitializeGame(AppSettings settings)
    {
        (_ownWindow, _fullscreen, _keepReplay) = (settings.OwnWindow, settings.Fullscreen, settings.KeepReplay);
        _showsKeys = settings.ShowsKeys;
        (_keepReplay ? ReplayOn : ReplayOff).IsChecked = true;
        (_ownWindow ? WindowOwn : WindowEmulator).IsChecked = true;
        _windowTimer.Tick += OnWindowTick;
    }

    private void OnWindowModeChecked(object sender, RoutedEventArgs e)
    {
        bool own = ReferenceEquals(sender, WindowOwn);
        if (own == _ownWindow) return;
        _ownWindow = own;
        AppSettings.TryUpdate(AppSettings.DefaultPath, s => s with { OwnWindow = own });
        ShowRenderSize();
    }

    private void WatchForEmulatorWindow()
    {
        if (!_ownWindow && _room is null) return;
        if (_game is { IsAlive: true })
        {
            _game.Show(_playing, GameIcon());
            UseControls();
            ShowBarState();
        }
        _windowTimer.Start();
    }

    private void OnWindowTick(object? sender, EventArgs e)
    {
        if (_game is { IsAlive: true })
        {
            _game.Update(_emulatorIds);
            if (_bar is not null && _game.BlockedKeys is { Length: > 0 } blocked && blocked != _toldKeys)
            {
                _toldKeys = blocked; // einmal genügt
                _bar.Say(F($"Ein anderes Programm benutzt schon {blocked}. Nimm solange die Bedienleiste."));
            }
            // Erst wenn das Spiel offen ist, während des Hochfahrens richtet der Emulator sein Fenster noch selbst ein.
            if (_starting is null && _run is not null) _game.SetFullscreen(_fullscreen || _room is not null);
            UpdateReplay();
            UpdateKeys();
            return;
        }

        ReleaseGameWindow();
        _emulatorIds = _session.EmulatorProcessIds;
        nint emulator = EmulatorWindow.Find(_emulatorIds);
        if (emulator == 0) return;
        var (width, height) = _session.ScreenSize;
        _game = new GameWindow(emulator, width, height, new WindowInteropHelper(this).Handle, SendTouchesAsync) { Upscale = _active.Upscale };
        _game.Show(_playing, GameIcon());
        _game.Update(_emulatorIds);
        _bar = CreateBar(emulator);
        StartInput(emulator);
        ShowBarState();
        WindowState = WindowState.Minimized;
    }

    private string? GameIcon()
    {
        if (_current is not { } app || Decode(app.Icon) is not { } icon) return null;
        string path = _library.IconPath(app.PackageName);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Shortcut.WriteIcon(icon, path);
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return File.Exists(path) ? path : null; }
    }

    private nint OnWindowMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != GameWindow.HotkeyMessage || _starting is not null) return 0;
        switch ((int)wParam)
        {
            case GameWindow.ScreenshotKey: TakeScreenshot(); break;
            case GameWindow.RecordKey: ToggleRecording(); break;
            case GameWindow.ReplayKey: SaveReplay(); break;
            case GameWindow.FullscreenKey: ToggleFullscreen(); break;
            default: return 0;
        }
        handled = true;
        return 0;
    }

    private void ToggleFullscreen()
    {
        if (_game is null || _starting is not null || _room is not null) return;
        bool fullscreen = !_game.IsFullscreen;
        _game.SetFullscreen(fullscreen);
        if (_current is not null)
        {
            _fullscreen = fullscreen; // für den Desktop gilt die Wahl nur dieses eine Mal
            AppSettings.TryUpdate(AppSettings.DefaultPath, s => s with { Fullscreen = fullscreen });
        }
        ShowBarState();
    }

    private void ReleaseGameWindow()
    {
        _ = StopRecorderAsync();
        StopInput();
        _padMenu?.Close();
        _bar?.Close();
        _game?.Dispose();
        (_bar, _game) = (null, null);
    }

    private void StopWatchingWindow()
    {
        _windowTimer.Stop();
        ReleaseGameWindow();
    }

    private void AfterGame()
    {
        if (_closing) return;
        if (CloseAfterGame && _lastError.Length == 0) Close();
        else ShowMainWindow();
    }

    private void ShowMainWindow()
    {
        if (_room is { } room)
        {
            if (_starting is null) room.IsBusy = false;
            room.Show(Cards()); // Reihenfolge und Spielzeit haben sich geändert
            room.Activate();
            return;
        }
        if (WindowState != WindowState.Minimized) return;
        WindowState = WindowState.Normal;
        Activate();
    }
}
