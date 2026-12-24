using System.IO;
using System.Windows;
using Andromedock.Core.Play;
using Microsoft.Win32;

namespace Andromedock.App;

public sealed record FileRow(AndroidFile File)
{
    public string Details => string.Create(Core.Texts.Culture, $"{(File.Bytes < 1_000_000 ? $"{Math.Ceiling(File.Bytes / 1e3):0} KB" : $"{File.Bytes / 1e6:0.0} MB")}, {File.Modified:g}");
}

/// <summary>Dateien zwischen PC und Android austauschen.</summary>
public partial class FilesWindow : Window
{
    private readonly Func<Task<IReadOnlyList<AndroidFile>>> _list;
    private readonly Func<IReadOnlyList<string>, IProgress<string>, Task> _send;
    private readonly Func<AndroidFile, string, Task> _fetch;
    private bool _working;

    public FilesWindow(Func<Task<IReadOnlyList<AndroidFile>>> list, Func<IReadOnlyList<string>, IProgress<string>, Task> send, Func<AndroidFile, string, Task> fetch)
    {
        InitializeComponent();
        (_list, _send, _fetch) = (list, send, fetch);
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Loaded += async (_, _) => await WorkAsync(() => Task.CompletedTask, "");
    }

    /// <param name="files">Ordner lässt adb zwar zu, sie enthalten aber leicht unbemerkt viele Gigabyte.</param>
    public Task SendAsync(IReadOnlyList<string> files)
        => files.Count == 0 || files.Any(Directory.Exists) ? Refuse() : WorkAsync(() => _send(files, new Progress<string>(text => Status.Text = text)), T("Kopiert. In Android findest du es unter Downloads."));

    private Task Refuse()
    {
        Status.Text = T("Bitte nur einzelne Dateien, keine Ordner.");
        return Task.CompletedTask;
    }

    private async Task WorkAsync(Func<Task> action, string done)
    {
        if (_working) return;
        _working = true;
        SendButton.IsEnabled = RefreshButton.IsEnabled = Files.IsEnabled = false;
        try
        {
            await action();
            var files = await _list();
            Files.ItemsSource = files.Select(f => new FileRow(f)).ToList();
            Status.Text = done.Length > 0 ? done : files.Count == 0 ? T("In Android liegen noch keine Dateien.") : "";
        }
        catch (Exception e) when (e is PlayException or IOException or UnauthorizedAccessException or InvalidOperationException) { Status.Text = e.Message; }
        finally
        {
            _working = false;
            SendButton.IsEnabled = RefreshButton.IsEnabled = Files.IsEnabled = true;
        }
    }

    private async void OnSendClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Multiselect = true, Title = T("Dateien für Android auswählen") };
        if (dialog.ShowDialog(this) == true) await SendAsync(dialog.FileNames);
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await WorkAsync(() => Task.CompletedTask, "");

    private async void OnFetchClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: FileRow row }) return;
        string extension = Path.GetExtension(row.File.WindowsName);
        var dialog = new SaveFileDialog { FileName = row.File.WindowsName, DefaultExt = extension, Filter = $"{(extension.Length > 1 ? extension[1..].ToUpperInvariant() : T("Alle Dateien"))}|*{(extension.Length > 1 ? extension : ".*")}" };
        if (dialog.ShowDialog(this) != true) return;
        Status.Text = F($"{row.File.Name} wird geholt…");
        await WorkAsync(() => _fetch(row.File, dialog.FileName), F($"Gespeichert: {dialog.FileName}"));
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = !_working && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) await SendAsync(files);
    }
}
