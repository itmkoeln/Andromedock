using System.IO;
using System.Windows;
using Andromedock.Core;
using Andromedock.Core.Play;
using Andromedock.Core.Runtime;

namespace Andromedock.App;

/// <summary>Sicherungen öffnen und die wöchentliche Sicherung nach dem Beenden von Android.</summary>
public partial class MainWindow
{
    /// <summary>Die Dateien von Android werden gerade kopiert oder getauscht. Eine Verknüpfung auf dem Desktop käme sonst dazwischen, denn sie wartet auf kein Fenster.</summary>
    private bool _reserved;

    private void RepairDevices()
    {
        // Spielt nebenan jemand, könnte dort gerade eine Sicherung zurückkommen.
        if (SingleInstance.IsOtherOpen) return;
        foreach (var person in People.Load(People.DefaultPath).All)
            foreach (var profile in AndroidProfile.All) BackupsOf(profile, person.Id).Repair();
    }

    /// <param name="person">null = wer gerade spielt.</param>
    private static DeviceBackup BackupsOf(AndroidProfile profile, string? person = null)
        => new(person is null ? AndroidSdk.Default : AndroidSdk.Default with { Person = person }, profile, AppSettings.Load(AppSettings.DefaultPath).BackupFolder);

    private void OnBackupsClick(object sender, RoutedEventArgs e)
    {
        if (_starting is not null) return;
        CloseAfterGame = false; // sonst schlösse sich die App, wenn Android für die Sicherung endet
        new BackupWindow(() => BackupsOf(_desktop), _desktop, () => _session.IsRunning,
            () => EndAsync(T("Android ist beendet."), mayBackup: false), busy => _reserved = busy) { Owner = this }.ShowDialog();
    }

    /// <summary>Scheitert sie, ist das kein Grund, den Nutzer aufzuhalten. Er erfährt es in der Statuszeile.</summary>
    /// <returns>Meldung für die Statuszeile oder null, wenn nichts zu tun war.</returns>
    private async Task<string?> BackUpWeeklyAsync(AndroidProfile profile)
    {
        if (_reserved) return null; // im Sicherungsfenster wird gerade gearbeitet
        var backups = BackupsOf(profile);
        if (!AppSettings.Load(AppSettings.DefaultPath).WeeklyBackup || !backups.IsWeeklyDue(DateTime.Now)) return null;

        _starting = new CancellationTokenSource();
        StopButton.Content = T("Abbrechen");
        StopButton.IsEnabled = true;
        StopButton.Visibility = SetupBar.Visibility = Visibility.Visible;
        SetupBar.Value = 0;
        SetStatus(T("Wöchentliche Sicherung deiner Spielstände…"));
        try
        {
            await backups.CreateAsync(BackupKind.Weekly, DateTime.Now, new Progress<double>(value => SetupBar.Value = value), _starting.Token);
            return T("Android ist beendet, deine Spielstände sind gesichert.");
        }
        catch (OperationCanceledException) { return T("Sicherung abgebrochen. Beim nächsten Beenden wird sie nachgeholt."); }
        catch (Exception error) when (error is PlayException or IOException or UnauthorizedAccessException) { return F($"Die wöchentliche Sicherung hat nicht geklappt. {error.Message}"); }
        finally
        {
            _starting.Dispose();
            _starting = null;
            SetupBar.Visibility = Visibility.Collapsed;
        }
    }
}
