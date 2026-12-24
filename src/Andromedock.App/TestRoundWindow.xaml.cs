using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Andromedock.Core;

namespace Andromedock.App;

/// <summary>Führt mit einem echten Spiel durch alles, was sich nicht von selbst testen lässt. Die Antworten stehen in jedem Bericht.</summary>
public partial class TestRoundWindow : Window
{
    private readonly string _path;
    private readonly Func<Task<string>> _report;
    private readonly Action _send;

    /// <param name="report">Baut den ganzen Bericht samt Testrunde.</param>
    /// <param name="send">Öffnet das Fenster zum Melden.</param>
    public TestRoundWindow(string path, Func<Task<string>> report, Action send)
    {
        InitializeComponent();
        (_path, _report, _send) = (path, report, send);
        var round = TestRound.Load(path);
        foreach (var step in TestRound.Steps) Rows.Children.Add(RowFor(step, round.Of(step.Id)));
        ShowProgress();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
    }

    private Border RowFor(TestStep step, TestResult result)
    {
        var title = new TextBlock { Text = step.Title, FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        var how = new TextBlock { Text = step.HowTo, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 12) };
        how.SetResourceReference(TextBlock.ForegroundProperty, "Muted");

        var note = new TextBox { Text = result.Note, MaxLength = TestRound.MaxNote, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 10, 0, 0) };
        AutomationProperties.SetName(note, F($"Was ging schief: {step.Title}"));
        foreach (var (property, brush) in new[] { (BackgroundProperty, "Page"), (ForegroundProperty, "Ink"), (BorderBrushProperty, "Line"), (System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, "Ink") })
            note.SetResourceReference(property, brush);
        note.TextChanged += (_, _) => Save(step, r => r with { Note = note.Text });
        ShowNote(result.Verdict);

        var choices = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (verdict, text) in new[] { (TestVerdict.Open, T("Offen")), (TestVerdict.Works, T("Geht")), (TestVerdict.Fails, T("Geht nicht")) })
        {
            var choice = new RadioButton { Content = text, GroupName = step.Id, IsChecked = result.Verdict == verdict };
            choice.SetResourceReference(StyleProperty, "TextSegment");
            AutomationProperties.SetAutomationId(choice, $"{step.Id}-{verdict}");
            choice.Checked += (_, _) =>
            {
                Save(step, r => r with { Verdict = verdict, Version = Updater.CurrentVersion });
                ShowNote(verdict);
                ShowProgress();
            };
            choices.Children.Add(choice);
        }
        var frame = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Left, Child = choices };
        frame.SetResourceReference(Border.BackgroundProperty, "Raised");

        var card = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(20, 16, 20, 16), Margin = new Thickness(0, 0, 0, 10) };
        card.Child = new StackPanel { Children = { title, how, frame, note } };
        card.SetResourceReference(Border.BackgroundProperty, "Surface");
        return card;

        void ShowNote(TestVerdict verdict) => note.Visibility = verdict == TestVerdict.Fails || note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Save(TestStep step, Func<TestResult, TestResult> change)
    {
        if (!TestRound.TryUpdate(_path, step.Id, change)) ProgressText.Text = T("Die Antwort ließ sich nicht speichern.");
    }

    private void ShowProgress()
    {
        int done = TestRound.Load(_path).Done;
        ProgressText.Text = F($"{done} von {TestRound.Steps.Count} getestet");
        (Progress.Maximum, Progress.Value) = (TestRound.Steps.Count, done);
    }

    private async void OnCopyClick(object sender, RoutedEventArgs e)
    {
        CopyButton.IsEnabled = false;
        string report = await _report();
        try
        {
            Clipboard.SetText(report);
            CopyButton.Content = T("Bericht kopiert");
        }
        catch (ExternalException) { CopyButton.Content = T("Zwischenablage belegt, nochmal klicken"); }
        CopyButton.IsEnabled = true;
    }

    private void OnSendClick(object sender, RoutedEventArgs e) => _send();
}
