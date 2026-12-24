using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Andromedock.Core.Play;

namespace Andromedock.App;

/// <summary>Liegt über dem Spiel: Stelle anklicken oder ziehen, dann Taste oder Gamepad-Knopf drücken.</summary>
public partial class ControlsWindow : Window
{
    private const double StickRadius = 0.13; // Vorgabe als Teil der Bildhöhe
    private readonly List<TouchBinding> _bindings;
    private static readonly int[] PauseChoices = [100, 300, 1000, 3000];
    private BindingKind _kind;
    private int _pause = 300;
    private Point? _start; // hier wurde die Maus gedrückt
    private TouchBinding? _waiting; // hat noch keine Taste

    public ControlsWindow(IReadOnlyList<TouchBinding> bindings, PixelRect screen)
    {
        InitializeComponent();
        _bindings = [.. bindings];
        HoldKind.IsChecked = true;
        foreach (int pause in PauseChoices)
        {
            var choice = new RadioButton { Content = F($"{pause / 1000.0:0.#} s"), GroupName = "Pause", Focusable = false, IsChecked = pause == _pause };
            choice.SetResourceReference(StyleProperty, "TextSegment");
            choice.Checked += (_, _) => _pause = pause;
            Pauses.Children.Add(choice);
        }
        SourceInitialized += (_, _) => EmulatorWindow.Move(new WindowInteropHelper(this).Handle, screen);
        SizeChanged += (_, _) => Draw();
        Draw();
    }

    public IReadOnlyList<TouchBinding> Bindings => _bindings;

    public BindingKind Kind
    {
        get => _kind;
        set
        {
            _kind = value;
            _waiting = null;
            Draw();
        }
    }

    public void Place(double x, double y) => Place(new Point(x, y), new Point(x, y));

    /// <param name="from">Lage von 0 bis 1.</param>
    /// <param name="to">Wo die Maus losgelassen wurde. Nur für Wischen und Stick von Bedeutung.</param>
    public void Place(Point from, Point to)
    {
        (from, to) = (Clamp(from), Clamp(to));
        if (_waiting is { Steps: { } steps } macro)
        {
            if (steps.Length < TouchBinding.MaxSteps) _waiting = macro with { Steps = [.. steps, new MacroStep(from.X, from.Y, _pause)] };
            Draw();
            return;
        }
        bool dragged = Math.Abs(from.X - to.X) + Math.Abs(from.Y - to.Y) > 0.02;
        var binding = new TouchBinding("", from.X, from.Y) { Kind = _kind };
        // Ein einfacher Klick genügt beim Stick, der Rand liegt dann oben oder unten, je nachdem, wo Platz ist.
        if (_kind == BindingKind.Stick && !dragged) to = new Point(from.X, from.Y > 0.5 ? from.Y - StickRadius : from.Y + StickRadius);
        if (_kind == BindingKind.Macro) binding = binding with { Steps = [] };
        if (_kind is BindingKind.Swipe or BindingKind.Stick) binding = binding with { ToX = to.X, ToY = to.Y };
        _waiting = _bindings.Count >= ControlStore.Limit || (_kind == BindingKind.Swipe && !dragged) ? null : binding;
        Draw();

        static Point Clamp(Point p) => new(Math.Clamp(p.X, 0, 1), Math.Clamp(p.Y, 0, 1));
    }

    /// <param name="input">Beim Stick gilt W für WASD und eine Pfeiltaste für alle vier.</param>
    public void Assign(string input)
    {
        if (_waiting is not { } waiting) return;
        if (waiting.Kind == BindingKind.Stick)
            input = input switch { "Key:87" => "Stick:Wasd", "Key:37" or "Key:38" or "Key:39" or "Key:40" => "Stick:Arrows", "Stick:Pad" => input, _ => "" };
        else if (input == "Stick:Pad" || waiting.Steps is { Length: 0 }) return; // ein Makro braucht mindestens zwei Stellen
        if (input.Length == 0) return;
        var binding = waiting with { Input = input };
        _bindings.RemoveAll(binding.Collides); // eine Taste hat nur eine Aufgabe
        _bindings.Add(binding);
        _waiting = null;
        Draw();
    }

