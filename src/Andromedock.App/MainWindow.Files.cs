using System.Windows;

namespace Andromedock.App;

/// <summary>Dateien mit Android austauschen.</summary>
public partial class MainWindow
{
    private void OnFilesClick(object sender, RoutedEventArgs e) => OpenFiles([]);

    /// <param name="files">Werden gleich nach Android kopiert.</param>
    private void OpenFiles(IReadOnlyList<string> files)
    {
        if (!_session.IsRunning || _starting is not null)
        {
            SetStatus(T("Starte zuerst Android, dann kannst du Dateien austauschen."));
            return;
        }
        var window = new FilesWindow(() => _session.ListFilesAsync(), (send, progress) => _session.SendFilesAsync(send, progress), (file, target) => _session.FetchFileAsync(file, target)) { Owner = this };
        if (files.Count > 0) window.ContentRendered += async (_, _) => await window.SendAsync(files);
        window.ShowDialog();
    }
}
