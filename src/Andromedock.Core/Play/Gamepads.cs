namespace Andromedock.Core.Play;

/// <summary>Knöpfe nach ihrer Lage, benannt wie bei Xbox. Die ersten 16 Bit entsprechen XInput.</summary>
[Flags]
public enum PadButton
{
    None = 0,
    Up = 0x0001, Down = 0x0002, Left = 0x0004, Right = 0x0008, Menu = 0x0010, View = 0x0020, LS = 0x0040, RS = 0x0080,
    LB = 0x0100, RB = 0x0200, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000,
    LT = 0x10000, RT = 0x20000,
}

/// <param name="X">Linker Stick von -1 bis 1, rechts ist positiv.</param>
/// <param name="Y">Linker Stick von -1 bis 1, oben ist positiv.</param>
public readonly record struct PadState(PadButton Buttons, double X, double Y)
{
    /// <summary>Die Schultertasten sind stufenlos. Ab einem Viertel gelten sie als gedrückt.</summary>
    public const int TriggerPoint = 64;
}

/// <summary>
/// Liest die Meldungen von DualShock 4 und DualSense. Windows reicht sie unverändert durch, ein Treiber von Sony ist nicht nötig.
/// Über Bluetooth senden beide zunächst eine kurze Fassung, die hier genügt.
/// </summary>
public static class PlayStationPad
{
    private const int Sony = 0x054C, UsbReportLength = 64;
    private static readonly int[] DualShock4 = [0x05C4, 0x09CC, 0x0BA0], DualSense = [0x0CE6, 0x0DF2];

    // Steuerkreuz als Uhrzeigerrichtung: 0 = oben, 1 = oben rechts, … 8 = losgelassen.
    private static readonly PadButton[] Hat =
    [
        PadButton.Up, PadButton.Up | PadButton.Right, PadButton.Right, PadButton.Right | PadButton.Down,
        PadButton.Down, PadButton.Down | PadButton.Left, PadButton.Left, PadButton.Left | PadButton.Up,
    ];

    public static bool IsSupported(int vendor, int product) => vendor == Sony && (DualShock4.Contains(product) || DualSense.Contains(product));

    /// <param name="reportLength">Länge, die das Gerät für seine Meldungen angibt. Sie verrät, ob es per USB oder Bluetooth verbunden ist.</param>
    /// <returns>null bei Meldungen ohne Tasten, etwa vom Mikrofon.</returns>
    public static PadState? Parse(ReadOnlySpan<byte> report, int product, int reportLength)
    {
        bool dualSense = DualSense.Contains(product);
        // Stelle des linken Sticks und die Stellen von Knöpfen und Schultertasten relativ dazu.
        (int start, int buttons, int triggers) = report.Length == 0 ? (-1, 0, 0) : report[0] switch
        {
            0x01 when dualSense && reportLength == UsbReportLength => (1, 7, 4),
            0x31 when dualSense => (2, 7, 4),
            0x01 => (1, 4, 7),
            0x11 when !dualSense => (3, 4, 7),
            _ => (-1, 0, 0),
        };
        if (start < 0 || report.Length < start + Math.Max(buttons, triggers) + 2) return null;

        var data = report[start..];
        byte face = data[buttons], shoulder = data[buttons + 1];
        var pressed = (face & 0x0F) < Hat.Length ? Hat[face & 0x0F] : PadButton.None;
        if ((face & 0x10) != 0) pressed |= PadButton.X;       // Quadrat
        if ((face & 0x20) != 0) pressed |= PadButton.A;       // Kreuz
        if ((face & 0x40) != 0) pressed |= PadButton.B;       // Kreis
        if ((face & 0x80) != 0) pressed |= PadButton.Y;       // Dreieck
        if ((shoulder & 0x01) != 0) pressed |= PadButton.LB;
        if ((shoulder & 0x02) != 0) pressed |= PadButton.RB;
        if ((shoulder & 0x10) != 0) pressed |= PadButton.View; // Share oder Create
        if ((shoulder & 0x20) != 0) pressed |= PadButton.Menu; // Options
        if ((shoulder & 0x40) != 0) pressed |= PadButton.LS;
        if ((shoulder & 0x80) != 0) pressed |= PadButton.RS;
        if (data[triggers] >= PadState.TriggerPoint) pressed |= PadButton.LT;
        if (data[triggers + 1] >= PadState.TriggerPoint) pressed |= PadButton.RT;
        return new PadState(pressed, Axis(data[0]), -Axis(data[1]));

        static double Axis(byte value) => Math.Clamp((value - 128) / 127.0, -1, 1);
    }
}
