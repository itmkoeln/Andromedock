using System.Diagnostics;
using System.Windows;
using Andromedock.Core;

namespace Andromedock.App;

/// <summary>
/// Zwei Spiele gleichzeitig: Andromedock läuft dafür ein zweites Mal, mit einem anderen Profil und dessen eigenem Android.
/// Dasselbe Android doppelt zu starten würde seine Daten beschädigen.
/// </summary>
public partial class MainWindow
{
    private void OpenSecond(Person person)
    {
        if (SingleInstance.IsOtherOpen)
        {
            SetStatus(T("Es sind schon zwei Fenster offen."));
            return;
        }
        if (HardwareInfo.RamGb < 15 && MessageBox.Show(this, F($"Zwei Androids brauchen viel Arbeitsspeicher. Dieser PC hat {HardwareInfo.RamGb:0} GB, empfohlen sind 16.\n\nTrotzdem öffnen?"),
                "Andromedock", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        Process.Start(new ProcessStartInfo(Environment.ProcessPath!, [App.SecondOption, person.Id]))?.Dispose();
        SetStatus(F($"Das zweite Fenster gehört {person.Name}. Dort hat jedes Spiel seinen eigenen Spielstand."));
    }

    /// <summary>Manches betrifft beide Fenster und darf dem anderen nicht den Boden wegziehen.</summary>
    /// <returns>null, wenn nur dieses offen ist.</returns>
    private static string? OtherWindow => SingleInstance.IsOtherOpen ? T("Schließ zuerst das andere Fenster von Andromedock.") : null;
}
