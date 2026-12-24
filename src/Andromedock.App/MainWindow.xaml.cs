using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Andromedock.Core;
using Andromedock.Core.Apk;
using Andromedock.Core.Play;
using Andromedock.Core.Runtime;

namespace Andromedock.App;

public partial class MainWindow : Window
{
    private int _request;

    public MainWindow()
    {
        InitializeComponent();
        InitializePlay();
        InitializePeople();
        Closed += (_, _) => _room?.Close();
        RefreshShortcuts();
        ShowHome();
        ApplyLock();
        if (!AndroidMove.Default.IsReachable) SetStatus(MissingDrive);
        (IsEnglish ? EnglishLanguage : GermanLanguage).IsChecked = true;
        (ThemeManager.Choice switch
        {
            ThemeChoice.Light => LightTheme,
            ThemeChoice.Dark => DarkTheme,
            _ => SystemTheme,
        }).IsChecked = true;
    }

    private void OnLanguageChecked(object sender, RoutedEventArgs e)
    {
        var choice = ReferenceEquals(sender, EnglishLanguage) ? LanguageChoice.English : LanguageChoice.German;
        if (choice == LanguageChoice.English == IsEnglish) return;
        AppSettings.TryUpdate(AppSettings.DefaultPath, s => s with { Language = choice });
        if (_session.IsRunning || _starting is not null)
        {
            Use(choice); // nur für den Hinweis
            SetStatus(T("Die Sprache wechselt, sobald du Android beendest und Andromedock neu startest."));
            return;
        }
        SingleInstance.Release();
        System.Diagnostics.Process.Start(Environment.ProcessPath!, App.ChosenOption).Dispose();
        Application.Current.Shutdown();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ThemeManager.ApplyTitleBar(this);
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)!.AddHook(OnWindowMessage);
    }

    public async Task OpenAsync(string path)
    {
        if (IsMapping(path))
        {
            OpenMapping(path);
            return;
        }
        if (IsLocked)
        {
            SetStatus(T("Neue Spiele fügen die Eltern hinzu."));
            return;
        }
        int request = ++_request;
        ShowStart(T("Einen Moment…"), T("Die App wird gelesen."), canOpen: false);
        try
        {
            var app = await Task.Run(() => ApkReader.Read(path));
            if (request != _request) return; // inzwischen wurde eine andere Datei geöffnet
            ShowDetails(app, CompatibilityAdvisor.Recommend(CompatibilityAdvisor.Evaluate(app, HardwareInfo.RamGb))?.Profile);
            _installed = false;
        }
        catch (Exception e) when (e is ApkFormatException or IOException or UnauthorizedAccessException)
        {
            if (request == _request) ShowStart(T("Das hat nicht geklappt"), e.Message, canOpen: true);
        }
    }

    private void ShowDetails(ApkInfo app, AndroidProfile? profile)
    {
        DataContext = AppSummary.From(app, HardwareInfo.RamGb);
        ShowPlayFor(app, profile);
        ShowLibraryButtons();
        IconImage.Source = Decode(app.Icon);
        IconLetter.Visibility = IconImage.Source is null ? Visibility.Visible : Visibility.Hidden;
        ShowApp();
    }

    private void ShowStart(string title, string text, bool canOpen)
    {
        StartTitle.Text = title;
        StartText.Text = text;
        StartButton.Visibility = canOpen ? Visibility.Visible : Visibility.Hidden;
        ShowOnly(StartView);
    }

    private void ShowApp()
    {
        ShowOnly(AppView);
        AppView.ScrollToTop();
        if (SystemParameters.ClientAreaAnimation) // respektiert "Animationseffekte" in Windows
            AppView.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
    }

    private void OnThemeChecked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } && Enum.TryParse(tag, out ThemeChoice choice)) ThemeManager.Choose(choice);
    }

    private async void OnOpenClick(object sender, RoutedEventArgs e) => await ChooseFileAsync();

    private async void OnShortcut(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.O || Keyboard.Modifiers != ModifierKeys.Control) return;
        e.Handled = true;
        await ChooseFileAsync();
    }

    private async Task ChooseFileAsync()
    {
        if (IsLocked) return;
        var dialog = new OpenFileDialog
        {
            Title = T("Android-App öffnen"),
            Filter = "Android-Apps|" + string.Join(';', ApkReader.SupportedExtensions.Select(x => "*" + x)) + $"|{T("Belegung für Andromedock")}|*{SharedControls.Extension}",
        };
        if (dialog.ShowDialog(this) == true) await OpenAsync(dialog.FileName);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        bool accepted = DroppedApp(e) is not null || CanSend(e);
        e.Effects = accepted ? DragDropEffects.Copy : DragDropEffects.None;
        DropFrame.Visibility = accepted ? Visibility.Visible : Visibility.Collapsed;
        e.Handled = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e) => DropFrame.Visibility = Visibility.Collapsed;

    private async void OnDrop(object sender, DragEventArgs e)
    {
        DropFrame.Visibility = Visibility.Collapsed;
        if (DroppedApp(e) is { } path) await OpenAsync(path);
        else if (CanSend(e)) OpenFiles((string[])e.Data.GetData(DataFormats.FileDrop));
    }

    /// <summary>Alles, was keine App und keine Belegung ist, geht als Datei nach Android.</summary>
    private bool CanSend(DragEventArgs e) => !IsLocked && _session.IsRunning && _starting is null && e.Data.GetDataPresent(DataFormats.FileDrop);

    private static string? DroppedApp(DragEventArgs e) => (e.Data.GetData(DataFormats.FileDrop) as string[])?
        .FirstOrDefault(f => IsMapping(f) || ApkReader.SupportedExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase));

    private static bool IsMapping(string path) => Path.GetExtension(path).Equals(SharedControls.Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>Ohne passenden Codec (etwa WebP auf älteren Systemen) bleibt der Anfangsbuchstabe stehen.</summary>
    private static BitmapImage? Decode(byte[]? data)
    {
        if (data is null) return null;
        try
        {
            using var stream = new MemoryStream(data);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 144;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is NotSupportedException or IOException or ArgumentException
            or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }
}
