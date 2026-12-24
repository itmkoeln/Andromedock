using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Andromedock.Core;
using Andromedock.Core.Apk;
using Andromedock.Core.Play;
using Andromedock.Core.Runtime;

namespace Andromedock.App;

public sealed record LibraryCard(LibraryEntry Entry, BitmapSource? Icon, string Played = "")
{
    public string Title => Entry.App.Label;
    public string Subtitle => Played.Length > 0 ? $"{Entry.Profile.Name}\n{Played}" : Entry.Profile.Name;
    public string Initial => Icon is null ? AppSummary.From(Entry.App, null).Initial : "";
}

/// <summary>Startseite mit den bereits gespielten Apps.</summary>
public partial class MainWindow
{
    private readonly LibraryStore _library = LibraryStore.Default;
    private readonly DispatcherTimer _syncTimer = new() { Interval = TimeSpan.FromSeconds(10) };
    private Task _sync = Task.CompletedTask;
    private bool _atHome;
    private bool _installed; // schon einmal gestartet, also nicht jedes Mal neu installieren

    public async Task HandleAsync(LaunchRequest request)
    {
        if (request.Package is not null && People.Load(People.DefaultPath).Find(request.Person) is var owner && owner.Id != _person.Id)
        {
            ShowMainWindow();
            SetStatus(F($"Dieses Spiel gehört zu {owner.Name}. Wechsle zuerst die Person."));
            return;
        }
        if (_game is not null && request.Package is { } running && running == _run?.Package)
        {
            _game.Activate(); // läuft schon, also nur nach vorn holen
            return;
        }
        if (_room is not null && request.File is not null) _room.Close(); // eine Datei braucht das Hauptfenster
        if (_room is not null) _room.Activate();
        else
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }
        if (request.File is { } file) await OpenAsync(file);
        else if (request.Package is { } package)
        {
            if (_library.Find(package) is { } entry) await PlayEntryAsync(entry);
            else ShowStart(T("Spiel nicht gefunden"), T("Es ist nicht mehr in der Bibliothek. Zieh die App-Datei noch einmal hierher."), canOpen: true);
        }
        else if (!_atHome && StartView.Visibility == Visibility.Visible) ShowHome();
    }

    private List<LibraryCard> Cards() => [.. _library.Load().Select(e => new LibraryCard(e, Decode(e.App.Icon), _games.Load(e.App.PackageName).Played))];

    private void ShowHome()
    {
        var entries = _library.Load();
        if (entries.Count == 0)
        {
            if (NeedsGuide)
            {
                ShowGuide();
                return;
            }
            if (IsLocked) ShowStart(T("Noch keine Spiele"), T("Deine Eltern können hier über „Personen“ welche für dich einrichten."), canOpen: false);
            else ShowStart(T("Android-App hierher ziehen"), T("APK, APKS, XAPK oder APKM. Oder installiere ein Spiel über den Play Store."), canOpen: true);
            _atHome = true;
            return;
        }
        LibraryItems.ItemsSource = Cards();
        ShowOnly(LibraryView);
        _atHome = true;
    }

    private void ShowOnly(UIElement view)
    {
        _atHome = false;
        foreach (var other in new UIElement[] { StartView, GuideView, LibraryView, AppView })
            other.Visibility = ReferenceEquals(other, view) ? Visibility.Visible : Visibility.Collapsed;
        AndroidBar.Visibility = IsLocked || ReferenceEquals(view, AppView) || ReferenceEquals(view, GuideView) ? Visibility.Collapsed : Visibility.Visible;
        OpenButton.Visibility = IsLocked || ReferenceEquals(view, StartView) || ReferenceEquals(view, GuideView) ? Visibility.Collapsed : Visibility.Visible;
        HomeButton.Visibility = !ReferenceEquals(view, LibraryView) && _library.Load().Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnPlayTimeClick(object sender, RoutedEventArgs e)
    {
        SavePlaytime(); // das laufende Spiel mitzählen
        new PlayTimeWindow(_games, _library, Today) { Owner = this }.ShowDialog();
        if (_atHome) ShowHome();
    }

    private void OnHomeClick(object sender, RoutedEventArgs e) => ShowHome();

    private async void OnLibraryCardClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LibraryCard card }) await PlayEntryAsync(card.Entry);
    }

    /// <summary>Öffnet die Seite des Spiels, ohne es zu starten.</summary>
    private void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        if (_starting is not null || sender is not FrameworkElement { DataContext: LibraryCard { Entry: var entry } }) return;
        _request++;
        ShowDetails(entry.App, entry.Profile);
        _installed = true;
    }

    private async Task PlayEntryAsync(LibraryEntry entry)
    {
        if (_starting is not null) return; // ein anderer Start läuft noch, dessen Anzeige nicht überschreiben
        _request++;
        ShowDetails(entry.App, entry.Profile);
        _installed = true;
        await PlayAsync();
    }

    private void InitializeSync()
    {
        _syncTimer.Tick += (_, _) =>
        {
            // Nicht während eines Spiels: Der Abgleich könnte Bilder kosten, und Neues installiert man dabei nicht.
            bool playing = _current is { } app && _library.Find(app.PackageName) is not null;
            if (_session.IsRunning && _starting is null && !playing && _sync.IsCompleted) _sync = SyncLibraryAsync();
        };
        _syncTimer.Start();
    }

    private async Task SyncLibraryAsync()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try
        {
            var result = await _session.SyncLibraryAsync(_library, limit.Token);
            if (!result.Changed) return;
            if (_atHome) ShowHome();
            if (result.Added.Count > 0 && _starting is null) SetStatus(F($"Neu in der Bibliothek: {string.Join(", ", result.Added)}"));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException
            or Win32Exception or PlayException or OperationCanceledException) { } // beim nächsten Mal wieder
    }

    private void Remember(ApkInfo app, AndroidProfile profile)
    {
        if (app.PackageName == _app?.PackageName) _installed = true;
        var known = _library.Find(app.PackageName) ?? new LibraryEntry(app, profile.ApiLevel, default);
        _library.TrySave(known with { App = app, ApiLevel = profile.ApiLevel, LastPlayed = DateTime.UtcNow });
        ShowLibraryButtons();
    }

    private void ShowLibraryButtons()
    {
        var visibility = _app is { } app && _library.Find(app.PackageName) is not null ? Visibility.Visible : Visibility.Collapsed;
        ShortcutButton.Visibility = visibility;
        ShowExperience();
        RemoveButton.Visibility = IsLocked ? Visibility.Collapsed : visibility;
        ShortcutButton.Content = T("Desktop-Verknüpfung");
    }

    private void OnShortcutClick(object sender, RoutedEventArgs e)
    {
        if (_app is not { } app || _library.Find(app.PackageName) is not { } entry) return;
        try
        {
            string path = Shortcut.Create(entry, _library, Decode(app.Icon), _person.Id);
            _library.TrySave(entry with { ShortcutPath = path });
            ShortcutButton.Content = T("Verknüpfung angelegt");
        }
        catch (Exception error) when (error is COMException or IOException or UnauthorizedAccessException or InvalidCastException)
        {
            SetStatus(F($"Die Verknüpfung ließ sich nicht anlegen. {error.Message}"));
        }
    }

    private void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        if (_app is not { } app || _library.Find(app.PackageName) is not { } entry) return;
        if (MessageBox.Show(this, F($"{entry.App.Label} aus der Bibliothek nehmen?\n\nDas Spiel und dein Spielstand bleiben in Android. In der Bibliothek erscheint es erst wieder, wenn du es neu installierst oder die App-Datei öffnest und startest."),
                "Andromedock", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _library.Remove(entry, hide: true);
        ShowHome();
    }

    /// <summary>Nach einem Update liegt Andromedock woanders, vorhandene Verknüpfungen ziehen dann mit um.</summary>
    private void RefreshShortcuts()
    {
        foreach (var entry in _library.Load().Where(e => File.Exists(e.ShortcutPath)))
        {
            try { Shortcut.Create(entry, _library, null, _person.Id); }
            catch (Exception error) when (error is COMException or IOException or UnauthorizedAccessException or InvalidCastException) { }
        }
    }
}
