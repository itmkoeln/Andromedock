namespace Andromedock.Core;

/// <param name="Name">Aus der Bibliothek, sonst der Paketname.</param>
/// <param name="Week">Sekunden in den letzten sieben Tagen.</param>
public sealed record PlayedGame(string Package, string Name, double Total, double Week);

/// <summary>Spielzeit über alle Spiele einer Person. Sie bleibt auf diesem PC.</summary>
/// <param name="Days">Sekunden der letzten sieben Tage, heute zuletzt.</param>
/// <param name="Games">Zuletzt viel Gespieltes zuerst.</param>
public sealed record PlayTime(IReadOnlyList<(DateOnly Day, double Seconds)> Days, IReadOnlyList<PlayedGame> Games)
{
    private const int Shown = 7;

    public double Week => Days.Sum(d => d.Seconds);

    public static PlayTime Load(GameStore games, LibraryStore library, DateOnly today)
    {
        var all = games.LoadAll();
        DateOnly[] days = [.. Enumerable.Range(0, Shown).Select(i => today.AddDays(i - Shown + 1))];
        return new PlayTime([.. days.Select(d => (d, all.Sum(g => g.Data.SecondsOn(d))))],
            [.. all.Select(g => new PlayedGame(g.Package, library.Find(g.Package)?.App.Label ?? g.Package, g.Data.PlayedSeconds, days.Sum(g.Data.SecondsOn)))
                .Where(g => g.Total >= 60).OrderByDescending(g => g.Week).ThenByDescending(g => g.Total).ThenBy(g => g.Name, StringComparer.CurrentCulture)]);
    }
}
