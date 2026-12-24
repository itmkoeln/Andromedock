namespace Andromedock.Core.Setup;

public enum GuideStep { Pc, Hypervisor, Android, FirstGame }

/// <summary>Was der PC mitbringt, soweit es für Android zählt.</summary>
/// <param name="FreeGb">Auf dem Laufwerk, auf dem Android liegen wird.</param>
/// <param name="IsVirtualizationOff">Im BIOS/UEFI ausgeschaltet.</param>
public sealed record PcFacts(int WindowsBuild, bool Is64BitX86, double RamGb, double FreeGb, bool IsVirtualizationOff, bool HasHypervisor);

/// <param name="Problem">Woran es scheitert. Leer, wenn alles passt.</param>
/// <param name="Warning">Geht, aber nicht gut.</param>
public sealed record GuideState(GuideStep Step, string Problem, string Warning);

/// <summary>
/// Führt vom frischen PC zum ersten Spiel. Der Schritt ergibt sich immer aus dem, was schon da ist.
/// So geht es auch nach einem Neustart des PCs an der richtigen Stelle weiter.
/// </summary>
public static class Guide
{
    private const int OldestWindows = 19041, FreeNeeded = 30;

    /// <param name="needsDownload">Emulator und Android fehlen noch und brauchen Platz.</param>
    public static GuideState For(PcFacts pc, bool isAndroidReady, bool needsDownload)
    {
        string problem = !pc.Is64BitX86 ? T("Andromedock braucht einen Prozessor von Intel oder AMD. Auf PCs mit ARM-Prozessor läuft Googles Emulator noch nicht.")
            : pc.WindowsBuild < OldestWindows ? T("Dieses Windows ist zu alt. Andromedock braucht Windows 11 oder Windows 10 ab Version 2004.")
            : pc.RamGb < 6 ? F($"Android braucht mindestens 8 GB Arbeitsspeicher, dieser PC hat {pc.RamGb:0}.")
            : needsDownload && pc.FreeGb < FreeNeeded ? F($"Auf dem Laufwerk sind nur {pc.FreeGb:0} GB frei, für die Einrichtung braucht Android etwa {FreeNeeded}.")
            : !pc.HasHypervisor && pc.IsVirtualizationOff ? T("Die Virtualisierung ist im BIOS/UEFI ausgeschaltet. Starte den PC neu, öffne das BIOS/UEFI und aktiviere dort Intel VT-x oder AMD SVM.")
            : "";
        string warning = pc.RamGb < 12 ? F($"Mit {pc.RamGb:0} GB Arbeitsspeicher laufen einfache Spiele. Schließe beim Spielen andere Programme.") : "";
        var step = problem.Length > 0 ? GuideStep.Pc : !pc.HasHypervisor ? GuideStep.Hypervisor : !isAndroidReady ? GuideStep.Android : GuideStep.FirstGame;
        return new GuideState(step, problem, warning);
    }
}
