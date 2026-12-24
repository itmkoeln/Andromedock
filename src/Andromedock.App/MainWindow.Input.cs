using Andromedock.Core.Play;

namespace Andromedock.App;

/// <summary>Tastatur- und Gamepad-Steuerung des offenen Spiels.</summary>
public partial class MainWindow
{
    private readonly ControlStore _controls = ControlStore.Default;
    private GameInput? _input;
    private ControlsWindow? _editor;

    private void StartInput(nint emulator)
    {
        var (width, height) = _session.ScreenSize;
        _input = new GameInput(emulator, width, height, SendTouchesAsync, () => _game?.Screen ?? EmulatorWindow.BoundsOf(emulator));
        _input.BackPressed += async () => await TellAndroidAsync(() => _session.GoBackAsync());
        _input.MenuPressed += () =>
        {
            if (_room is null) _bar?.Introduce();
            else OpenPadMenu();
        };
        _input.PadPressed += input => _editor?.Assign(input);
        UseControls();
        _ = _session.TouchAsync([]); // baut die Verbindung auf, sonst käme die erste Taste spürbar zu spät
    }

    private async Task SendTouchesAsync(Contact[] touches)
    {
        if (await _session.TouchAsync(touches) is not { } error) return;
        _ = Dispatcher.InvokeAsync(() =>
        {
            _lastError = F($"Berührung nicht angekommen: {error}"); // steht dann im Bericht
            SetStatus(T("Die Tastenbelegung erreicht Android gerade nicht."));
        });
    }

    private void UseControls() => _input?.Use(_current is { } app ? _controls.Load(app.PackageName) : []);

    private void EditControls()
    {
        if (_editor is not null || _game is null || _input is null || _starting is not null || _current is not { } app) return;
        _input.Paused = _game.IsEditing = true;
        var editor = _editor = new ControlsWindow(_controls.Load(app.PackageName), _game.Screen);
        editor.Closed += (_, _) =>
        {
            _editor = null;
            if (_game is not null) _game.IsEditing = false;
            if (!_controls.TrySave(app.PackageName, editor.Bindings)) SetStatus(T("Die Tastenbelegung ließ sich nicht speichern."));
            if (_input is not { } input) return; // das Spiel ist inzwischen beendet
            UseControls();
            input.Paused = false;
            _game?.Activate();
        };
        editor.Show();
        editor.Activate();
    }

    private void StopInput()
    {
        _editor?.Close();
        _input?.Dispose();
        _input = null;
    }
}