    private void Draw()
    {
        Hint.Text = (_waiting, _kind) switch
        {
            (not null, BindingKind.Stick) => T("Drücke W für WASD, eine Pfeiltaste für alle vier oder bewege den linken Stick am Gamepad."),
            ({ Steps.Length: 0 }, _) => T("Klicke die nächste Stelle an."),
            ({ Steps.Length: > 0 }, _) => T("Klicke weitere Stellen an oder drücke jetzt die Taste oder den Gamepad-Knopf dafür."),
            (not null, _) => T("Drücke jetzt die Taste oder den Gamepad-Knopf dafür."),
            (_, BindingKind.Macro) => T("Klicke die Stellen der Reihe nach an."),
            (_, BindingKind.Swipe) => T("Zieh mit der Maus von der Stelle zum Ziel."),
            (_, BindingKind.Stick) => T("Klicke in die Mitte des Steuerkreises im Spiel oder zieh von dort bis zu seinem Rand."),
            _ => T("Klicke auf die Stelle im Spiel, die eine Taste drücken soll."),
        };
        KindText.Text = _kind switch
        {
            BindingKind.Latch => T("Einmal drücken hält den Finger auf dem Bildschirm, noch einmal drücken lässt los."),
            BindingKind.Rapid => T("Tippt schnell hintereinander, solange du die Taste hältst."),
            BindingKind.Macro => F($"Ein Tastendruck tippt nacheinander auf bis zu {TouchBinding.MaxSteps + 1} Stellen."),
            BindingKind.Swipe => T("Ein Tastendruck wischt über den Bildschirm."),
            BindingKind.Stick => T("Für Spiele mit Steuerkreis. Der linke Stick bewegt dann nicht mehr den Zeiger."),
            _ => T("Der Finger liegt auf, solange du die Taste hältst."),
        };
        PausePanel.Visibility = _kind == BindingKind.Macro ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.IsEnabled = _bindings.Count > 0;
        Board.Children.Clear();
        foreach (var binding in _bindings) Add(binding, GameInput.NameOf(binding.Input), waiting: false);
        if (_waiting is { } open) Add(open, "?", waiting: true);
    }

    private void Add(TouchBinding binding, string name, bool waiting)
    {
        var mark = BindingArt.Add(Board, binding, name, waiting);
        if (waiting) return;
        mark.ToolTip = T("Rechtsklick entfernt die Belegung");
        mark.MouseLeftButtonDown += (_, e) => e.Handled = true;
        mark.MouseRightButtonDown += (_, e) =>
        {
            e.Handled = true;
            _bindings.Remove(binding);
            Draw();
        };
    }

    private Point Part(MouseEventArgs e) => e.GetPosition(Board) is var at ? new Point(at.X / Board.ActualWidth, at.Y / Board.ActualHeight) : default;

    private void OnBoardDown(object sender, MouseButtonEventArgs e)
    {
        _start = Part(e);
        Board.CaptureMouse();
        Place(_start.Value, _start.Value);
    }

    private void OnBoardMove(object sender, MouseEventArgs e)
    {
        if (_start is { } start && _kind is BindingKind.Swipe or BindingKind.Stick) Place(start, Part(e));
    }

    private void OnBoardUp(object sender, MouseButtonEventArgs e)
    {
        _start = null;
        Board.ReleaseMouseCapture();
    }

    private void OnKindChecked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } && Enum.TryParse(tag, out BindingKind kind) && kind != _kind) Kind = kind;
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.System) return; // Alt+F4 und Co.
        e.Handled = true;
        if (e.Key == Key.Escape)
        {
            if (_waiting is null) Close();
            _waiting = null;
            Draw();
        }
        else if (GameInput.CanBind(e.Key)) Assign($"Key:{KeyInterop.VirtualKeyFromKey(e.Key)}");
    }

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        _bindings.Clear();
        _waiting = null;
        Draw();
    }

    private void OnDoneClick(object sender, RoutedEventArgs e) => Close();
}
