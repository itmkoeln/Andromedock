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
using Andromedock.Core.Apk;
using Andromedock.Core.Play;
using Andromedock.Core.Runtime;

namespace Andromedock.UiTests;

/// <summary>Prüft die Bedienleiste an einem leeren Fenster, das für das Spiel steht. Android ist dafür nicht nötig.</summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args is ["--pictures", var folder])
            {
                Prepare();
                return Pictures.Create(folder, Wait);
            }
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

    private static void Prepare()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        foreach (string theme in new[] { "Dark", "Controls" })
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"pack://application:,,,/Andromedock;component/Themes/{theme}.xaml") });
    }

    private static void Run()
    {
        Prepare();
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
        bar.ScreenshotClicked += () => calls.Add("Screenshot");
        bar.RecordToggled += () => calls.Add("Record");
        bar.KioskChanged += on => calls.Add($"Kiosk {on}");
        bar.Update(hasGame: true, kiosk: false, fullscreen: false);
        bar.Introduce();
        Wait(1500);
        Check(bar.IsVisible, "Die Leiste erscheint nicht.");
        Check(game.IsActive, "Die Leiste nimmt dem Spiel den Fokus.");
        Check(Math.Abs(bar.Left + bar.ActualWidth / 2 - (game.Left + game.ActualWidth / 2)) < 3, "Die Leiste sitzt nicht in der Mitte.");

        foreach (var button in Buttons(bar).Where(b => b.IsVisible).ToList()) Click(button);
        Check(string.Join(", ", calls) == "Back, Home, CloseGame, Kiosk True, Controls, Screenshot, Record, Fullscreen, Exit", $"Falsche Befehle: {string.Join(", ", calls)}");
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
        CheckPeople();
        CheckRoom();
        CheckExperience();
        CheckKeys();
        CheckFiles();
        CheckAbout();
        CheckTestRound();
        CheckErrors();
        CheckHotkeys();
        CheckBackups();
        CheckPlayTime();
        CheckReport();
        CheckUpscaling();
        CheckRecording();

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
        editor.Kind = BindingKind.Macro;
        Check(((UIElement)editor.FindName("PausePanel")).IsVisible, "Beim Makro fehlt die Pause.");
        editor.Place(0.1, 0.1);
        editor.Assign("Key:51"); // eine Stelle ist noch kein Makro
        editor.Place(0.2, 0.2);
        editor.Place(0.3, 0.3);
        editor.Assign("Key:51");
        Check(editor.Bindings[^1] is { Kind: BindingKind.Macro, Steps: [{ X: 0.2, Wait: 300 }, { X: 0.3 }] }, "Das Makro stimmt nicht.");
        editor.Kind = BindingKind.Stick;
        editor.Place(0.2, 0.8);
        editor.Assign("Key:70"); // F ist kein Stick
        editor.Assign("Key:87");
        Wait(200);
        Check(string.Join(" ", editor.Bindings.Select(b => $"{b.Input}/{b.Kind}")) == "Key:49/Swipe Key:50/Rapid Key:51/Macro Stick:Wasd/Stick", "Die neuen Arten der Belegung stimmen nicht.");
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

    private static void CheckHotkeys()
    {
        // Zwei Spiele nebeneinander, dazwischen wird gewechselt.
        const int f7 = 0x76, f8 = 0x77;
        var (one, two) = (new Window { Width = 100, Height = 100 }, new Window { Width = 100, Height = 100 });
        one.Show();
        two.Show();
        Hotkeys first = new(new WindowInteropHelper(one).Handle, f7, f8), second = new(new WindowInteropHelper(two).Handle, f7, f8);
        first.Update(true);
        second.Update(true);
        Check(second.Blocked.Count == 0, "Die Meldung über belegte Tasten kommt zu früh.");
        first.Update(false);
        second.Update(true);
        for (int i = 0; i < 12; i++) first.Update(true);
        Check(first.Blocked.SequenceEqual([f7, f8]), "Nach dem Wechsel hat das zweite Fenster die Tasten nicht bekommen.");
        second.Update(false);
        first.Update(true);
        Check(first.Blocked.Count == 0, "Freie Tasten gelten noch als belegt.");
        first.Update(false);
        one.Close();
        two.Close();
        Console.WriteLine("Tasten bei zwei Fenstern in Ordnung.");
    }

    private static void CheckErrors()
    {
        string path = Path.Combine(Path.GetTempPath(), $"fehler-{Guid.NewGuid():N}.txt");
        var shown = new List<string>();
        var window = new Window { Width = 200, Height = 100 };
        window.Show();
        ErrorGuard.Attach(Application.Current, path, shown.Add);
        for (int i = 1; i <= 3; i++)
        {
            int number = i;
            Application.Current.Dispatcher.BeginInvoke(() => throw new InvalidOperationException($"Probe {number}"));
        }
        Wait(300);
        Check(shown.Count == 1, $"Statt einer Meldung kamen {shown.Count}."); // die übrigen nur ins Protokoll
        Check(ErrorLog.Describe(path) is var text && text.Contains("Probe 2") && text.Contains("Probe 3"), "Der Fehler steht nicht im Protokoll.");
        window.Close();
        File.Delete(path);
        Console.WriteLine("Unerwartete Fehler in Ordnung.");
    }

    private static void CheckTestRound()
    {
        string path = Path.Combine(Path.GetTempPath(), $"testrunde-{Guid.NewGuid():N}.json");
        var window = new TestRoundWindow(path, () => Task.FromResult(""), () => { });
        window.Show();
        Wait(100);
        var cards = ((Panel)window.FindName("Rows")).Children.OfType<Border>().Select(b => (Panel)b.Child).ToList();
        Check(cards.Count == TestRound.Steps.Count, "Es fehlen Schritte der Testrunde.");
        var note = cards[1].Children.OfType<TextBox>().Single();
        Check(!note.IsVisible, "Das Feld für die Notiz erscheint zu früh.");
        ((RadioButton)((Panel)((Border)cards[1].Children[2]).Child).Children[2]).IsChecked = true;
        note.Text = "knackt";
        Wait(50);
        Check(note.IsVisible && TestRound.Load(path).Of("ton") is { Verdict: TestVerdict.Fails, Note: "knackt" }, "Die Antwort wurde nicht gespeichert.");
        window.Close();
        File.Delete(path);
        Console.WriteLine("Testrunde-Fenster in Ordnung.");
    }

    private static void CheckAbout()
    {
        string? opened = null;
        var window = new AboutWindow(link => opened = link);
        window.Show();
        string copyright = ((TextBlock)window.FindName("CopyrightText")).Text;
        Check(copyright == "Copyright © 2026 Thomas Müller", $"Falsches Copyright: {copyright}");
        Check(((TextBlock)window.FindName("VersionText")).Text.Any(char.IsDigit), "Die Version fehlt.");
        Click((Button)window.FindName("SourceButton"));
        Check(opened == "https://github.com/itmkoeln/Andromedock", $"Falsche Adresse: {opened}");
        window.Close();
        // Ohne eigenes Symbol zeigt Windows in der Titelleiste ein leeres Standardbild.
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Andromedock.slnx"))) root = Path.GetDirectoryName(root);
        foreach (string file in Directory.GetFiles(Path.Combine(root!, "src", "Andromedock.App"), "*Window.xaml"))
            Check(File.ReadAllText(file).Contains("Icon=\"Assets/andromedock.ico\""), $"{Path.GetFileName(file)} hat kein Symbol.");
        Console.WriteLine("Über-Fenster in Ordnung.");
    }

    private static void CheckFiles()
    {
        var stored = new List<AndroidFile> { new("/sdcard/Download/Bild.png", 1500, DateTime.Now), new("/sdcard/DCIM/Film.mp4", 25_000_000, DateTime.Now) };
        var sent = new List<string>();
        var window = new FilesWindow(() => Task.FromResult<IReadOnlyList<AndroidFile>>([.. stored]),
            (files, _) => { sent.AddRange(files); stored.Add(new("/sdcard/Download/neu.txt", 1, DateTime.Now)); return Task.CompletedTask; }, (_, _) => throw new PlayException("voll"));
        window.Show();
        Wait(300);
        var list = (ItemsControl)window.FindName("Files");
        Check(list.Items.Count == 2 && Buttons(list).Count() == 2, "Die Dateien aus Android fehlen.");
        Finish(window.SendAsync([Path.GetTempPath()]));
        Check(sent.Count == 0, "Ein ganzer Ordner wurde kopiert.");
        Finish(window.SendAsync([@"C:\neu.txt"]));
        Check(sent.Count == 1 && list.Items.Count == 3, "Nach dem Kopieren zeigt die Liste die neue Datei nicht.");
        window.Close();
        Console.WriteLine("Dateien in Ordnung.");
    }

    private static void CheckKeys()
    {
        var under = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Left = 60, Top = 60, Width = 400, Height = 300, Background = Brushes.White, Topmost = true };
        under.Show();
        var screen = new PixelRect(60, 60, 460, 360);
        var keys = new KeyOverlay();
        keys.Use([new TouchBinding("Key:49", 0.5, 0.5), new TouchBinding("Pad:X", 0.2, 0.5) { Kind = BindingKind.Swipe, ToX = 0.8, ToY = 0.5 }]);
        keys.Update(screen, visible: true);
        Wait(400);
        nint handle = new WindowInteropHelper(keys).Handle;
        Check(EmulatorWindow.BoundsOf(handle) == screen, $"Die Tasten liegen falsch: {EmulatorWindow.BoundsOf(handle)}");
        var names = ((Canvas)keys.Content).Children.OfType<Border>().Select(b => ((TextBlock)b.Child).Text);
        Check(string.Join(" ", names) is "1 X" or "1 □", $"Falsche Beschriftung: {string.Join(" ", names)}");
        Check(WindowFromPoint(260, 210) != handle, "Klicks landen auf den eingeblendeten Tasten statt im Spiel.");
        keys.Update(screen, visible: false);
        Check(!keys.IsVisible, "Die Tasten bleiben stehen, obwohl das Spiel nicht vorn ist.");
        keys.Use([]);
        keys.Update(screen, visible: true);
        Check(!keys.IsVisible, "Ohne Belegung erscheint ein leeres Fenster.");
        keys.Close();
        under.Close();
        Console.WriteLine("Eingeblendete Tasten in Ordnung.");
    }

    private static void CheckExperience()
    {
        string? opened = null;
        var window = new ExperienceWindow(new GameReport("de.spiel.app", "Spiel", GameResult.Good, 34, "AMD", "1.0.0", "", new DateOnly(2026, 12, 24)), "Android 14", link => opened = link);
        window.Show();
        var send = (Button)window.FindName("SendButton");
        Check(!send.IsEnabled, "Eine Meldung ohne Ergebnis lässt sich abschicken.");
        ((RadioButton)window.FindName("BrokenChoice")).IsChecked = true;
        ((TextBox)window.FindName("Note")).Text = "Startet nicht";
        Click(send);
        string sent = Uri.UnescapeDataString(opened ?? "");
        Check(sent.Contains("\"Result\":\"Broken\"") && sent.Contains("Startet nicht") && !window.IsVisible, $"Falsche Meldung: {sent}");
        Console.WriteLine("Erfahrung in Ordnung.");
    }

    private static void CheckRoom()
    {
        LibraryCard Card(int i) => new(new LibraryEntry(new ApkInfo("x.apk", 1, $"de.spiel{i}.app", $"Spiel {i} mit einem ziemlich langen Namen", "1", 1, 24, 34, "a.b", AppOrientation.Landscape, [], new Dictionary<string, int>(), false, null), 34, DateTime.UtcNow), null, "2 Std. 5 Min.");
        var room = new RoomWindow("Mia", opensAtStart: false);
        string? played = null;
        bool? atStart = null;
        int cancelled = 0;
        room.Play += entry => played = entry.App.PackageName;
        room.Cancel += () => cancelled++;
        room.OpensAtStartChanged += on => atStart = on;
        room.Show();
        room.Show([.. Enumerable.Range(0, 12).Select(Card)]);
        Wait(300);
        foreach (var step in new[] { PadButton.Right, PadButton.RB, PadButton.RB, PadButton.RB, PadButton.Left }) room.Step(step);
        Wait(200);
        var games = (ListBox)room.FindName("Games");
        Check(games.SelectedIndex == 10, $"Falsche Auswahl: {games.SelectedIndex}");
        var tile = (FrameworkElement)games.ItemContainerGenerator.ContainerFromIndex(10);
        var place = tile.TransformToAncestor(room).TransformBounds(new Rect(tile.RenderSize));
        Check(place.Left >= 0 && place.Right <= room.ActualWidth, $"Das gewählte Spiel ist nicht zu sehen: {place}, Fenster {room.ActualWidth}");
        room.Step(PadButton.A);
        room.Step(PadButton.Y);
        Check(played == "de.spiel10.app" && atStart == true, "Starten oder Merken wirkt nicht.");
        room.IsBusy = true;
        (played, room.Topmost) = (null, false);
        room.Step(PadButton.A);
        room.Step(PadButton.B);
        Check(played is null && cancelled == 1 && room.IsVisible, "Während des Starts geht etwas anderes als Abbrechen.");
        room.IsBusy = false;
        room.Show([.. Enumerable.Range(5, 6).Select(Card)]);
        Check(((LibraryCard)games.SelectedItem).Entry.App.PackageName == "de.spiel10.app", "Die Auswahl geht beim Auffrischen verloren.");

        var done = new List<string>();
        var menu = new PadMenu("Spiel", new PixelRect(40, 40, 840, 500), [("Foto", () => done.Add("Foto")), ("Ende", () => done.Add("Ende"))]);
        menu.Show();
        foreach (var step in new[] { PadButton.Up, PadButton.Down, PadButton.Down, PadButton.Down, PadButton.A }) menu.Step(step);
        Wait(200);
        Check(string.Join(" ", done) == "Ende" && !menu.IsVisible, "Das Pausenmenü tut das Falsche.");
        room.Step(PadButton.B);
        Wait(100);
        Check(!room.IsVisible, "B schließt das Wohnzimmer nicht.");
        Console.WriteLine("Wohnzimmer in Ordnung.");
    }

    private static void CheckPeople()
    {
        string path = Path.Combine(Directory.CreateTempSubdirectory("andromedock-").FullName, "people.json");
        People.TryUpdate(path, p => p.With(new Person("ab", "Mia", IsChild: true, MinutesPerDay: 60)).With(new Person("cd", "Tom")).WithPin("4711"));
        Person? removed = null;
        bool sure = false;
        var window = new PeopleWindow("", locked: false, p => { removed = p; return Task.CompletedTask; }, path, _ => sure);
        window.Show();
        Wait(300);
        var rows = (ItemsControl)window.FindName("Rows");
        var visible = Buttons(rows).Where(b => b.IsVisible).ToList();
        Check(string.Join(" ", visible.Select(b => b.Content)) == "Aktiv Auswählen Entfernen − + Auswählen Entfernen", $"Falsche Knöpfe: {string.Join(" ", visible.Select(b => b.Content))}");
        Click(visible.First(b => b.Content is "+"));
        Check(People.Load(path).Find("ab").MinutesPerDay == 75, "Die Spielzeit lässt sich nicht ändern.");
        ((TextBox)window.FindName("NameBox")).Text = "Papa";
        Click((Button)window.FindName("AddButton"));
        Check(People.Load(path).All.Length == 3, "Legt trotz Nein ein Profil an.");
        sure = true;
        Click((Button)window.FindName("AddButton"));
        Check(People.Load(path).All.Length == 4 && removed is null, "Anlegen wirkt nicht.");
        window.Close();

        // Ein Kind sieht nur die Auswahl, und zu Erwachsenen kommt es nur mit PIN.
        var locked = new PeopleWindow("ab", locked: true, path: path);
        locked.Show();
        Wait(300);
        Check(!((UIElement)locked.FindName("AddPanel")).IsVisible && !Buttons((ItemsControl)locked.FindName("Rows")).Any(b => b.IsVisible && b.Content is "Entfernen" or "+"), "Ein Kind kann Profile verwalten.");
        string? asked = null;
        locked.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            var pin = Application.Current.Windows.OfType<PinWindow>().Single();
            ((PasswordBox)pin.FindName("Pin")).Password = "1111";
            Click((Button)pin.FindName("OkButton"));
            asked = ((TextBlock)pin.FindName("Problem")).Text;
            pin.Close();
        });
        Click(Buttons((ItemsControl)locked.FindName("Rows")).Last(b => b.IsVisible && b.Content is "Auswählen"));
        Wait(500);
        Check(asked == "Die PIN stimmt nicht." && locked.Chosen is null, $"Ohne PIN zum Erwachsenen gewechselt: {asked}");
        locked.Close();
        Console.WriteLine("Personen in Ordnung.");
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
        var help = new HelpWindow(() => Task.FromResult("fertig"), (_, _) => Task.FromResult(""), (_, _) => Task.FromResult(""), () => reported = true, _ => { }, () => { });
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
        // Ein gescheiterter Versuch darf nichts zurücklassen: Je Fenster erlaubt Windows nur eine Ausgabe, eine vergessene fiele hier auf.
        var target = new Window { Width = 400, Height = 300 };
        target.Show();
        for (int i = 0; i < 2; i++)
        {
            string failure = "";
            try { new Upscaler(1, new WindowInteropHelper(target).Handle, (400, 300), new PixelRect(0, 0, 400, 300)).Dispose(); }
            catch (Exception e) { failure = e.Message; }
            Check(failure.Length > 0, "Ein Fenster, das es nicht gibt, ließ sich abgreifen.");
        }
        new Upscaler(new WindowInteropHelper(game).Handle, new WindowInteropHelper(target).Handle, (400, 300), new PixelRect(0, 0, 400, 300)).Dispose();
        target.Close();
        game.Activate();
        Wait(300);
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

    private static void CheckRecording()
    {
        // Oben rot, unten blau: Ein auf dem Kopf stehendes Video fiele sofort auf.
        var halves = new UniformGrid { Rows = 2 };
        halves.Children.Add(new Border { Background = Brushes.Red });
        halves.Children.Add(new Border { Background = Brushes.Blue });
        var game = new Window { Title = "Spiel", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Width = 640, Height = 360, Left = 0, Top = 0, Content = halves };
        game.Show();
        Wait(300);
        nint handle = new WindowInteropHelper(game).Handle;
        string folder = Directory.CreateTempSubdirectory("andromedock-").FullName, picture = Path.Combine(folder, "bild.png");
        Finish(Screenshot.SaveAsync(handle, picture));
        var decoder = new System.Windows.Media.Imaging.PngBitmapDecoder(new MemoryStream(File.ReadAllBytes(picture)), default, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        Check(decoder.Frames[0] is { PixelWidth: 640, PixelHeight: 360 } && Color(decoder.Frames[0], 0.25) is { R: > 240, B: < 15 } && Color(decoder.Frames[0], 0.75) is { R: < 15, B: > 240 }, "Das Bildschirmfoto stimmt nicht.");

        var recorder = new Recorder(handle) { KeepsReplay = true };
        string video = Path.Combine(folder, "video.mp4"), replay = Path.Combine(folder, "rueckblick.mp4");
        Wait(1500);
        recorder.Start(video);
        Wait(3000);
        Check(recorder.Error is null, $"Aufnahme: {recorder.Error}");
        Finish(recorder.FinishAsync());
        Finish(recorder.SaveReplayAsync(replay));
        Wait(1000);
        Finish(recorder.SaveReplayAsync(Path.Combine(folder, "noch einer.mp4")));
        Console.WriteLine($"Aufnahme: Ton {(recorder.HasSound == true ? "ja" : "nein")}, {recorder.Width}×{recorder.Height}");
        Finish(recorder.DisposeAsync().AsTask());
        foreach (var (file, least, most) in new[] { (video, 2.5, 3.6), (replay, 3.0, 7.0), (Path.Combine(folder, "noch einer.mp4"), 4.0, 15.0) })
        {
            var clip = Get(Windows.Media.Editing.MediaClip.CreateFromFileAsync(Get(Windows.Storage.StorageFile.GetFileFromPathAsync(file).AsTask())).AsTask());
            var film = new Windows.Media.Editing.MediaComposition();
            film.Clips.Add(clip);
            using var thumbnail = Get(film.GetThumbnailAsync(TimeSpan.FromSeconds(1.5), 640, 360, Windows.Media.Editing.VideoFramePrecision.NearestFrame).AsTask());
            var frame = System.Windows.Media.Imaging.BitmapFrame.Create(thumbnail.AsStreamForRead(), default, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            var (top, bottom) = (Color(frame, 0.25), Color(frame, 0.75));
            var properties = clip.GetVideoEncodingProperties();
            Console.WriteLine($"  {Path.GetFileName(file)}: {clip.OriginalDuration.TotalSeconds:0.00} s, {properties.Subtype} {properties.Width}×{properties.Height}, Tonspuren {clip.EmbeddedAudioTracks.Count}, oben {top}, unten {bottom}, {new FileInfo(file).Length / 1024} KB");
            Check(clip.OriginalDuration.TotalSeconds > least && clip.OriginalDuration.TotalSeconds < most, $"Falsche Länge: {clip.OriginalDuration}");
            Check(properties is { Width: 640, Height: 360 } && clip.EmbeddedAudioTracks.Count == 1, "Größe oder Tonspur stimmt nicht.");
            Check(top is { R: > 200, B: < 60 } && bottom is { R: < 60, B: > 200 }, $"Falsche Farben im Video: {top}, {bottom}");
        }
        Check(Directory.GetFiles(folder, "*.unfertig").Length == 0, "Es blieb eine unfertige Datei liegen.");
        game.Close();
        Console.WriteLine("Aufnahme in Ordnung.");

        static (byte R, byte G, byte B) Color(System.Windows.Media.Imaging.BitmapSource image, double y)
        {
            byte[] pixel = new byte[4];
            new System.Windows.Media.Imaging.FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0).CopyPixels(new Int32Rect(image.PixelWidth / 2, (int)(image.PixelHeight * y), 1, 1), pixel, 4, 0);
            return (pixel[2], pixel[1], pixel[0]);
        }
    }

    /// <summary>Wartet, ohne die Oberfläche anzuhalten.</summary>
    private static void Finish(Task task)
    {
        for (int i = 0; i < 1200 && !task.IsCompleted; i++) Wait(50);
        Check(task.IsCompleted, "Dauert zu lange.");
        task.GetAwaiter().GetResult();
    }

    private static TResult Get<TResult>(Task<TResult> task)
    {
        Finish(task);
        return task.Result;
    }

    private static nint WindowFromPoint(int x, int y) => WindowFromPoint((long)(uint)x | (long)y << 32);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint WindowFromPoint(long point);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, uint x, uint y, uint data, nuint extra);

    private static void CheckPlayTime()
    {
        string home = Directory.CreateTempSubdirectory("andromedock-").FullName;
        var (games, today) = (new GameStore(Path.Combine(home, "games")), new DateOnly(2026, 12, 24));
        games.TryUpdate("a.b", g => g.Add(1800, today.AddDays(-1)).Add(3600, today));
        var window = new PlayTimeWindow(games, new LibraryStore(Path.Combine(home, "library")), today);
        window.Show();
        window.UpdateLayout();
        string heading() => ((TextBlock)window.FindName("Heading")).Text;
        Check(heading().EndsWith("1 Std. 30 Min."), $"Falsche Spielzeit: {heading()}");
        Check(((ItemsControl)window.FindName("Days")).Items is [.., DayRow { Height: 50 }, DayRow { Height: 100, Name: "Do" }], "Die Balken stimmen nicht.");
        Check(((ItemsControl)window.FindName("Games")).Items is [PlayedRow { Name: "a.b", Total: "1 Std. 30 Min." }], "Das Spiel fehlt.");
        window.Clear();
        Check(((ItemsControl)window.FindName("Games")).Items.Count == 0 && heading().EndsWith("0 Min."), "Zurücksetzen wirkt nicht.");
        window.Close();
        Directory.Delete(home, true);
        Console.WriteLine("Spielzeit in Ordnung.");
    }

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
        string file = Path.Combine(home, "x.andromedock");
        string status() => ((TextBlock)window.FindName("Status")).Text;
        running = true; // beides geht, während Android läuft
        window.Dispatcher.InvokeAsync(() => window.ExportAsync(backups.List()[0], file));
        Wait(1000);
        Check(File.Exists(file), $"Die Sicherung ließ sich nicht als Datei speichern: {status()}");
        File.WriteAllText(sdk.AvdConfig(AndroidProfile.Android14), "");
        window.Dispatcher.InvokeAsync(() => window.ImportAsync(file));
        Wait(1000);
        Check(backups.List().Count(b => b.Kind == BackupKind.Imported) == 1 && ((ItemsControl)window.FindName("Items")).Items.Count == 2, $"Die Datei ließ sich nicht einlesen: {status()}");
        window.Dispatcher.InvokeAsync(() => window.ImportAsync(sdk.AvdConfig(AndroidProfile.Android14)));
        Wait(500);
        Check(status().Contains("beschädigt"), $"Eine falsche Datei fällt nicht auf: {status()}");
        running = false;
        Check(((UIElement)window.FindName("TakeOverButton")).Visibility == Visibility.Collapsed, "Android 14 bietet eine Übernahme an.");
        window.Close();

        Directory.CreateDirectory(Path.GetDirectoryName(sdk.AvdConfig(AndroidProfile.Android16))!);
        File.WriteAllText(sdk.AvdConfig(AndroidProfile.Android16), "");
        var newer = new DeviceBackup(sdk, AndroidProfile.Android16);
        window = new BackupWindow(() => newer, AndroidProfile.Android16, () => false, () => Task.CompletedTask);
        window.Show();
        Check(window.FindName("TakeOverButton") is Button { IsVisible: true, Content: "Aus Android 14" }, "Die Übernahme aus Android 14 fehlt.");
        window.Dispatcher.InvokeAsync(window.TakeOverAsync);
        Wait(1000);
        Check(newer.HasData && status().StartsWith("Übernommen"), $"Die Übernahme klappt nicht: {status()}");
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
