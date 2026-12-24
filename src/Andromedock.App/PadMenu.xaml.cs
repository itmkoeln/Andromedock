using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Andromedock.Core.Play;

namespace Andromedock.App;

/// <summary>Pausenmenü über dem Spiel, bedienbar mit dem Gamepad. Der erste Eintrag heißt immer Weiterspielen.</summary>
public partial class PadMenu : Window
{
    private int _selected;

    public PadMenu(string game, PixelRect screen, IEnumerable<(string Text, Action Do)> choices)
    {
        InitializeComponent();
        Heading.Text = game;
        foreach (var (text, action) in choices.Prepend((T("Weiterspielen"), () => { })))
        {
            var button = new Button { Content = text, FontSize = 28, Padding = new Thickness(24, 16, 24, 16), Margin = new Thickness(0, 0, 0, 12), Focusable = false };
            button.Click += (_, _) => { Close(); action(); };
            Choices.Children.Add(button);
        }
        SourceInitialized += (_, _) => EmulatorWindow.Move(new WindowInteropHelper(this).Handle, screen);
        // Auch ohne Fokus: Das Spiel darf ihn behalten, wenn Windows ihn nicht hergibt. Es pausiert solange für das Gamepad.
        _ = new PadNavigator(this, () => IsVisible, Step);
        ShowSelected();
    }

    public void Step(PadButton button)
    {
        switch (button)
        {
            case PadButton.Up: _selected = Math.Max(0, _selected - 1); break;
            case PadButton.Down: _selected = Math.Min(Choices.Children.Count - 1, _selected + 1); break;
            case PadButton.A: Choices.Children[_selected].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); return;
            case PadButton.B or PadButton.Menu: Close(); return;
        }
        ShowSelected();
    }

    private void ShowSelected()
    {
        foreach (var (button, i) in Choices.Children.OfType<Button>().Select((b, i) => (b, i)))
            button.SetResourceReference(StyleProperty, i == _selected ? "PrimaryButton" : "QuietButton");
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        PadButton? button = e.Key switch { Key.Up => PadButton.Up, Key.Down => PadButton.Down, Key.Return => PadButton.A, Key.Escape => PadButton.B, _ => null };
        if (button is not { } step) return;
        e.Handled = true;
        Step(step);
    }
}
