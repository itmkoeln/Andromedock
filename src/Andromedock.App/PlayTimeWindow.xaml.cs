using System.Windows;
using Andromedock.Core;

namespace Andromedock.App;

public sealed record DayRow(string Name, double Height, string Description);

public sealed record PlayedRow(string Name, string Total, string Week);

/// <summary>Was in den letzten sieben Tagen und insgesamt gespielt wurde.</summary>
public partial class PlayTimeWindow : Window
{
    private const double BarHeight = 100;
    private readonly GameStore _games;
    private readonly LibraryStore _library;
    private readonly DateOnly _today;

    public PlayTimeWindow(GameStore games, LibraryStore library, DateOnly today)
    {
        InitializeComponent();
        (_games, _library, _today) = (games, library, today);
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        ShowTimes();
    }

    private void ShowTimes()
    {
        var time = PlayTime.Load(_games, _library, _today);
        Heading.Text = F($"In den letzten sieben Tagen: {Describe(time.Week)}");
        double most = Math.Max(1, time.Days.Max(d => d.Seconds));
        Days.ItemsSource = time.Days.Select(d => new DayRow(d.Day.ToString("ddd", Core.Texts.Culture), d.Seconds / most * BarHeight,
            $"{d.Day.ToString("D", Core.Texts.Culture)}: {Describe(d.Seconds)}")).ToList();
        Games.ItemsSource = time.Games.Select(g => new PlayedRow(g.Name, Describe(g.Total),
            g.Week > 0 ? F($"davon {Describe(g.Week)} in den letzten sieben Tagen") : "")).ToList();
        Empty.Visibility = time.Games.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.IsEnabled = time.Games.Count > 0;
    }

    private static string Describe(double seconds) => GameData.Describe(seconds) is { Length: > 0 } text ? text : seconds > 0 ? T("unter 1 Min.") : F($"{0} Min.");

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, T("Die Spielzeit aller Spiele auf null setzen? Das lässt sich nicht rückgängig machen."), "Andromedock",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes) Clear();
    }

    internal void Clear()
    {
        foreach (var (package, _) in _games.LoadAll()) _games.TryUpdate(package, g => g.WithoutTime());
        ShowTimes();
    }
}
