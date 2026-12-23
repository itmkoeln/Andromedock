using System.Windows;
using Andromedock.Core;

namespace Andromedock.App;

/// <summary>Updates und Wege zur Hilfe.</summary>
public partial class HelpWindow : Window
{
    private readonly Func<Task<string>> _check;
    private readonly Action _report;

    /// <param name="check">Sucht nach einem Update und liefert das Ergebnis als Text.</param>
    /// <param name="report">Öffnet das Fenster zum Melden eines Fehlers.</param>
    public HelpWindow(Func<Task<string>> check, Action report)
    {
        InitializeComponent();
        (_check, _report) = (check, report);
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

    private void OnReportClick(object sender, RoutedEventArgs e)
    {
        Close();
        _report();
    }

    private void OnDiscordClick(object sender, RoutedEventArgs e) => ReportWindow.OpenLink(HelpLinks.Discord!);
    private void OnMailClick(object sender, RoutedEventArgs e) => ReportWindow.OpenLink($"mailto:{HelpLinks.Mail}?subject=Andromedock");
    private void OnNewsClick(object sender, RoutedEventArgs e) => ReportWindow.OpenLink($"{ProblemReport.Repository}/releases");
}
