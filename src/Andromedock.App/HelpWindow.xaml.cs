using System.Reflection;
using System.Windows;
using Andromedock.Core;

namespace Andromedock.App;

/// <summary>Updates und Wege zur Hilfe.</summary>
public partial class HelpWindow : Window
{
    private readonly Func<Task<string>> _check;
    private readonly Func<string, Action<string>, Task<string>> _goBack;
    private readonly Action _report;
    private readonly string? _previous;

    /// <param name="check">Sucht nach einem Update und liefert das Ergebnis als Text.</param>
    /// <param name="report">Öffnet das Fenster zum Melden eines Fehlers.</param>
    /// <param name="goBack">Wechselt zur genannten Version, meldet den Fortschritt und liefert, was schiefging.</param>
    public HelpWindow(Func<Task<string>> check, Func<string, Action<string>, Task<string>> goBack, Action report)
    {
        InitializeComponent();
        (_check, _goBack, _report) = (check, goBack, report);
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
