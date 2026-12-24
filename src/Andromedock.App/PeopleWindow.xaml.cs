using System.IO;
using System.Windows;
using System.Windows.Controls;
using Andromedock.Core;
using Andromedock.Core.Play;

namespace Andromedock.App;

internal sealed record PersonRow(Person Person, bool IsCurrent, bool CanManage, bool CanOpenSecond)
{
    public Visibility SecondVisibility => CanOpenSecond && !IsCurrent ? Visibility.Visible : Visibility.Collapsed;
    public string Name => Person.Name;
    public string Action => IsCurrent ? T("Aktiv") : T("Auswählen");
    public bool CanChoose => !IsCurrent;
    public string Details => !Person.IsChild ? T("Eigenes Android und eigene Spielstände")
        : Person.MinutesPerDay == 0 ? T("Kind, ohne Zeitgrenze") : F($"Kind, {Person.MinutesPerDay} Minuten am Tag");
    public Visibility RemoveVisibility => CanManage && !IsCurrent && Person.Id.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility LimitVisibility => CanManage && Person.IsChild ? Visibility.Visible : Visibility.Collapsed;
}

/// <summary>Person wählen und verwalten. Beim Programmstart nur zum Wählen.</summary>
public partial class PeopleWindow : Window
{
    private readonly string _path;
    private readonly string? _current;
    private readonly bool _locked, _canOpenSecond;
    private readonly Func<Person, Task>? _remove;
    private readonly Func<string, bool> _confirm;
    private People _people;

    /// <param name="current">null beim Programmstart, dann ist noch niemand aktiv.</param>
    /// <param name="locked">Ein Kind ist aktiv und die Eltern haben nicht freigegeben.</param>
    /// <param name="remove">Löscht alles, was einer Person gehört.</param>
    public PeopleWindow(string? current, bool locked, Func<Person, Task>? remove = null, string? path = null, Func<string, bool>? confirm = null, bool canOpenSecond = false)
    {
        InitializeComponent();
        Title = Updater.AppName;
        (_current, _locked, _remove, _path) = (current, locked, remove, path ?? People.DefaultPath);
        _canOpenSecond = canOpenSecond;
        _confirm = confirm ?? (text => MessageBox.Show(this, text, "Andromedock", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes);
        _people = People.Load(_path);
        bool atStart = current is null, child = !atStart && _people.Find(current).IsChild;
        if (atStart) WindowStartupLocation = WindowStartupLocation.CenterScreen;
        else ShowInTaskbar = false;
        AddPanel.Visibility = atStart || locked ? Visibility.Collapsed : Visibility.Visible;
        UnlockButton.Visibility = locked ? Visibility.Visible : Visibility.Collapsed;
        LockButton.Visibility = child && !locked ? Visibility.Visible : Visibility.Collapsed;
        ExtraButton.Visibility = child && _people.Find(current).MinutesPerDay > 0 ? Visibility.Visible : Visibility.Collapsed;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        ShowRows();
        PadNavigator.Attach(this);
    }

    /// <summary>Gewählte Person, null ohne Wechsel.</summary>
    public Person? Chosen { get; private set; }

    /// <summary>Die gewählte Person soll nebenan spielen statt hier.</summary>
    public bool InSecondWindow { get; private set; }

    /// <summary>Neuer Zustand der Sperre, null ohne Änderung.</summary>
    public bool? Unlocked { get; private set; }

    /// <summary>Zusätzlich erlaubte Minuten für heute.</summary>
    public int ExtraMinutes { get; private set; }

    private void ShowRows() => Rows.ItemsSource = _people.All.Select(p => new PersonRow(p, p.Id == _current, _current is not null && !_locked, _canOpenSecond)).ToList();

    private void Update(Func<People, People> change)
    {
        if (!People.TryUpdate(_path, change)) Status.Text = T("Das ließ sich nicht speichern.");
        _people = People.Load(_path);
        ShowRows();
    }

    private void OnChooseClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: PersonRow row }) return;
        // Wer schon als Erwachsener angemeldet ist, muss sich nicht noch einmal ausweisen.
        bool trusted = _current is not null && !_locked;
        if (!row.Person.IsChild && _people.HasChildren && !trusted && !PinWindow.Ask(_people, this)) return;
        Chosen = row.Person;
        DialogResult = true;
    }

    private void OnSecondClick(object sender, RoutedEventArgs e)
    {
        InSecondWindow = true;
        OnChooseClick(sender, e);
        InSecondWindow = Chosen is not null; // die PIN kann gefehlt haben
    }

    private void OnNameChanged(object sender, TextChangedEventArgs e) => AddButton.IsEnabled = NameBox.Text.Trim().Length > 0;

    private void OnAddClick(object sender, RoutedEventArgs e)
    {
        string name = NameBox.Text.Trim();
        bool child = ChildCheck.IsChecked == true;
        if (!_confirm(T("Profile sind eine Testfunktion und mit echten Spielen noch kaum erprobt. Verlass dich bei Kindern noch nicht auf Spielzeit und Sperre.\n\nTrotzdem anlegen?"))) return;
        string? pin = null;
        if (child && !_people.HasPin && (pin = PinWindow.Create(this)) is null) return; // ohne PIN wäre der Schutz keiner
        Update(p => (pin is null ? p : p.WithPin(pin)).With(new Person(People.NewId(), name, child, child ? 60 : 0)));
        NameBox.Clear();
        ChildCheck.IsChecked = false;
        Status.Text = child ? F($"{name} ist angelegt. Wähle das Profil aus, gib es für Eltern frei und installiere die Spiele.") : F($"{name} ist angelegt.");
    }

    private void OnLimitClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: PersonRow { Person: var person }, Tag: string tag }) return;
        Update(p => p.With(person with { MinutesPerDay = Math.Clamp(person.MinutesPerDay + int.Parse(tag), 0, Person.MaxMinutes) }));
    }

    private async void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: PersonRow { Person: { Id.Length: > 0 } person } } || _remove is null) return;
        if (MessageBox.Show(this, F($"{person.Name} endgültig entfernen?\n\nDas Android von {person.Name} wird mit allen Spielen, Spielständen und Sicherungen gelöscht. Das lässt sich nicht rückgängig machen."),
                "Andromedock", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        IsEnabled = false;
        Status.Text = F($"{person.Name} wird entfernt…");
        try
        {
            await _remove(person);
            Update(p => p.Without(person.Id));
            Status.Text = F($"{person.Name} ist entfernt.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or PlayException) { Status.Text = error.Message; }
        finally { IsEnabled = true; }
    }

    private void OnUnlockClick(object sender, RoutedEventArgs e)
    {
        if (!PinWindow.Ask(_people, this)) return;
        Unlocked = true;
        DialogResult = true;
    }

    private void OnLockClick(object sender, RoutedEventArgs e)
    {
        Unlocked = false;
        DialogResult = true;
    }

    private void OnExtraClick(object sender, RoutedEventArgs e)
    {
        if (_locked && !PinWindow.Ask(_people, this)) return;
        ExtraMinutes = 15;
        DialogResult = true;
    }
}
