using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Andromedock.Core;
using Andromedock.Core.Play;

namespace Andromedock.App;

/// <summary>Bildschirmfoto, Aufnahme und die letzten 30 Sekunden.</summary>
public partial class MainWindow
{
    private Recorder? _recorder;
    private bool _keepReplay, _savingReplay;

    private static string PathFor(Environment.SpecialFolder folder, string game, string extension)
        => CaptureFiles.PathFor(Path.Combine(Environment.GetFolderPath(folder), "Andromedock"), game, DateTime.Now, extension);

    private void OnReplayChecked(object sender, RoutedEventArgs e)
    {
        bool keep = ReferenceEquals(sender, ReplayOn);
        if (keep == _keepReplay) return;
        _keepReplay = keep;
        AppSettings.TryUpdate(AppSettings.DefaultPath, s => s with { KeepReplay = keep });
        UpdateReplay();
    }

    /// <summary>Regelmäßig aufrufen, solange das Spielfenster offen ist.</summary>
    private void UpdateReplay()
    {
        bool wanted = _keepReplay && _starting is null && _run is not null && _game is { IsAlive: true };
        if (_recorder?.Error is { } error)
        {
            _ = StopRecorderAsync();
            _keepReplay = false; // nicht alle paar Zehntelsekunden neu versuchen, beim nächsten Start wieder
            Tell(F($"Die Aufnahme ist abgebrochen. {error}"));
        }
        else if (wanted && EnsureRecorder() is { } recorder) recorder.KeepsReplay = true;
        else if (!wanted && _recorder is { KeepsReplay: true } idle)
        {
            idle.KeepsReplay = false;
            if (!idle.IsRecording) _ = StopRecorderAsync();
        }
        _bar?.ShowRecording(_recorder?.IsRecording == true, _recorder?.KeepsReplay == true);
    }

    private Recorder? EnsureRecorder()
    {
        if (_recorder is not null) return _recorder;
        if (_game is not { IsAlive: true } game) return null;
        // Je nach Treiber und Windows-Version sehr verschiedene Fehler. Das Spiel darf davon nichts merken.
        try { return _recorder = new Recorder(game.Handle); }
        catch (Exception e)
        {
            _keepReplay = false;
            Tell(F($"Die Aufnahme ist hier nicht möglich. {e.Message}"));
            return null;
        }
    }

    private async void TakeScreenshot()
    {
        if (_game is not { IsAlive: true } game) return;
        string path = PathFor(Environment.SpecialFolder.MyPictures, _playing, ".png");
        try
        {
            await Screenshot.SaveAsync(game.Handle, path);
            Tell(T("Bild gespeichert"), path);
        }
        catch (Exception e) when (IsExpected(e)) { Tell(F($"Das Bild ließ sich nicht speichern. {e.Message}")); }
    }

    private async void ToggleRecording()
    {
        if (_recorder is { IsRecording: true })
        {
            await FinishRecordingAsync();
            UpdateReplay();
            if (_recorder is { KeepsReplay: false }) await StopRecorderAsync();
            return;
        }
        if (_run is null || EnsureRecorder() is not { } recorder) return;
        try
        {
            recorder.Start(PathFor(Environment.SpecialFolder.MyVideos, _playing, ".mp4"));
            Tell(recorder.HasSound == false ? T("Aufnahme läuft, aber ohne Ton") : T("Aufnahme läuft"));
        }
        catch (Exception e) when (IsExpected(e)) { Tell(F($"Die Aufnahme ist hier nicht möglich. {e.Message}")); }
        UpdateReplay();
    }

    private async Task FinishRecordingAsync()
    {
        if (_recorder is not { IsRecording: true } recorder) return;
        try
        {
            string path = await recorder.FinishAsync();
            Tell(T("Video gespeichert"), path);
        }
        catch (Exception e) when (IsExpected(e)) { Tell(F($"Das Video ließ sich nicht speichern. {e.Message}")); }
    }

    private async void SaveReplay()
    {
        if (_savingReplay) return;
        if (_recorder is not { KeepsReplay: true } recorder)
        {
            Tell(T("Schalte zuerst auf der Seite des Spiels „Letzte 30 Sekunden“ ein."));
            return;
        }
        _savingReplay = true;
        string path = PathFor(Environment.SpecialFolder.MyVideos, _playing, ".mp4");
        Tell(T("Die letzten 30 Sekunden werden gespeichert…"));
        try
        {
            await recorder.SaveReplayAsync(path);
            Tell(T("Video gespeichert"), path);
        }
        catch (Exception e) when (IsExpected(e)) { Tell(F($"Das Video ließ sich nicht speichern. {e.Message}")); }
        finally { _savingReplay = false; }
    }

    /// <summary>Vor dem Schließen des Spielfensters: Eine laufende Aufnahme soll nicht verloren gehen.</summary>
    private async Task StopRecorderAsync()
    {
        if (_recorder is not { } recorder) return;
        while (_savingReplay) await Task.Delay(100);
        await FinishRecordingAsync();
        if (!ReferenceEquals(_recorder, recorder)) return; // zwei Aufrufe zugleich
        _recorder = null;
        await recorder.DisposeAsync();
        _bar?.ShowRecording(false, false);
    }

    private void Tell(string text, string? path = null)
    {
        _bar?.Say(text);
        SetStatus(path is null ? text : $"{text}: {path}");
    }

    private static bool IsExpected(Exception e) => e is IOException or UnauthorizedAccessException or COMException or InvalidOperationException
        or SharpGen.Runtime.SharpGenException or InvalidCastException or TimeoutException or ArgumentException;
}
