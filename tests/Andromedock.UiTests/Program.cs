using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Andromedock.App;
using Andromedock.Core;
using Andromedock.Core.Play;
using Andromedock.Core.Runtime;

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
        bar.ControlsClicked += () => calls.Add("Controls");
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
        Check(string.Join(", ", calls) == "Back, Home, CloseGame, Kiosk True, Controls, Fullscreen, Exit", $"Falsche Befehle: {string.Join(", ", calls)}");
        Wait(300);
        Check(game.WindowState == WindowState.Minimized && !bar.IsVisible, "Nach dem Minimieren muss die Leiste verschwinden.");

        bar.Update(hasGame: true, kiosk: true, fullscreen: true);
        Check(((UIElement)bar.FindName("HomeButton")).Visibility == Visibility.Collapsed, "Im Kiosk-Modus darf es keinen Home-Knopf geben.");
        bar.Update(hasGame: false, kiosk: true, fullscreen: false);
        Check(((UIElement)bar.FindName("CloseGameButton")).Visibility == Visibility.Collapsed
              && ((UIElement)bar.FindName("HomeButton")).Visibility == Visibility.Visible, "Auf dem Desktop fehlt Home oder es bleibt der Spiel-Knopf.");

        // Im Kiosk-Modus beendet erst der zweite Klick.
        game.WindowState = WindowState.Normal;
        game.Activate();
        bar.Update(hasGame: true, kiosk: true, fullscreen: true);
        bar.Introduce();
        Wait(800);
        calls.Clear();
        var exit = (Button)bar.FindName("ExitButton");
        Click(exit);
        Check(calls.Count == 0 && exit.Content is "Wirklich beenden?", "Das X fragt im Kiosk-Modus nicht nach.");
        Wait(5000);
        Check(exit.Content is not "Wirklich beenden?", "Die Rückfrage verfällt nicht.");
        Click(exit);
        Click(exit);
        Check(string.Join(", ", calls) == "Exit", $"Falsche Befehle nach der Rückfrage: {string.Join(", ", calls)}");
        bar.Close();
        game.Close();

        CheckControls();
        CheckSharing();
        CheckBackups();
        CheckReport();
        CheckUpscaling();

        Texts.Use(LanguageChoice.English);
        var english = new GameBar(0);
        english.Update(hasGame: true, kiosk: true, fullscreen: false);
        Check(((Button)english.FindName("CloseGameButton")).Content is "Close game" && ((ToggleButton)english.FindName("KioskToggle")).ToolTip is string tip && tip.StartsWith("Keeps you"), "Die Leiste ist nicht übersetzt.");
        english.Close();
        var controls = new ControlsWindow([new("Key:32", 0, 0)], default);
        Check(((TextBlock)controls.FindName("Hint")).Text.StartsWith("Click the spot") && GameInput.NameOf("Key:32") == "Space", "Die Steuerung ist nicht übersetzt.");
        controls.Close();
    }

    private static void CheckControls()
    {
        var editor = new ControlsWindow([], new PixelRect(40, 40, 940, 540));
        editor.Show();
        editor.Place(0.5, 0.25);
        editor.Assign("Key:49");
        editor.Place(0.9, 0.9);
        editor.Assign("Pad:X");
        editor.Place(0.1, 0.1);
        editor.Assign("Key:49"); // verschiebt die Taste
        Wait(200);
        Check(editor.Bindings.Count == 2 && editor.Bindings[1] == new TouchBinding("Key:49", 0.1, 0.1), "Die Belegung stimmt nicht.");
        Check(GameInput.NameOf("Key:49") == "1" && GameInput.NameOf("Key:81") == "Q", $"Falsche Tastennamen: {GameInput.NameOf("Key:49")}, {GameInput.NameOf("Key:81")}");
        var bindings = editor.Bindings;
        editor.Close();

        // Eine echte Taste muss als Berührung ankommen und darf das Fenster nicht mehr erreichen.
        var typed = new TextBox();
        var game = new Window { Title = "Spiel", Width = 600, Height = 400, Left = 40, Top = 40, Content = typed };
        game.Show();
        game.Activate();
        typed.Focus();
        var touches = new List<Contact>();
        using var input = new GameInput(new WindowInteropHelper(game).Handle, 1000, 500, t => { lock (touches) touches.AddRange(t); return Task.CompletedTask; });
        input.Use(bindings);
        Wait(500);
        foreach (byte key in new byte[] { 49, 49, 50 })
        {
            keybd_event(key, 0, 0, 0);
            Wait(60);
            if (key == 49) keybd_event(key, 0, 0, 0); // Tastenwiederholung
            keybd_event(key, 0, 2, 0);
            Wait(60);
        }
        Wait(300);
        string seen = string.Join(" ", touches.Select(t => $"{t.X},{t.Y},{t.Finger}{(t.Down ? "+" : "-")}"));
        Check(seen == "100,50,1+ 100,50,1- 100,50,1+ 100,50,1-", $"Falsche Berührungen: {seen}");
        Check(typed.Text == "2", $"Belegte Tasten kommen noch im Fenster an oder freie nicht: '{typed.Text}'");
        input.Paused = true;
        keybd_event(49, 0, 0, 0);
        keybd_event(49, 0, 2, 0);
        Wait(200);
        Check(touches.Count == 4 && typed.Text == "21", "Während der Bearbeitung darf die Belegung nicht wirken.");
        input.Paused = false;

        // Wischen, Schnellfeuer und Stick laufen von selbst weiter.
        editor = new ControlsWindow([], new PixelRect(40, 40, 940, 540)) { Kind = BindingKind.Swipe };
        editor.Show();
        editor.Place(0.5, 0.5);
        editor.Assign("Key:49"); // ohne Ziehen gibt es kein Ziel
        editor.Place(new Point(0.1, 0.5), new Point(0.9, 0.5));
        editor.Assign("Key:49");
        editor.Kind = BindingKind.Rapid;
        editor.Place(0.5, 0.2);
        editor.Assign("Key:50");
        editor.Kind = BindingKind.Stick;
        editor.Place(0.2, 0.8);
        editor.Assign("Key:70"); // F ist kein Stick
        editor.Assign("Key:87");
        Wait(200);
        Check(string.Join(" ", editor.Bindings.Select(b => $"{b.Input}/{b.Kind}")) == "Key:49/Swipe Key:50/Rapid Stick:Wasd/Stick", "Die neuen Arten der Belegung stimmen nicht.");
        input.Use(editor.Bindings);
        editor.Close();
        game.Activate();
        typed.Focus();
        Wait(300);
        string Press(byte key, int time)
        {
            lock (touches) touches.Clear();
            keybd_event(key, 0, 0, 0);
            Wait(time);
            keybd_event(key, 0, 2, 0);
            Wait(300);
            lock (touches) return string.Join(" ", touches.Select(t => $"{t.X},{t.Y},{t.Finger}{(t.Down ? "+" : "-")}"));
        }
        string swipe = Press(49, 20), rapid = Press(50, 400), stick = Press(68, 100);
        Check(swipe.StartsWith("100,250,1+ ") && swipe.EndsWith(" 900,250,1+ 900,250,1-") && swipe.Split(' ').Length >= 5, $"Falscher Wisch: {swipe}");
        Check(rapid.Split('-').Length - 1 is >= 3 and <= 6 && rapid.EndsWith('-'), $"Falsches Schnellfeuer: {rapid}");
        Check(stick == "200,400,1+ 265,400,1+ 265,400,1-", $"Falscher Stick: {stick}");
        Check(typed.Text == "21", "Belegte Tasten kommen noch im Fenster an.");
        Console.WriteLine($"Wischen mit {swipe.Split(' ').Length} Berührungen, Schnellfeuer {rapid.Split('-').Length - 1} Mal in 0,4 s.");
        game.Close();
    }

    private static void CheckSharing()
    {
        SharedControls Of(string package, string author) => new(package, "Beispiel", [new TouchBinding("Key:49", 0.5, 0.5), new TouchBinding("Key:50", 0.5, 0.6)], author);
        SharedControls? taken = null;
        string? opened = null;
        var window = new SharingWindow(Of("a.b", "") with { Bindings = [], Author = null }, () => Task.FromResult<IReadOnlyList<SharedControls>>([Of("a.b", "alex"), Of("c.d", "kim")]),
            shared => { taken = shared; return true; }, link => opened = link);
        window.Show();
        Wait(300);
        var submit = (Button)window.FindName("SubmitButton");
        Check(!submit.IsEnabled, "Eine leere Belegung lässt sich nicht einreichen.");
        var entries = (ItemsControl)window.FindName("Entries");
        Check(entries.Items.Count == 1, "Die Liste zeigt andere Spiele.");
        Click(Buttons(entries).Single());
        Wait(100);
        Check(taken?.Author == "alex" && submit.IsEnabled, "Übernehmen wirkt nicht.");
        Click(submit);
        Wait(100);
        Check(opened?.StartsWith("https://github.com/itmkoeln/Andromedock/issues/new?") == true && !opened.Contains("alex"), $"Falsche Einsendung: {opened}");
        window.Close();
        var offline = new SharingWindow(Of("a.b", "x"), () => throw new System.Net.Http.HttpRequestException("aus"), _ => true, _ => { });
        offline.Show();
        Wait(200);
        Check(((TextBlock)offline.FindName("ListText")).Text.Contains("nicht erreichbar"), "Ohne Internet fehlt der Hinweis.");
        offline.Close();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);

    private static void CheckReport()
    {
        string? opened = null;
        var window = new ReportWindow("Andromedock Test", link => opened = link);
        window.Show();
        var send = (Button)window.FindName("SendButton");
        Check(!send.IsEnabled, "Ohne Beschreibung darf man nicht melden können.");
        ((TextBox)window.FindName("Description")).Text = "Bild ist schwarz";
        Check(send.IsEnabled && opened is null, "Der Knopf zum Melden reagiert nicht auf die Beschreibung.");
        Click(send);
        Check(opened?.Contains("title=Bild%20ist%20schwarz") == true && opened.Contains("Andromedock%20Test") && !window.IsVisible, $"Falsche Adresse: {opened}");

        bool reported = false;
        var help = new HelpWindow(() => Task.FromResult("fertig"), (_, _) => Task.FromResult(""), () => reported = true);
        help.Show();
        Check(((Button)help.FindName("DiscordButton")).IsVisible, "Der Discord-Knopf fehlt.");
        Click((Button)help.FindName("CheckButton"));
        Wait(200);
        Check(((TextBlock)help.FindName("CheckText")).Text == "fertig", "Die Suche nach Updates zeigt kein Ergebnis.");
        Click((Button)help.FindName("ReportButton"));
        Check(reported && !help.IsVisible, "Vom Hilfefenster geht es nicht zum Melden.");
    }

    private static void CheckUpscaling()
    {
        // Links rot, rechts blau: Das verrät, ob Bild, Ausschnitt und Maus stimmen.
        var halves = new UniformGrid { Columns = 2 };
        halves.Children.Add(new Border { Background = Brushes.Red });
        halves.Children.Add(new Border { Background = Brushes.Blue });
        var game = new Window { Title = "Spiel", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Width = 320, Height = 180, Left = 0, Top = 0, Content = halves };
        game.Show();
        game.Activate();
        Wait(500);
        var touches = new List<Contact>();
        var monitor = new PixelRect(0, 0, 800, 600); // höher als das Spiel, oben und unten bleibt es schwarz
        using (var big = new UpscaleWindow(new WindowInteropHelper(game).Handle, monitor, (320, 180), t => { lock (touches) touches.AddRange(t); return Task.CompletedTask; }))
        {
            for (int i = 0; i < 20 && big.Upscaler.Frames == 0; i++)
            {
                game.Opacity = i % 2 == 0 ? 1 : 0.99; // ohne Änderung schickt Windows kein neues Bild
                Wait(200);
            }
            Check(big.Error is null, $"Hochskalieren: {big.Error}");
            Check(big.Upscaler.Frames > 0, "Es kam kein Bild an.");
            var (left, right) = (big.Upscaler.Read(200, 200), big.Upscaler.Read(600, 200));
            Check(left is { R: > 240, B: < 15 } && right is { R: < 15, B: > 240 }, $"Falsche Farben: {left}, {right}");
            Check(game.IsActive, "Das Vollbild nimmt dem Spiel den Fokus.");
            foreach (var (x, y) in new[] { (600, 300), (400, 10) }) // rechts in der Mitte, dann auf dem schwarzen Rand
            {
                SetCursorPos(x, y);
                mouse_event(2, 0, 0, 0, 0);
                Wait(100);
                SetCursorPos(x - 200, y);
                Wait(100);
                mouse_event(4, 0, 0, 0, 0);
                Wait(100);
            }
            string seen = string.Join(" ", touches.Select(t => $"{t.X},{t.Y},{t.Finger}{(t.Down ? "+" : "-")}").Distinct());
            Check(seen == "240,90,0+ 160,90,0+ 160,90,0-", $"Falsche Berührungen im Vollbild: {seen}");
            Check(game.IsActive, "Ein Klick ins Vollbild nimmt dem Spiel den Fokus.");
            Console.WriteLine($"Hochskalieren in Ordnung, {big.Upscaler.Frames} Bilder.");
        }

        // Dasselbe über das Spielfenster: hinein, Zoom prüfen, hinaus.
        var screen = (Width: 320, Height: 180);
        using (var window = new GameWindow(new WindowInteropHelper(game).Handle, screen.Width, screen.Height, 0, _ => Task.CompletedTask) { Upscale = true })
        {
            window.SetFullscreen(true);
            for (int i = 0; i < 15; i++)
            {
                game.Opacity = i % 2 == 0 ? 1 : 0.99;
                window.Update([]);
                Wait(150);
            }
            Check(window.IsFullscreen && window.Screen.Width > screen.Width * 2, $"Das Spielbild füllt den Monitor nicht: {window.Screen}");
            Check(window.DescribeUpscaling().StartsWith("FSR") && !window.DescribeUpscaling().Contains(" 0 "), $"Hochskalieren im Vollbild: {window.DescribeUpscaling()}");
            var bar = new GameBar(new WindowInteropHelper(game).Handle, () => window.Screen);
            bar.Update(hasGame: true, kiosk: false, fullscreen: true);
            bar.Introduce();
            Wait(800);
            var middle = bar.PointToScreen(new Point(bar.ActualWidth / 2, bar.ActualHeight / 2));
            Check(bar.IsVisible && WindowFromPoint((int)middle.X, (int)middle.Y) == new WindowInteropHelper(bar).Handle, "Die Leiste liegt nicht über dem hochgerechneten Bild.");
            bar.Close();
            window.SetFullscreen(false);
            Check(window.Screen.Width <= screen.Width + 20 && window.DescribeUpscaling() == "aus", "Nach dem Vollbild bleibt das hochgerechnete Bild stehen.");
        }
        game.Close();
    }

    private static nint WindowFromPoint(int x, int y) => WindowFromPoint((long)(uint)x | (long)y << 32);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint WindowFromPoint(long point);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, uint x, uint y, uint data, nuint extra);

    private static void CheckBackups()
    {
        string home = Directory.CreateTempSubdirectory("andromedock-").FullName;
        var sdk = new AndroidSdk(Path.Combine(home, "sdk"), Path.Combine(home, "avd"));
        string device = Directory.CreateDirectory(Path.GetDirectoryName(sdk.AvdConfig(AndroidProfile.Android14))!).FullName;
        File.WriteAllText(Path.Combine(device, "userdata-qemu.img.qcow2"), "Level 1");
        var backups = new DeviceBackup(sdk, AndroidProfile.Android14);
        bool running = false;
        var window = new BackupWindow(() => backups, AndroidProfile.Android14, () => running, () => Task.CompletedTask);
        window.Show();
        Click((ButtonBase)window.FindName("CreateButton"));
        Wait(1500);
        Check(backups.List().Count == 1, $"Keine Sicherung angelegt: {((TextBlock)window.FindName("Status")).Text}");
        Check(((ItemsControl)window.FindName("Items")).Items.Count == 1, "Die Sicherung steht nicht in der Liste.");
        window.UpdateLayout();
        Check(Buttons(window).Count(b => b.IsVisible && b.Content is "Zurückspielen" or "Löschen") == 2, "Die Knöpfe der Sicherung fehlen.");
        window.Close();
        Directory.Delete(home, true);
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
