using System.Windows;
using Andromedock.Core;
using Andromedock.Core.Play;

namespace Andromedock.App;

public partial class App : Application
{
    /// <summary>Beim Neustart nach dem Wechsel, sonst käme die Frage gleich noch einmal.</summary>
    public const string ChosenOption = "--gewaehlt";

    /// <summary>Zweites Fenster, danach folgt die Kennung der Person.</summary>
    public const string SecondOption = "--second";

    /// <summary>Startet dieses Fenster neu, etwa für eine andere Sprache oder Person.</summary>
    public static void Restart(string person)
    {
        SingleInstance.Release();
        string[] args = SingleInstance.IsSecond ? [SecondOption, person] : [ChosenOption];
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, args))?.Dispose();
        Current.Shutdown();
    }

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
        ErrorGuard.Attach(this, ErrorLog.DefaultPath, text => MessageBox.Show(text, "Andromedock", MessageBoxButton.OK, MessageBoxImage.Error));
        string? second = e.Args is [SecondOption, var id, ..] ? id : null;
        if (!SingleInstance.TryStart(e.Args, second is not null))
        {
            Shutdown();
            return;
        }
        ThemeManager.Start(this);
        if (Updater.IsInstalled) FileType.Register();
        Updater.RemoveOldStarters();
        if (!SingleInstance.IsOtherOpen) AndroidMove.Default.Repair();
        var request = LaunchRequest.Parse(e.Args);
        if (second is null && !e.Args.Contains(ChosenOption) && !ChoosePerson(request))
        {
            Shutdown();
            return;
        }
        string person = People.Load(People.DefaultPath).Find(second ?? AppSettings.Load(AppSettings.DefaultPath).Person).Id;
        if (!SingleInstance.TryTakePerson(person))
        {
            MessageBox.Show(T("Dieses Profil ist schon im anderen Fenster offen. Wähle dort zuerst eine andere Person oder schließ es."), "Andromedock", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }
        (People.ActiveId, AndroidSdk.ActiveSlot) = (person, second is null ? 0 : 1);
        var window = new MainWindow();
        window.Show();
        window.CloseAfterGame = request.Package is not null;
        _ = window.HandleAsync(request);
        if (second is null && request is { File: null, Package: null } && AppSettings.Load(AppSettings.DefaultPath).OpensRoom) window.OpenRoom();
        _ = window.CheckForUpdateAsync(automatic: true);
        _ = window.CheckForNoticeAsync();
        _ = window.LoadReportsAsync();
        _ = SingleInstance.ListenAsync(args => _ = window.HandleAsync(LaunchRequest.Parse(args)));
    }
}
