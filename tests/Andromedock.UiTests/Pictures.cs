using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Andromedock.App;
using Andromedock.Core;
using Andromedock.Core.Apk;
using Andromedock.Core.Play;

/// <summary>Bilder der echten Oberfläche für die Webseite. Die Spiele darin sind erfunden. Schreibt in das Profil des angemeldeten Nutzers, deshalb nur auf GitHub.</summary>
internal static class Pictures
{
    private const double Scale = 2;

    private static readonly (string File, string German, string English, bool Landscape, double Hours)[] Games =
    [
        ("krake", "Kleiner Krake", "Little Octopus", false, 6.4), ("nacht", "Nachtfahrt", "Night Drive", true, 12.2), ("turm", "Turmwacht", "Tower Watch", true, 31.8),
        ("garten", "Moosgarten", "Moss Garden", false, 3.1), ("post", "Sternenpost", "Star Mail", true, 0.7), ("bahn", "Bummelbahn", "Slow Train", true, 8.5),
    ];

    public static int Create(string folder, Action<int> wait)
    {
        if (Environment.GetEnvironmentVariable("CI") is null)
        {
            Console.WriteLine("Überschreibt die Bibliothek und läuft deshalb nur auf GitHub.");
            return 1;
        }
        Directory.CreateDirectory(folder);
        AppSettings.TryUpdate(AppSettings.DefaultPath, s => s with { GuideDone = true });
        foreach (var (language, code) in new[] { (LanguageChoice.German, "de"), (LanguageChoice.English, "en") })
        {
            Texts.Use(language);
            foreach (string theme in new[] { "Dark", "Light" })
            {
                Application.Current.Resources.MergedDictionaries[0] = new ResourceDictionary { Source = new Uri($"pack://application:,,,/Andromedock;component/Themes/{theme}.xaml") };
                Create(folder, $"{code}-{theme.ToLowerInvariant()}", language == LanguageChoice.English, wait);
            }
        }
        return 0;
    }

    private static void Create(string folder, string suffix, bool english, Action<int> wait)
    {
        var played = DateTime.UtcNow;
        foreach (var game in Games)
        {
            var app = new ApkInfo("spiel.apk", 184_000_000, $"com.example.{game.File}", english ? game.English : game.German, "1.4.2", 142, 26, 35, "a.b",
                game.Landscape ? AppOrientation.Landscape : AppOrientation.Portrait, ["arm64-v8a", "x86_64"], new Dictionary<string, int>(), true,
                File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Bilder", game.File + ".png")));
            LibraryStore.Default.TrySave(new LibraryEntry(app, 34, played));
            played = played.AddHours(-5);
            GameStore.Default.TryUpdate(app.PackageName, g => g with { PlayedSeconds = game.Hours * 3600 });
        }

        var window = new MainWindow { Width = 960, Height = 700 };
        window.Show();
        wait(600);
        Save("bibliothek", window);
        var gear = Descendants(window).OfType<Button>().First(b => b.Name == "SettingsButton" && b.IsVisible);
        gear.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        wait(900);
        Save("spiel", window);
        ((Button)window.FindName("MoreButton")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        wait(300);
        Save("spiel-mehr", window);

        var help = new HelpWindow(() => Task.FromResult(""), (_, _) => Task.FromResult(""), (_, _) => Task.FromResult(""), () => { }, _ => { }, () => { });
        help.Show();
        wait(600);
        Save("einstellungen", help);
        help.Close();

        string answers = Path.Combine(Path.GetTempPath(), "testrunde-bild.json");
        File.Delete(answers);
        foreach (string id in new[] { "spielstand", "ton" }) TestRound.TryUpdate(answers, id, r => r with { Verdict = TestVerdict.Works });
        var test = new TestRoundWindow(answers, () => Task.FromResult(""), () => { });
        test.Show();
        wait(400);
        Save("testrunde", test);
        test.Close();

        var room = new RoomWindow("", opensAtStart: false);
        room.Show();
        room.WindowState = WindowState.Normal;
        (room.Width, room.Height) = (1280, 720);
        room.Show([.. LibraryStore.Default.Load().Select(e => new LibraryCard(e, Decode(e.App.Icon!), GameStore.Default.Load(e.App.PackageName).Played))]);
        room.Step(PadButton.Right);
        wait(500);
        Save("wohnzimmer", room);
        room.Close();
        window.Close();

        void Save(string name, Window shown)
        {
            var content = (FrameworkElement)shown.Content;
            var size = new Size(content.ActualWidth + content.Margin.Left + content.Margin.Right, content.ActualHeight + content.Margin.Top + content.Margin.Bottom);
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen())
            {
                drawing.DrawRectangle(shown.Background, null, new Rect(size));
                drawing.DrawRectangle(new VisualBrush(content) { Stretch = Stretch.None, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Center }, null,
                    new Rect(content.Margin.Left, content.Margin.Top, content.ActualWidth, content.ActualHeight));
            }
            var bitmap = new RenderTargetBitmap((int)(size.Width * Scale), (int)(size.Height * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } };
            using var file = File.Create(Path.Combine(folder, $"{name}-{suffix}.png"));
            encoder.Save(file);
            Console.WriteLine($"{name}-{suffix}: {bitmap.PixelWidth} × {bitmap.PixelHeight}");
        }
    }

    private static BitmapImage Decode(byte[] data)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(data);
        image.EndInit();
        return image;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var inner in Descendants(child)) yield return inner;
        }
    }
}
