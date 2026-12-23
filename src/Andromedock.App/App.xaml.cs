using System.Windows;
using Andromedock.Core;

namespace Andromedock.App;

public partial class App : Application
{
    private void OnStartup(object sender, StartupEventArgs e)
    {
        if (!SingleInstance.TryStart(e.Args))
        {
            Shutdown();
            return;
        }
        ThemeManager.Start(this);
        if (Updater.IsInstalled) FileType.Register();
        var window = new MainWindow();
        window.Show();
        var request = LaunchRequest.Parse(e.Args);
        window.CloseAfterGame = request.Package is not null;
        _ = window.HandleAsync(request);
        _ = window.CheckForUpdateAsync(automatic: true);
        _ = window.CheckForNoticeAsync();
        _ = SingleInstance.ListenAsync(args => _ = window.HandleAsync(LaunchRequest.Parse(args)));
    }
}
