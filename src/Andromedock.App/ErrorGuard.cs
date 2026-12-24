using System.Windows;
using System.Windows.Threading;
using Andromedock.Core;

namespace Andromedock.App;

/// <summary>Fängt Fehler, mit denen niemand gerechnet hat. Ohne dies verschwände das Fenster ohne ein Wort, und Android liefe allein weiter.</summary>
internal static class ErrorGuard
{
    private static bool _showing;
    private static long _shownAt = long.MinValue / 2;

    /// <param name="path">Datei, die auch im Bericht landet.</param>
    /// <param name="show">Zeigt die Meldung.</param>
    public static void Attach(Application app, string path, Action<string> show)
    {
        app.DispatcherUnhandledException += (_, e) => e.Handled = Handle(app, path, show, e.Exception);
        // Hier ist das Programm nicht mehr zu retten, der nächste Bericht soll den Grund aber kennen.
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception error) Write(path, error); };
        TaskScheduler.UnobservedTaskException += (_, e) => Write(path, e.Exception);
    }

    private static bool Handle(Application app, string path, Action<string> show, Exception error)
    {
        Write(path, error);
        // Kommt der Fehler aus einem Zeitgeber, stünde sonst alle paar Sekunden dasselbe Fenster da.
        if (_showing || Environment.TickCount64 - _shownAt < 60_000) return true;
        _showing = true;
        bool canGoOn = app.Windows.OfType<Window>().Any(w => w.IsLoaded);
        try
        {
            show(canGoOn
                ? T("Andromedock ist auf einen unerwarteten Fehler gestoßen und läuft weiter. Klappt danach etwas nicht, starte es neu.\n\nMelde ihn bitte über „Fehler melden“, der Bericht enthält die Einzelheiten.")
                : T("Andromedock konnte nicht starten. Starte es noch einmal. Hilft das nicht, installiere es neu, deine Spielstände bleiben erhalten."));
        }
        finally { (_showing, _shownAt) = (false, Environment.TickCount64); }
        if (!canGoOn) app.Shutdown(1);
        return true;
    }

    private static void Write(string path, Exception error) => ErrorLog.Add(path, Updater.CurrentVersion, DateTime.Now, error);
}
