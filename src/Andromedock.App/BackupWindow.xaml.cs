using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using Andromedock.Core;
using Andromedock.Core.Play;
using Andromedock.Core.Runtime;
using Microsoft.Win32;

namespace Andromedock.App;

public sealed record BackupRow(Backup Backup)
{
    public string Title => Backup.Created.ToString(T("dddd, d. MMMM yyyy, HH:mm"), Core.Texts.Culture);
    public string Details => string.Create(Core.Texts.Culture, $"{Backup.Bytes / 1e9:0.0} GB, ") + Backup.Kind switch
    {
        BackupKind.Weekly => T("automatisch"),
        BackupKind.BeforeUpdate => T("vor einem Update"),
        BackupKind.Imported => T("aus einer Datei"),
        BackupKind.BeforeRestore => T("Stand vor dem Zurückspielen"),
        _ => T("von Hand"),
    } + $", {Path.GetPathRoot(Backup.Folder)}";
}

/// <summary>Sicherungen einer Android-Version anlegen, zurückspielen und löschen.</summary>
public partial class BackupWindow : Window
{
    private readonly Func<DeviceBackup> _open;
    private DeviceBackup _backups;
    private readonly string _android;
    private readonly Func<bool> _isRunning;
    private readonly Func<Task> _stopAndroid;
    private readonly Action<bool>? _busy;
    private CancellationTokenSource? _working;

    /// <param name="busy">Erfährt, wann die Dateien von Android nicht angerührt werden dürfen.</param>
    /// <param name="open">Liefert die Sicherungen am gerade eingestellten Ort.</param>
    public BackupWindow(Func<DeviceBackup> open, AndroidProfile profile, Func<bool> isRunning, Func<Task> stopAndroid, Action<bool>? busy = null)
    {
        InitializeComponent();
        (_open, _backups, _android, _isRunning, _stopAndroid, _busy) = (open, open(), profile.Name, isRunning, stopAndroid, busy);
        Title = Heading.Text = F($"Sicherungen von {profile.Name}");
        Weekly.IsChecked = AppSettings.Load(AppSettings.DefaultPath).WeeklyBackup;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Closing += OnClosing;
        ShowList();
        if (!_backups.HasData) Status.Text = F($"{_android} wurde noch nie gestartet, es gibt noch nichts zu sichern.");
    }

    private void ShowList()
    {
        var rows = _backups.List().Select(b => new BackupRow(b)).ToList();
        Items.ItemsSource = rows;
        Empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Place.Text = F($"Gespeichert wird in {_backups.Home}");
        CreateButton.IsEnabled = _backups.HasData;
        FolderButton.IsEnabled = rows.Count > 0;
        TakeOverButton.Visibility = _backups.Older is null ? Visibility.Collapsed : Visibility.Visible;
        if (_backups.Older is { } older) TakeOverButton.Content = F($"Aus {older.Name}");
    }

    private async void OnCreateClick(object sender, RoutedEventArgs e)
    {
        if (_isRunning() && !Ask(T("Für die Sicherung wird Android samt Spiel beendet.\n\nJetzt beenden und sichern?"))) return;
        await WorkAsync(T("Android wird gesichert…"), T("Die Sicherung ist fertig."),
            (progress, cancel) => _backups.CreateAsync(BackupKind.Manual, DateTime.Now, progress, cancel));
    }

