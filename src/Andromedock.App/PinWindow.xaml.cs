using System.Windows;
using Andromedock.Core;

namespace Andromedock.App;

/// <summary>Fragt die Eltern-PIN ab oder legt sie fest.</summary>
public partial class PinWindow : Window
{
    private const int FreeTries = 5;
    private static int _failures;
    private static long _blockedUntil;
    private readonly People? _people;
    private string? _first;

    private PinWindow(People? people, Window? owner)
    {
        InitializeComponent();
        _people = people;
        if (owner is { IsLoaded: true }) Owner = owner;
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Question.Text = people is null ? T("Lege eine PIN aus mindestens vier Ziffern fest. Sie schützt die Profile der Erwachsenen und alle Einstellungen.") : T("Das ist den Eltern vorbehalten. Gib die PIN ein.");
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Loaded += (_, _) => Pin.Focus();
    }

    /// <returns>true ohne Nachfrage, wenn es keine PIN gibt.</returns>
    public static bool Ask(People people, Window? owner) => !people.HasPin || new PinWindow(people, owner).ShowDialog() == true;

    /// <returns>Die neue PIN oder null bei Abbruch.</returns>
    public static string? Create(Window? owner) => new PinWindow(null, owner) is var window && window.ShowDialog() == true ? window._first : null;

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        string pin = Pin.Password;
        Pin.Clear();
        if (_people is null)
        {
            if (!People.IsPin(pin)) Problem.Text = T("Mindestens vier Ziffern, keine Buchstaben.");
            else if (_first is null) (_first, Question.Text, Problem.Text) = (pin, T("Gib dieselbe PIN noch einmal ein."), "");
            else if (_first == pin) DialogResult = true;
            else (_first, Problem.Text) = (null, T("Die beiden PINs sind verschieden. Fang noch einmal an."));
            return;
        }
        // Gegen Durchprobieren. Gilt für das ganze Programm, sonst genügte es, das Fenster neu zu öffnen.
        if (Environment.TickCount64 < _blockedUntil) { Problem.Text = T("Zu viele Versuche. Warte eine Minute."); return; }
        if (_people.Matches(pin))
        {
            _failures = 0;
            DialogResult = true;
            return;
        }
        Problem.Text = T("Die PIN stimmt nicht.");
        if (++_failures % FreeTries == 0) _blockedUntil = Environment.TickCount64 + 60_000;
    }
}
