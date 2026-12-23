using System.Globalization;
using Andromedock.Core.Apk;

namespace Andromedock.Core.Runtime;

public sealed record ProfileRow(string Name, string Role, CompatibilityLevel Level, string Status, string Notes, bool IsRecommended);

/// <summary>Fertige Texte für die Oberfläche. Liegt im Kern, damit sie ohne Windows testbar sind.</summary>
public sealed record AppSummary(string Initial, string Title, string Package, IReadOnlyList<string> Details, string Verdict, IReadOnlyList<ProfileRow> Profiles)
{
    public static AppSummary From(ApkInfo app, double? hostRamGb)
    {
        var reports = CompatibilityAdvisor.Evaluate(app, hostRamGb);
        var best = CompatibilityAdvisor.Recommend(reports);

        string[] details =
        [
            app.VersionName.Length > 0 ? $"Version {app.VersionName}" : "",
            string.Create(Culture, $"{app.SizeBytes / 1048576.0:0.#} MB"),
            app.Orientation switch { AppOrientation.Portrait => T("Hochformat"), AppOrientation.Landscape => T("Querformat"), _ => "" },
            app.Abis.Count == 0 ? T("ohne nativen Code") : string.Join(", ", app.Abis),
        ];

        return new AppSummary(
            StringInfo.GetNextTextElement(app.Label).ToUpper(Culture), app.Label, app.PackageName,
            [.. details.Where(d => d.Length > 0)],
            best switch
            {
                null => T("Diese App läuft mit keiner der angebotenen Android-Versionen."),
                { Level: CompatibilityLevel.Risky } => F($"Am ehesten mit {best.Profile.Name}, Probleme sind aber möglich."),
                _ => F($"Empfohlen: {best.Profile.Name}"),
            },
            [.. reports.Select(r => new ProfileRow(r.Profile.Name, T(r.Profile.Role), r.Level,
                r.Level switch
                {
                    CompatibilityLevel.Good => T("Keine Hindernisse gefunden"),
                    CompatibilityLevel.Risky => T("Mit Risiko"),
                    _ => T("Nicht möglich"),
                },
                string.Join(" ", r.Notes), ReferenceEquals(r, best)))]);
    }
}
