namespace Andromedock.Core;

/// <summary>Adresse, die bei GitHub eine ausgefüllte, aber noch nicht abgeschickte Meldung öffnet.</summary>
public static class ProblemReport
{
    public const string Repository = "https://github.com/itmkoeln/Andromedock-Releases";
    private const int MaxLength = 7000; // darüber lehnen GitHub und manche Browser die Adresse ab

    /// <summary>Kürzt den Bericht am Ende, bis die Adresse passt. Der volle Text liegt dann in der Zwischenablage.</summary>
    public static string LinkFor(string description, string report)
    {
        string title = description.Split('\n')[0].Trim();
        if (title.Length > 80) title = title[..79] + "…";
        var lines = report.ReplaceLineEndings("\n").Split('\n').ToList();
        bool cut = false;
        while (true)
        {
            string body = Body(description, string.Join('\n', lines) + (cut ? "\n" + T("[gekürzt, der vollständige Bericht liegt in deiner Zwischenablage]") : ""));
            string link = $"{Repository}/issues/new?title={Uri.EscapeDataString(title)}&body={Uri.EscapeDataString(body)}";
            if (link.Length <= MaxLength || lines.Count == 0) return link;
            lines.RemoveAt(lines.Count - 1);
            cut = true;
        }
    }

    /// <summary>Der Bericht steht in einem Codeblock, damit GitHub nichts daran umformatiert oder jemanden darin erwähnt.</summary>
    public static string Body(string description, string report) => $"{description.Trim()}\n\n```\n{report.Replace("```", "'''").Trim()}\n```\n";

    /// <summary>Entfernt, was den Nutzer verrät: Benutzername und Name des PCs.</summary>
    public static string Anonymize(string report, string user, string computer)
    {
        foreach (var (name, replacement) in new[] { (user, "<Benutzer>"), (computer, "<PC>") })
            if (name.Length > 2) report = report.Replace(name, replacement, StringComparison.OrdinalIgnoreCase);
        return report;
    }

    /// <summary>"Kopfhörer (AirPods Pro von Thomas)" wird zu "Kopfhörer". In Klammern steht oft ein Name.</summary>
    public static string DeviceKind(string name) => name.IndexOf(" (", StringComparison.Ordinal) is > 0 and var at ? name[..at] : name;
}
