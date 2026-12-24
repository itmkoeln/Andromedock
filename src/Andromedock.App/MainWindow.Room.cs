using System.Windows;
using Andromedock.Core;

namespace Andromedock.App;

/// <summary>Wohnzimmer-Modus. Das Hauptfenster arbeitet minimiert weiter, der Raum zeigt nur, was es tut.</summary>
public partial class MainWindow
{
    private RoomWindow? _room;
    private PadMenu? _padMenu;

    private void OnRoomClick(object sender, RoutedEventArgs e) => OpenRoom();

    public void OpenRoom()
    {
        if (_room is not null || _closing) return;
        var room = _room = new RoomWindow(PersonText.Text, AppSettings.Load(AppSettings.DefaultPath).OpensRoom) { IsBusy = _starting is not null };
        room.Play += async entry => await PlayEntryAsync(entry);
        room.Cancel += () => _starting?.Cancel();
        room.OpensAtStartChanged += on => AppSettings.TryUpdate(AppSettings.DefaultPath, s => s with { OpensRoom = on });
        room.Closed += (_, _) =>
        {
            _room = null;
            if (!_closing) ShowMainWindow();
        };
        room.Show();
        WindowState = WindowState.Minimized;
        room.Show(Cards());
        room.Activate();
    }

    /// <summary>Menüknopf am Gamepad. Ohne Maus gäbe es im Wohnzimmer sonst keinen Weg aus dem Spiel.</summary>
    private void OpenPadMenu()
    {
        if (_padMenu is not null || _editor is not null || _starting is not null || _game is not { IsAlive: true } game || _input is not { } input || _current is not { } app) return;
        input.Paused = game.IsEditing = true;
        var choices = new List<(string, Action)>
        {
            (T("Bildschirmfoto"), TakeScreenshot),
            (_recorder is { IsRecording: true } ? T("Aufnahme beenden") : T("Aufnahme starten"), ToggleRecording),
        };
        if (_recorder is { KeepsReplay: true }) choices.Add((T("Letzte 30 Sekunden speichern"), SaveReplay));
        choices.Add((T("Spiel beenden"), CloseGame));
        var menu = _padMenu = new PadMenu(app.Label, game.Screen, choices);
        menu.Closed += async (_, _) =>
        {
            _padMenu = null;
            await Task.Delay(300); // der Knopf ist noch gedrückt und soll nicht im Spiel landen
            game.IsEditing = false;
            if (!ReferenceEquals(_input, input)) return; // inzwischen beendet
            input.Paused = false;
            if (_run is not null) game.Activate();
        };
        menu.Show();
        menu.Activate();
    }
}
