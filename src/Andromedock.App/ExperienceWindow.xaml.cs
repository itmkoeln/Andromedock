using System.Windows;
using System.Windows.Controls;
using Andromedock.Core;

namespace Andromedock.App;

/// <summary>Meldet, wie ein Spiel läuft. Abgeschickt wird erst bei GitHub.</summary>
public partial class ExperienceWindow : Window
{
    private readonly GameReport _report;
    private readonly Action<string> _open;
    private GameResult _result;

    /// <param name="report">Vorausgefüllt bis auf Ergebnis und Bemerkung.</param>
    public ExperienceWindow(GameReport report, string android, Action<string>? open = null)
    {
        InitializeComponent();
        (_report, _open) = (report, open ?? ReportWindow.OpenLink);
        Heading.Text = F($"Wie läuft {report.Game} mit {android}?");
        string graphics = report.Graphics.Length > 0 ? report.Graphics : T("unbekannt");
        Contents.Text = F($"Mitgeschickt werden das Spiel, {android}, der Hersteller deiner Grafikkarte ({graphics}) und deine Version von Andromedock. Die Meldung ist öffentlich und steht unter deinem Namen bei GitHub.");
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
    }

    private void OnChecked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } && Enum.TryParse(tag, out _result)) SendButton.IsEnabled = true;
    }

    private void OnSendClick(object sender, RoutedEventArgs e)
    {
        _open((_report with { Result = _result, Note = Note.Text }).SubmissionLink());
        Close();
    }
}
