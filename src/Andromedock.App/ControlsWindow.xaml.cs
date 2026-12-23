using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using Andromedock.Core.Play;

namespace Andromedock.App;

/// <summary>Liegt über dem Spiel: Stelle anklicken oder ziehen, dann Taste oder Gamepad-Knopf drücken.</summary>
public partial class ControlsWindow : Window
{
    private const double Circle = 52, StickRadius = 0.13; // Vorgabe als Teil der Bildhöhe
    private readonly List<TouchBinding> _bindings;
    private BindingKind _kind;
    private Point? _start; // hier wurde die Maus gedrückt
    private TouchBinding? _waiting; // hat noch keine Taste

    public ControlsWindow(IReadOnlyList<TouchBinding> bindings, PixelRect screen)
    {
        InitializeComponent();
        _bindings = [.. bindings];
        HoldKind.IsChecked = true;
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
        bool dragged = Math.Abs(from.X - to.X) + Math.Abs(from.Y - to.Y) > 0.02;
        var binding = new TouchBinding("", from.X, from.Y) { Kind = _kind };
        // Ein einfacher Klick genügt beim Stick, der Rand liegt dann oben oder unten, je nachdem, wo Platz ist.
        if (_kind == BindingKind.Stick && !dragged) to = new Point(from.X, from.Y > 0.5 ? from.Y - StickRadius : from.Y + StickRadius);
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
        else if (input == "Stick:Pad") return;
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
            (not null, _) => T("Drücke jetzt die Taste oder den Gamepad-Knopf dafür."),
            (_, BindingKind.Swipe) => T("Zieh mit der Maus von der Stelle zum Ziel."),
            (_, BindingKind.Stick) => T("Klicke in die Mitte des Steuerkreises im Spiel oder zieh von dort bis zu seinem Rand."),
            _ => T("Klicke auf die Stelle im Spiel, die eine Taste drücken soll."),
        };
        KindText.Text = _kind switch
        {
            BindingKind.Latch => T("Einmal drücken hält den Finger auf dem Bildschirm, noch einmal drücken lässt los."),
            BindingKind.Rapid => T("Tippt schnell hintereinander, solange du die Taste hältst."),
            BindingKind.Swipe => T("Ein Tastendruck wischt über den Bildschirm."),
            BindingKind.Stick => T("Für Spiele mit Steuerkreis. Der linke Stick bewegt dann nicht mehr den Zeiger."),
            _ => T("Der Finger liegt auf, solange du die Taste hältst."),
        };
        ClearButton.IsEnabled = _bindings.Count > 0;
        Board.Children.Clear();
        foreach (var binding in _bindings) Add(binding, GameInput.NameOf(binding.Input), waiting: false);
        if (_waiting is { } open) Add(open, "?", waiting: true);
    }

    private void Add(TouchBinding binding, string name, bool waiting)
    {
        var at = OnBoard(binding.X, binding.Y);
        if (binding is { ToX: { } toX, ToY: { } toY })
        {
            var to = OnBoard(toX, toY);
            if (binding.Kind == BindingKind.Swipe) AddArrow(at, to);
            else AddRing(at, (to - at).Length);
        }
        var text = new TextBlock { Text = name + binding.Kind switch { BindingKind.Latch => " ⏺", BindingKind.Rapid => " ⁝⁝", _ => "" }, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        text.SetResourceReference(TextBlock.ForegroundProperty, waiting ? "Ink" : "OnAccent");
        var mark = new Border
        {
            MinWidth = Circle, Height = Circle, Padding = new Thickness(8, 0, 8, 0), CornerRadius = new CornerRadius(Circle / 2), BorderThickness = new Thickness(2),
            Child = text, ToolTip = waiting ? null : T("Rechtsklick entfernt die Belegung"),
        };
        mark.SetResourceReference(Border.BackgroundProperty, waiting ? "Raised" : "Accent");
        mark.SetResourceReference(Border.BorderBrushProperty, "Ink");
        if (!waiting)
        {
            mark.MouseLeftButtonDown += (_, e) => e.Handled = true;
            mark.MouseRightButtonDown += (_, e) =>
            {
                e.Handled = true;
                _bindings.Remove(binding);
                Draw();
            };
        }
        mark.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(mark, at.X - mark.DesiredSize.Width / 2);
        Canvas.SetTop(mark, at.Y - Circle / 2);
        Board.Children.Add(mark);
    }

    private Point OnBoard(double x, double y) => new(x * Board.ActualWidth, y * Board.ActualHeight);

    private void AddArrow(Point from, Point to)
    {
        var way = to - from;
        if (way.Length < 1) return;
        way.Normalize();
        var side = new Vector(-way.Y, way.X);
        var head = to - way * 16;
        AddShape(new Line { X1 = from.X, Y1 = from.Y, X2 = head.X, Y2 = head.Y });
        AddShape(new Polyline { Points = [to - way * 18 + side * 10, to, to - way * 18 - side * 10] });
    }

    private void AddRing(Point center, double radius)
    {
        var ring = new Ellipse { Width = radius * 2, Height = radius * 2 };
        Canvas.SetLeft(ring, center.X - radius);
        Canvas.SetTop(ring, center.Y - radius);
        AddShape(ring);
    }

    private void AddShape(Shape shape)
    {
        shape.StrokeThickness = 4;
        shape.IsHitTestVisible = false;
        shape.SetResourceReference(Shape.StrokeProperty, "Accent");
        Board.Children.Add(shape);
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
