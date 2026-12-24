using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Andromedock.Core.Play;

namespace Andromedock.App;

/// <summary>Zeichnet Belegungen auf eine Fläche, die genau über dem Spielbild liegt.</summary>
internal static class BindingArt
{
    private const double Circle = 52;

    /// <param name="waiting">Hat noch keine Taste.</param>
    /// <returns>Das Schild mit dem Namen der Taste.</returns>
    public static Border Add(Canvas board, TouchBinding binding, string name, bool waiting = false)
    {
        var at = OnBoard(board, binding.X, binding.Y);
        if (binding is { ToX: { } toX, ToY: { } toY })
        {
            var to = OnBoard(board, toX, toY);
            if (binding.Kind == BindingKind.Swipe) AddArrow(board, at, to);
            else AddRing(board, at, (to - at).Length);
        }
        var text = new TextBlock { Text = name + binding.Kind switch { BindingKind.Latch => " ⏺", BindingKind.Rapid => " ⁝⁝", _ => "" }, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        text.SetResourceReference(TextBlock.ForegroundProperty, waiting ? "Ink" : "OnAccent");
        var mark = new Border
        {
            MinWidth = Circle, Height = Circle, Padding = new Thickness(8, 0, 8, 0), CornerRadius = new CornerRadius(Circle / 2), BorderThickness = new Thickness(2), Child = text,
        };
        mark.SetResourceReference(Border.BackgroundProperty, waiting ? "Raised" : "Accent");
        mark.SetResourceReference(Border.BorderBrushProperty, "Ink");
        mark.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(mark, at.X - mark.DesiredSize.Width / 2);
        Canvas.SetTop(mark, at.Y - Circle / 2);
        board.Children.Add(mark);
        return mark;
    }

    private static Point OnBoard(Canvas board, double x, double y) => new(x * board.ActualWidth, y * board.ActualHeight);

    private static void AddArrow(Canvas board, Point from, Point to)
    {
        var way = to - from;
        if (way.Length < 1) return;
        way.Normalize();
        var side = new Vector(-way.Y, way.X);
        var head = to - way * 16;
        AddShape(board, new Line { X1 = from.X, Y1 = from.Y, X2 = head.X, Y2 = head.Y });
        AddShape(board, new Polyline { Points = [to - way * 18 + side * 10, to, to - way * 18 - side * 10] });
    }

    private static void AddRing(Canvas board, Point center, double radius)
    {
        var ring = new Ellipse { Width = radius * 2, Height = radius * 2 };
        Canvas.SetLeft(ring, center.X - radius);
        Canvas.SetTop(ring, center.Y - radius);
        AddShape(board, ring);
    }

    private static void AddShape(Canvas board, Shape shape)
    {
        shape.StrokeThickness = 4;
        shape.IsHitTestVisible = false;
        shape.SetResourceReference(Shape.StrokeProperty, "Accent");
        board.Children.Add(shape);
    }
}
