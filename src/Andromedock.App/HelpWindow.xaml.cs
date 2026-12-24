using System.Reflection;
using System.Windows;
using Andromedock.Core;

namespace Andromedock.App;

/// <summary>Updates und Wege zur Hilfe.</summary>
public partial class HelpWindow : Window
{
    private readonly Func<Task<string>> _check;
    private readonly Func<string, Action<string>, Task<string>> _goBack;
    private readonly Func<string, Action<string>, Task<string>> _move;
    private readonly Action _report;
    private readonly string? _previous;

    /// <param name="check">Sucht nach einem Update und liefert das Ergebnis als Text.</param>
    /// <param name="report">Öffnet das Fenster zum Melden eines Fehlers.</param>
    /// <param name="goBack">Wechselt zur genannten Version, meldet den Fortschritt und liefert, was schiefging.</param>
    public HelpWindow(Func<Task<string>> check, Func<string, Action<string>, Task<string>> goBack, Func<string, Action<string>, Task<string>> move, Action report)
    {
        InitializeComponent();
        (_check, _goBack, _move, _report) = (check, goBack, move, report);
        Loaded += async (_, _) => await ShowPlaceAsync();
        _previous = AppSettings.Load(AppSettings.DefaultPath).PreviousVersion;
        Copyright.Text = typeof(HelpWindow).Assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright;
        BackButton.Content = F($"Zurück zu {_previous}");
        BackButton.Visibility = _previous is null ? Visibility.Collapsed : Visibility.Visible;
        Heading.Text = $"Andromedock {Updater.CurrentVersion}";
        (Updater.IsPreviewWanted ? PreviewChannel : StableChannel).IsChecked = true;
        DiscordButton.Visibility = HelpLinks.Discord is null ? Visibility.Collapsed : Visibility.Visible;
        MailButton.Visibility = HelpLinks.Mail is null ? Visibility.Collapsed : Visibility.Visible;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
    }

    private void OnChannelChecked(object sender, RoutedEventArgs e)
    {
        bool preview = ReferenceEquals(sender, PreviewChannel);
        ChannelText.Text = preview
            ? T("Neue Funktionen sofort, noch kaum getestet. Zurück auf Stabil wechselst du jederzeit, die Version bleibt dann, bis Stabil sie eingeholt hat.")
            : T("Nur Versionen, die mit echten Spielen getestet sind.");
        if (preview == Updater.IsPreviewWanted) return;
        AppSettings.TryUpdate(AppSettings.DefaultPath, s => s with { UpdateChannel = preview ? UpdateChannel.Preview : UpdateChannel.Stable });
        CheckText.Text = "";
    }

    private async void OnCheckClick(object sender, RoutedEventArgs e)
    {
        CheckButton.IsEnabled = false;
        CheckText.Text = T("Einen Moment…");
        CheckText.Text = await _check();
        CheckButton.IsEnabled = true;
    }

    private async void OnBackClick(object sender, RoutedEventArgs e)
    {
        if (_previous is null || MessageBox.Show(this, F($"Zurück zu Andromedock {_previous}?\n\nDeine Spielstände werden vorher gesichert. Melde das Problem danach bitte, damit es behoben wird."),
                "Andromedock", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        IsEnabled = false;
        CheckText.Text = await _goBack(_previous, text => CheckText.Text = text);
        IsEnabled = true;
    }

    private async Task ShowPlaceAsync()
    {
        var move = Core.Play.AndroidMove.Default;
        try
        {
            var (place, bytes) = await Task.Run(() => (move.Place, move.Bytes));
            PlaceText.Text = bytes == 0 ? T("Android ist noch nicht eingerichtet.") : F($"Emulator, Android und Sicherungen liegen in {place} und belegen {bytes / 1e9:0.0} GB.");
            MoveButton.IsEnabled = bytes > 0;
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { PlaceText.Text = e.Message; }
    }

    private async void OnMoveClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = T("Ordner auf dem anderen Laufwerk wählen") };
        if (dialog.ShowDialog(this) != true) return;
        if (MessageBox.Show(this, T("Das Verschieben ist eine Testfunktion und mit echten Spielen noch kaum erprobt.\n\nVorhandene Sicherungen ziehen mit um. Lege deshalb vorher unter „Sicherungen“ eine an einem anderen Ort an, etwa auf einer externen Festplatte.\n\nJetzt verschieben?"),
                "Andromedock", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        IsEnabled = false;
        string result = await _move(dialog.FolderName, text => PlaceText.Text = text);
        IsEnabled = true;
        await ShowPlaceAsync();
        PlaceText.Text = result + "\n" + PlaceText.Text;
    }

    private void OnAboutClick(object sender, RoutedEventArgs e) => new AboutWindow { Owner = this }.ShowDialog();

    private void OnLicensesClick(object sender, RoutedEventArgs e) => ReportWindow.OpenLink(System.IO.Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.txt"));

    private void OnReportClick(object sender, RoutedEventArgs e)
    {
        Close();
        _report();
    }

    private void OnDiscordClick(object sender, RoutedEventArgs e) => ReportWindow.OpenLink(HelpLinks.Discord!);
    private void OnMailClick(object sender, RoutedEventArgs e) => ReportWindow.OpenLink($"mailto:{HelpLinks.Mail}?subject=Andromedock");
    private void OnNewsClick(object sender, RoutedEventArgs e) => ReportWindow.OpenLink($"{ProblemReport.Repository}/releases");
}
