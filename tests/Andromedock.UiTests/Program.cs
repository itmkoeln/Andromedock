using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Andromedock.App;

namespace Andromedock.UiTests;

/// <summary>Prüft die Bedienleiste an einem leeren Fenster, das für das Spiel steht. Android ist dafür nicht nötig.</summary>
internal static class Program
{
    [STAThread]
    private static int Main()
    {
        try
        {
            Run();
            Console.WriteLine("Bedienleiste in Ordnung.");
            return 0;
        }
        catch (Exception e)
        {
            Console.WriteLine($"FEHLER {e}");
            return 1;
        }
    }

    private static void Run()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        foreach (string theme in new[] { "Dark", "Controls" })
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"pack://application:,,,/Andromedock;component/Themes/{theme}.xaml") });
        var game = new Window { Title = "Spiel", Width = 900, Height = 500, Left = 40, Top = 40, WindowStartupLocation = WindowStartupLocation.Manual, Background = Brushes.SteelBlue };
        game.Show();
        game.Activate();

        var bar = new GameBar(new WindowInteropHelper(game).Handle);
        var calls = new List<string>();
        bar.Back += () => calls.Add("Back");
        bar.Home += () => calls.Add("Home");
        bar.CloseGame += () => calls.Add("CloseGame");
        bar.FullscreenToggled += () => calls.Add("Fullscreen");
        bar.Exit += () => calls.Add("Exit");
        bar.KioskChanged += on => calls.Add($"Kiosk {on}");
        bar.Update(hasGame: true, kiosk: false, fullscreen: false);
        bar.Introduce();
        Wait(1500);
        Check(bar.IsVisible, "Die Leiste erscheint nicht.");
        Check(game.IsActive, "Die Leiste nimmt dem Spiel den Fokus.");
        Check(Math.Abs(bar.Left + bar.ActualWidth / 2 - (game.Left + game.ActualWidth / 2)) < 3, "Die Leiste sitzt nicht in der Mitte.");

        foreach (var button in Buttons(bar).Where(b => b.IsVisible).ToList()) Click(button);
        Check(string.Join(", ", calls) == "Back, Home, CloseGame, Kiosk True, Fullscreen, Exit", $"Falsche Befehle: {string.Join(", ", calls)}");
        Wait(300);
        Check(game.WindowState == WindowState.Minimized && !bar.IsVisible, "Nach dem Minimieren muss die Leiste verschwinden.");

        bar.Update(hasGame: true, kiosk: true, fullscreen: true);
        Check(((UIElement)bar.FindName("HomeButton")).Visibility == Visibility.Collapsed, "Im Kiosk-Modus darf es keinen Home-Knopf geben.");
        bar.Update(hasGame: false, kiosk: true, fullscreen: false);
        Check(((UIElement)bar.FindName("CloseGameButton")).Visibility == Visibility.Collapsed
              && ((UIElement)bar.FindName("HomeButton")).Visibility == Visibility.Visible, "Auf dem Desktop fehlt Home oder es bleibt der Spiel-Knopf.");
        bar.Close();
        game.Close();
    }

    private static void Click(ButtonBase button)
    {
        var peer = UIElementAutomationPeer.CreatePeerForElement(button);
        if (button is ToggleButton) ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)).Toggle();
        else ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        if (button is ToggleButton) button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); // Toggle() löst kein Click aus
        Wait(50);
    }

    private static List<ButtonBase> Buttons(DependencyObject parent)
    {
        var found = new List<ButtonBase>();
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is ButtonBase button) found.Add(button);
            else found.AddRange(Buttons(child));
        }
        return found;
    }

    private static void Wait(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
