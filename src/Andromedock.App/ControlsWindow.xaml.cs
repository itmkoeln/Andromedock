using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Andromedock.Core.Play;

namespace Andromedock.App;

/// <summary>Liegt über dem Spiel: Stelle anklicken, dann Taste oder Gamepad-Knopf drücken.</summary>
public partial class ControlsWindow : Window
{
    private const double Circle = 52;
    private readonly List<TouchBinding> _bindings;
    private Point? _waiting; // angeklickte Stelle von 0 bis 1, die noch keine Taste hat

    public ControlsWindow(IReadOnlyList<TouchBinding> bindings, PixelRect screen)
    {
        InitializeComponent();
        _bindings = [.. bindings];
        SourceInitialized += (_, _) => EmulatorWindow.Move(new WindowInteropHelper(this).Handle, screen);
        SizeChanged += (_, _) => Draw();
        Draw();
    }

    public IReadOnlyList<TouchBinding> Bindings => _bindings;

    /// <param name="x">Lage von 0 bis 1.</param>
    public void Place(double x, double y)
    {
        _waiting = _bindings.Count < ControlStore.Limit ? new Point(Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1)) : null;
        Draw();
    }

    public void Assign(string input)
    {
        if (_waiting is not { } at) return;
        _bindings.RemoveAll(b => b.Input == input); // eine Taste hat nur eine Stelle
        _bindings.Add(new TouchBinding(input, at.X, at.Y));
        _waiting = null;
        Draw();
    }

    private void Draw()
    {
        Hint.Text = _waiting is not null ? T("Drücke jetzt die Taste oder den Gamepad-Knopf dafür.") : T("Klicke auf die Stelle im Spiel, die eine Taste drücken soll.");
        ClearButton.IsEnabled = _bindings.Count > 0;
        Board.Children.Clear();
        foreach (var binding in _bindings) Add(binding.X, binding.Y, GameInput.NameOf(binding.Input), binding);
        if (_waiting is { } at) Add(at.X, at.Y, "?", null);
    }

    private void Add(double x, double y, string name, TouchBinding? binding)
    {
        var text = new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        text.SetResourceReference(TextBlock.ForegroundProperty, binding is null ? "Ink" : "OnAccent");
        var mark = new Border
        {
            MinWidth = Circle, Height = Circle, Padding = new Thickness(8, 0, 8, 0), CornerRadius = new CornerRadius(Circle / 2), BorderThickness = new Thickness(2),
            Child = text, ToolTip = binding is null ? null : T("Rechtsklick entfernt die Belegung"),
        };
        mark.SetResourceReference(Border.BackgroundProperty, binding is null ? "Raised" : "Accent");
        mark.SetResourceReference(Border.BorderBrushProperty, "Ink");
        if (binding is not null)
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
        Canvas.SetLeft(mark, x * Board.ActualWidth - mark.DesiredSize.Width / 2);
        Canvas.SetTop(mark, y * Board.ActualHeight - Circle / 2);
        Board.Children.Add(mark);
    }

    private void OnBoardClick(object sender, MouseButtonEventArgs e)
    {
        var at = e.GetPosition(Board);
        Place(at.X / Board.ActualWidth, at.Y / Board.ActualHeight);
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