    private async void OnRestoreClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: BackupRow row }) return;
        if (!Ask(F($"Alle Spiele in {_android} gehen auf den Stand vom {row.Title} zurück.\n\n")
                 + T("Der jetzige Stand wird vorher selbst als Sicherung abgelegt. Android wird beendet, falls es läuft.\n\nJetzt zurückspielen?"))) return;
        await WorkAsync(T("Die Sicherung wird zurückgespielt…"), T("Zurückgespielt. Der nächste Start von Android dauert einmal länger."),
            (progress, cancel) => _backups.RestoreAsync(row.Backup, DateTime.Now, progress, cancel));
    }

    private async void OnTakeOverClick(object sender, RoutedEventArgs e)
    {
        if (_backups.Older is not { } older
            || !Ask(F($"Alles aus {older.Name} nach {_android} kopieren?\n\n")
                    + F($"Anmeldung, Spiele und Spielstände aus {older.Name} ersetzen dann, was bisher in {_android} war. Das wird vorher als Sicherung abgelegt. {older.Name} selbst bleibt, wie es ist, und beide laufen danach getrennt weiter.\n\n")
                    + T("Google kann verlangen, dass du dich neu anmeldest. Android wird beendet, falls es läuft."))) return;
        await TakeOverAsync();
    }

    internal Task TakeOverAsync()
        => WorkAsync(T("Die Daten werden übernommen…"), F($"Übernommen. Wähle auf der Seite eines Spiels {_android}, um dort weiterzuspielen. Der erste Start dauert länger."),
            (progress, cancel) => _backups.TakeOverAsync(DateTime.Now, progress, cancel));

    private async void OnExportClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: BackupRow row }) return;
        var dialog = new SaveFileDialog { Title = T("Sicherung als Datei speichern"), FileName = _backups.FileNameOf(row.Backup), DefaultExt = DeviceBackup.Extension, Filter = FileFilter };
        if (dialog.ShowDialog(this) == true) await ExportAsync(row.Backup, dialog.FileName);
    }

    /// <summary>Android darf weiterlaufen, denn gepackt wird die fertige Sicherung. Das Prüfen der Daten gehört nicht in den Thread der Oberfläche.</summary>
    internal Task ExportAsync(Backup backup, string file)
        => WorkAsync(T("Die Sicherung wird als Datei gespeichert…"), T("Gespeichert. In der Datei steckt auch deine Google-Anmeldung, gib sie nicht weiter."),
            (progress, cancel) => Task.Run(() => _backups.ExportAsync(backup, file, progress, cancel), cancel), stopsAndroid: false);

    private async void OnImportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = T("Sicherung aus einer Datei einlesen"), Filter = FileFilter };
        if (dialog.ShowDialog(this) == true) await ImportAsync(dialog.FileName);
    }

    internal Task ImportAsync(string file)
        => WorkAsync(T("Die Datei wird eingelesen und geprüft…"), T("Eingelesen. In Android ändert sich erst etwas, wenn du sie in der Liste zurückspielst."),
            (progress, cancel) => Task.Run(() => _backups.ImportAsync(file, DateTime.Now, progress, cancel), cancel), stopsAndroid: false);

    private static string FileFilter => $"{T("Sicherung von Andromedock")}|*{DeviceBackup.Extension}";

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: BackupRow row }
            || !Ask(F($"Die Sicherung vom {row.Title} endgültig löschen?"))) return;
        try { _backups.Remove(row.Backup); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Status.Text = error.Message; }
        ShowList();
    }

    private async Task WorkAsync(string doing, string done, Func<IProgress<double>, CancellationToken, Task> action, bool stopsAndroid = true)
    {
        if (_working is not null) return;
        _working = new CancellationTokenSource();
        _busy?.Invoke(true);
        CreateButton.IsEnabled = ImportButton.IsEnabled = TakeOverButton.IsEnabled = Items.IsEnabled = PlaceButton.IsEnabled = false;
        CancelButton.Visibility = Visibility.Visible;
        FolderButton.Visibility = Visibility.Collapsed;
        try
        {
            if (stopsAndroid && _isRunning())
            {
                Status.Text = T("Android wird beendet…");
                await _stopAndroid();
            }
            Status.Text = doing;
            Progress.Value = 0;
            Progress.Visibility = Visibility.Visible;
            await action(new Progress<double>(value => Progress.Value = value), _working.Token);
            Status.Text = done;
        }
        catch (OperationCanceledException) { Status.Text = T("Abgebrochen, es wurde nichts verändert."); }
        catch (Exception error) when (error is PlayException or IOException or UnauthorizedAccessException) { Status.Text = error.Message; }
        finally
        {
            _working.Dispose();
            _working = null;
            _busy?.Invoke(false);
            ImportButton.IsEnabled = TakeOverButton.IsEnabled = Items.IsEnabled = PlaceButton.IsEnabled = true;
            Progress.Visibility = Visibility.Hidden;
            CancelButton.Visibility = Visibility.Collapsed;
            FolderButton.Visibility = Visibility.Visible;
            ShowList();
        }
    }

    private void OnPlaceClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = T("Ordner für Sicherungen wählen") };
        if (dialog.ShowDialog(this) != true) return;
        string folder = Path.GetFullPath(dialog.FolderName), own = Path.GetDirectoryName(AppSettings.DefaultPath)!;
        if ((folder + Path.DirectorySeparatorChar).StartsWith(own + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            Status.Text = T("Dieser Ordner gehört Andromedock selbst. Wähle einen anderen.");
            return;
        }
        AppSettings.TryUpdate(AppSettings.DefaultPath, s => s with { BackupFolder = folder });
        _backups = _open();
        ShowList();
        Status.Text = T("Neue Sicherungen landen ab jetzt dort. Vorhandene bleiben, wo sie sind.");
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => _working?.Cancel();

    private void OnWeeklyClick(object sender, RoutedEventArgs e)
    {
        bool weekly = Weekly.IsChecked == true;
        AppSettings.TryUpdate(AppSettings.DefaultPath, s => s with { WeeklyBackup = weekly });
    }

    private void OnFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!Directory.Exists(_backups.Home)) Directory.CreateDirectory(_backups.Home);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_backups.Home}\""))?.Dispose();
        }
        catch (Exception error) when (error is Win32Exception or IOException or UnauthorizedAccessException) { Status.Text = error.Message; }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_working is null) return;
        e.Cancel = true; // erst sauber abbrechen
        _working.Cancel();
    }

    private bool Ask(string question)
        => MessageBox.Show(this, question, "Andromedock", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
}
