using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Andromedock.Core;
using Andromedock.Core.Play;
using Andromedock.Core.Runtime;

namespace Andromedock.App;

/// <summary>Wer spielt, was Kinder dürfen und wie lange. Dazu der Umzug von Android auf ein anderes Laufwerk.</summary>
public partial class MainWindow
{
    private readonly Person _person = People.Current;
    private readonly DispatcherTimer _limitTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private long _limitAt;
    private double _warnedAt = double.MaxValue;
    private bool _unlocked;

    /// <summary>Ein Kind spielt und die Eltern haben nicht freigegeben.</summary>
    private bool IsLocked => _person.IsChild && !_unlocked;

    private void InitializePeople()
    {
        PersonText.Text = People.Load(People.DefaultPath).All.Length > 1 ? _person.Name : "";
        PersonText.Visibility = PersonText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; // sonst rückt der Name nach oben
        _limitTimer.Tick += OnLimitTick;
        _limitTimer.Start();
    }

    private void ApplyLock()
    {
        var parents = IsLocked ? Visibility.Collapsed : Visibility.Visible;
        HelpButton.Visibility = StoreButton.Visibility = OptionsPanel.Visibility = parents;
        ShowOptions();
        _active = OptionsFor(_current);
        ShowLibraryButtons();
        ShowBarState();
    }

    private void OnPeopleClick(object sender, RoutedEventArgs e)
    {
        var window = new PeopleWindow(_person.Id, IsLocked, RemovePersonAsync, canOpenSecond: !SingleInstance.IsSecond && !SingleInstance.IsOtherOpen) { Owner = this };
        if (window.ShowDialog() != true) return;
        if (window.ExtraMinutes > 0)
        {
            DayUse.TryUpdate(DayUse.PathOf(_person), Today, u => u with { ExtraMinutes = u.ExtraMinutes + window.ExtraMinutes });
            _warnedAt = double.MaxValue;
            SetStatus(F($"Heute sind {window.ExtraMinutes} Minuten mehr erlaubt."));
        }
        if (window.Unlocked is { } unlocked)
        {
            _unlocked = unlocked;
            ApplyLock();
            ShowHome();
        }
        if (window.Chosen is not { } person || person.Id == _person.Id) return;
        if (window.InSecondWindow) OpenSecond(person);
        else SwitchTo(person);
    }

    /// <summary>Startet Andromedock als die andere Person neu, so kann nichts von der vorigen übrig bleiben.</summary>
    private void SwitchTo(Person person)
    {
        if (_session.IsRunning || _starting is not null)
        {
            SetStatus(T("Beende zuerst Android, dann kannst du die Person wechseln."));
            return;
        }
        if (SingleInstance.IsPlaying(person.Id))
        {
            SetStatus(F($"{person.Name} ist schon im anderen Fenster offen."));
            return;
        }
        // Die Einstellung merkt sich, wer im ersten Fenster zuletzt gespielt hat.
        if (!SingleInstance.IsSecond && !AppSettings.TryUpdate(AppSettings.DefaultPath, s => s with { Person = person.Id })) return;
        App.Restart(person.Id);
    }

    private Task RemovePersonAsync(Person person) => Task.Run(() =>
    {
        if (person.Id.Length == 0 || person.Id == _person.Id) throw new PlayException(T("Diese Person lässt sich nicht entfernen."));
        if (SingleInstance.IsPlaying(person.Id)) throw new PlayException(F($"{person.Name} ist schon im anderen Fenster offen."));
        foreach (var profile in AndroidProfile.All) BackupsOf(profile, person.Id).DeleteEverything();
        string home = People.HomeOf(person.Id);
        if (Directory.Exists(home)) Directory.Delete(home, recursive: true);
    });

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    /// <returns>null ohne Grenze.</returns>
    private TimeSpan? TimeLeft => IsLocked ? DayUse.Load(DayUse.PathOf(_person), Today).Left(People.Load(People.DefaultPath).Find(_person.Id)) : null;

    /// <summary>Zählt, solange ein Spiel offen ist. In der Bibliothek zu stöbern kostet keine Zeit.</summary>
    private async void OnLimitTick(object? sender, EventArgs e)
    {
        bool counts = IsLocked && _run is not null && _starting is null && !_closing;
        if (!counts) { _limitAt = 0; return; }
        double passed = _limitAt == 0 ? 0 : Math.Min(Stopwatch.GetElapsedTime(_limitAt).TotalSeconds, 15); // Ruhezustand nicht mitzählen
        _limitAt = Stopwatch.GetTimestamp();
        DayUse.TryUpdate(DayUse.PathOf(_person), Today, u => u with { Seconds = u.Seconds + passed });
        if (TimeLeft is not { } left) return;
        if (left <= TimeSpan.Zero)
        {
            _limitAt = 0;
            _padMenu?.Close();
            await EndAsync(T("Die Spielzeit für heute ist um. Dein Spielstand ist gespeichert."));
            return;
        }
        foreach (int minutes in new[] { 1, 5 })
        {
            if (left.TotalMinutes > minutes || _warnedAt <= minutes) continue;
            _warnedAt = minutes;
            _bar?.Say(F($"Noch {minutes} Min. Spielzeit"));
            break;
        }
    }

    // ---- Umzug ----

    private async Task<string> MoveAndroidAsync(string folder, Action<string> report)
    {
        if (_starting is not null || _session.IsRunning) return T("Beende zuerst Android.");
        if (OtherWindow is { } other) return other;
        _starting = new CancellationTokenSource(); // währenddessen darf nichts starten
        PlayButton.IsEnabled = StoreButton.IsEnabled = AndroidBar.IsEnabled = false;
        try
        {
            await Task.Run(() => AndroidMove.Default.RunAsync(folder, new Progress<double>(part => Dispatcher.InvokeAsync(() => report(F($"Android wird kopiert… {part * 100:0} %"))))));
            return T("Verschoben. Der alte Platz wird frei, sobald Android am neuen Ort einmal gestartet ist.");
        }
        catch (Exception error) when (error is PlayException or IOException or UnauthorizedAccessException) { return error.Message; }
        finally
        {
            _starting.Dispose();
            _starting = null;
            ShowIdleButtons();
        }
    }
}
