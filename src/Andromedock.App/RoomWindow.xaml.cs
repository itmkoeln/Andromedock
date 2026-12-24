using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Andromedock.Core;
using Andromedock.Core.Play;

namespace Andromedock.App;

/// <summary>Wohnzimmer-Modus: die Bibliothek groß auf dem ganzen Bildschirm, bedienbar nur mit dem Gamepad.</summary>
public partial class RoomWindow : Window
{
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(5) };
    private bool _isBusy, _opensAtStart;

    /// <param name="person">Leer, wenn es nur eine gibt.</param>
    /// <param name="opensAtStart">Andromedock beginnt künftig hier.</param>
    public RoomWindow(string person, bool opensAtStart)
    {
        InitializeComponent();
        Title = Updater.AppName;
        _opensAtStart = opensAtStart;
        Heading.Text = person.Length > 0 ? person : "Andromedock";
        WindowState = WindowState.Maximized;
        _clock.Tick += (_, _) => ShowClock();
        _clock.Start();
        Closed += (_, _) => _clock.Stop();
        ShowClock();
        ShowHints();
        _ = new PadNavigator(this, () => IsActive, Step);
    }

    public event Action<LibraryEntry>? Play;
    public event Action? Cancel;
    public event Action<bool>? OpensAtStartChanged;

    /// <summary>Während ein Spiel startet, ist nur Abbrechen möglich.</summary>
    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            _isBusy = value;
            Games.IsEnabled = !value;
            Topmost = value; // der hochfahrende Emulator soll nicht davor aufblitzen
            ShowHints();
            if (!value) FocusSelected();
        }
    }

    internal void Show(IReadOnlyList<LibraryCard> games)
    {
        string? selected = (Games.SelectedItem as LibraryCard)?.Entry.App.PackageName;
        Games.ItemsSource = games;
        Games.SelectedIndex = games.Count == 0 ? -1 : Math.Max(0, games.ToList().FindIndex(g => g.Entry.App.PackageName == selected));
        if (games.Count == 0) Say(T("Noch keine Spiele. Füge welche in der normalen Ansicht hinzu."));
        FocusSelected();
    }

    public void Say(string text) => Status.Text = text;

    public void Step(PadButton button)
    {
        if (IsBusy)
        {
            if (button == PadButton.B) Cancel?.Invoke();
            return;
        }
        switch (button)
        {
            case PadButton.Left: Select(-1); break;
            case PadButton.Right: Select(1); break;
            case PadButton.LB: Select(-4); break;
            case PadButton.RB: Select(4); break;
            case PadButton.A when Games.SelectedItem is LibraryCard card: Play?.Invoke(card.Entry); break;
            case PadButton.B: Close(); break;
            case PadButton.Y:
                _opensAtStart = !_opensAtStart;
                OpensAtStartChanged?.Invoke(_opensAtStart);
                ShowHints();
                break;
        }
    }

    private void Select(int step)
    {
        if (Games.Items.Count == 0) return;
        Games.SelectedIndex = Math.Clamp(Games.SelectedIndex + step, 0, Games.Items.Count - 1);
        FocusSelected();
    }

    private void FocusSelected()
    {
        if (Games.SelectedItem is not { } item) return;
        Games.UpdateLayout();
        (Games.ItemContainerGenerator.ContainerFromItem(item) as UIElement)?.Focus();
    }

    private void OnSelected(object sender, RoutedEventArgs e)
    {
        if (Games.SelectedItem is { } item) Games.ScrollIntoView(item);
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement { DataContext: LibraryCard }) Step(PadButton.A);
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        PadButton? button = e.Key switch
        {
            Key.Left => PadButton.Left, Key.Right => PadButton.Right, Key.PageUp => PadButton.LB, Key.PageDown => PadButton.RB,
            Key.Return or Key.Space => PadButton.A, Key.Escape => PadButton.B, Key.F2 => PadButton.Y, _ => null,
        };
        if (button is not { } step) return;
        e.Handled = true;
        Step(step);
    }

    private void ShowClock() => Clock.Text = DateTime.Now.ToString("t", Core.Texts.Culture);

    private void ShowHints() => Hints.Text = IsBusy ? F($"{GameInput.NameOf("Pad:B")}  Abbrechen")
        : F($"{GameInput.NameOf("Pad:A")}  Spielen      {GameInput.NameOf("Pad:B")}  Schließen      {GameInput.NameOf("Pad:Y")}  Immer hier beginnen: ") + (_opensAtStart ? T("An") : T("Aus"));
}
