using System.Windows;
using Andromedock.Core;
using Andromedock.Core.Play;

namespace Andromedock.App;

public partial class App : Application
{
    /// <summary>Beim Neustart nach dem Wechsel, sonst käme die Frage gleich noch einmal.</summary>
    public const string ChosenOption = "--gewaehlt";

    /// <summary>Gibt es Kinder, muss vor jedem Start feststehen, wer spielt. Erwachsene brauchen dann die PIN.</summary>
    private bool ChoosePerson(LaunchRequest request)
    {
        var people = People.Load(People.DefaultPath);
        Person person;
        if (request.Package is not null)
        {
            person = people.Find(request.Person); // die Verknüpfung weiß, wem das Spiel gehört
            if (!person.IsChild && people.HasChildren && !Dialog(() => PinWindow.Ask(people, null))) return false;
        }
        else if (people.HasChildren)
        {
            var window = new PeopleWindow(null, locked: true);
            if (!Dialog(() => window.ShowDialog() == true) || window.Chosen is null) return false;
            person = window.Chosen;
        }
        else return true;
        AppSettings.TryUpdate(AppSettings.DefaultPath, s => s with { Person = person.Id });
        return true;

        // Sonst beendete sich das Programm mit diesem ersten Fenster.
        bool Dialog(Func<bool> show)
        {
            var mode = ShutdownMode;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            bool result = show();
            ShutdownMode = mode;
            return result;
        }
    }

    private void OnStartup(object sender, StartupEventArgs e)
    {
        if (!SingleInstance.TryStart(e.Args))
        {
            Shutdown();
            return;
        }
        ThemeManager.Start(this);
        if (Updater.IsInstalled) FileType.Register();
        AndroidMove.Default.Repair();
        var request = LaunchRequest.Parse(e.Args);
        if (!e.Args.Contains(ChosenOption) && !ChoosePerson(request))
        {
            Shutdown();
            return;
        }
        var window = new MainWindow();
        window.Show();
        window.CloseAfterGame = request.Package is not null;
        _ = window.HandleAsync(request);
        if (request is { File: null, Package: null } && AppSettings.Load(AppSettings.DefaultPath).OpensRoom) window.OpenRoom();
        _ = window.CheckForUpdateAsync(automatic: true);
        _ = window.CheckForNoticeAsync();
        _ = window.LoadReportsAsync();
        _ = SingleInstance.ListenAsync(args => _ = window.HandleAsync(LaunchRequest.Parse(args)));
    }
}
