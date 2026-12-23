using System.Runtime.InteropServices;

namespace Andromedock.Core.Play;

/// <summary>Rechteck in echten Bildschirmpixeln, im Speicher aufgebaut wie RECT von Windows.</summary>
[StructLayout(LayoutKind.Sequential)]
public record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    private const int MaxMargin = 80;

    public readonly int Width => Right - Left;
    public readonly int Height => Bottom - Top;

    /// <summary>Größtes mittiges Rechteck mit dem gewünschten Seitenverhältnis.</summary>
    public readonly PixelRect Fit(int width, int height)
    {
        double scale = Math.Min((double)Width / width, (double)Height / height);
        int w = (int)Math.Round(width * scale), h = (int)Math.Round(height * scale);
        int x = Left + (Width - w) / 2, y = Top + (Height - h) / 2;
        return new PixelRect(x, y, x + w, y + h);
    }

    public readonly bool IsClose(PixelRect other) => Math.Abs(Left - other.Left) <= 1 && Math.Abs(Top - other.Top) <= 1
        && Math.Abs(Right - other.Right) <= 1 && Math.Abs(Bottom - other.Bottom) <= 1;

    /// <summary>
    /// Fensterlage, bei der das Bild genau auf dem Ziel liegt. Rechnet immer vom Ziel aus, nie vom letzten Stand,
    /// damit sich Fehler nicht aufschaukeln.
    /// </summary>
    /// <returns>null, wenn Bild und Fenster gerade nicht zusammenpassen, etwa mitten in einer Größenänderung.</returns>
    public static PixelRect? WindowFor(PixelRect target, PixelRect window, PixelRect screen)
    {
        int left = screen.Left - window.Left, top = screen.Top - window.Top, right = window.Right - screen.Right, bottom = window.Bottom - screen.Bottom;
        return Math.Min(Math.Min(left, top), Math.Min(right, bottom)) < 0 || Math.Max(Math.Max(left, top), Math.Max(right, bottom)) > MaxMargin
            ? null : new PixelRect(target.Left - left, target.Top - top, target.Right + right, target.Bottom + bottom);
    }
}
