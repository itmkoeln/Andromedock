namespace Andromedock.Core.Play;

/// <summary>
/// Macht aus dem Zustand eines Gamepads einzelne Schritte für Menüs. Richtungen wiederholen sich, solange man sie hält,
/// alle anderen Knöpfe zählen einmal je Druck.
/// </summary>
public sealed class PadSteps
{
    public const int FirstRepeatMs = 400, RepeatMs = 130;
    private const double Tilt = 0.6, Release = 0.35;
    private const PadButton Directions = PadButton.Up | PadButton.Down | PadButton.Left | PadButton.Right;
    private PadButton _before = (PadButton)~0; // was beim Öffnen eines Menüs schon gedrückt ist, zählt nicht
    private PadButton _tilted;
    private long _next;

    /// <param name="now">Fortlaufende Zeit in Millisekunden.</param>
    public PadButton Read(PadState state, long now)
    {
        // Erst weit kippen, dann fast loslassen: So springt die Auswahl nicht, wenn der Stick am Rand zittert.
        double far = Math.Max(Math.Abs(state.X), Math.Abs(state.Y));
        if (far < Release) _tilted = PadButton.None;
        else if (far > Tilt)
            _tilted = Math.Abs(state.X) > Math.Abs(state.Y) ? (state.X > 0 ? PadButton.Right : PadButton.Left) : (state.Y > 0 ? PadButton.Up : PadButton.Down);

        var pressed = state.Buttons | _tilted;
        var result = pressed & ~_before;
        if ((result & Directions) != 0) _next = now + FirstRepeatMs;
        else if ((pressed & Directions) != 0 && now >= _next)
        {
            result |= pressed & Directions & _before;
            _next = now + RepeatMs;
        }
        _before = pressed;
        return result;
    }
}
