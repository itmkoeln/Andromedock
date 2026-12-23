using System.Text.Json;

namespace Andromedock.Core;

/// <summary>
/// Warnung an alle Nutzer, etwa vor einer fehlerhaften Version. Sie steht als hinweis.json im öffentlichen Release-Repo
/// und wird nur gelesen. Andromedock schickt dabei nichts mit.
/// </summary>
/// <param name="Id">Einmal bestätigt, erscheint ein Hinweis mit dieser Kennung nicht wieder. Ohne Leerzeichen.</param>
/// <param name="From">Erste betroffene Version, null = alle.</param>
/// <param name="To">Letzte betroffene Version, null = alle.</param>
/// <param name="Link">Darf nur zu diesem Projekt führen.</param>
public sealed record Notice(string Id, string? From, string? To, string De, string En, string? Link)
{
    public const string Address = "https://raw.githubusercontent.com/itmkoeln/Andromedock-Releases/main/hinweis.json";
    public const int MaxBytes = 64 * 1024;
    private const int MaxText = 600;
    private static readonly string[] Trusted = ["https://github.com/itmkoeln/", "https://itm.ovh/"];
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public string Text => IsEnglish ? En : De;

    /// <returns>Der erste Hinweis, der diese Version betrifft und noch nicht bestätigt ist.</returns>
    public static Notice? Select(string json, string version, IReadOnlyCollection<string> dismissed)
    {
        List<Notice?>? notices;
        try { notices = JsonSerializer.Deserialize<List<Notice?>>(json, Json); }
        catch (JsonException) { return null; }
        var current = Number(version);
        return notices?.OfType<Notice>().Where(n => n is { Id.Length: > 0, De.Length: > 0 and <= MaxText, En.Length: > 0 and <= MaxText })
            .Select(n => n.Link is { } link && !Trusted.Any(t => link.StartsWith(t, StringComparison.Ordinal)) ? n with { Link = null } : n)
            .FirstOrDefault(n => !dismissed.Contains(n.Id) && (n.From is null || Number(n.From) <= current) && (n.To is null || current <= Number(n.To)));
    }

    /// <summary>Eine Vorschau zählt wie die Version, zu der sie gehört.</summary>
    private static Version Number(string text) => Version.TryParse(text.Split('-', '+')[0], out var version) ? version : new Version(0, 0);
}
