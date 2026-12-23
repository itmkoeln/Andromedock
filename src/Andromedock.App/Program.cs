using Andromedock.Core;
using Velopack;

namespace Andromedock.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Muss ganz am Anfang stehen: Bei Installation, Update und Deinstallation startet Velopack die App mit eigenen Argumenten.
        VelopackApp.Build().OnBeforeUninstallFastCallback(_ => FileType.Unregister()).Run();

        Texts.Use(AppSettings.Load(AppSettings.DefaultPath).Language);
        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
