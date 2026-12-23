using Andromedock.Core.Apk;

namespace Andromedock.Core.Runtime;

public enum CompatibilityLevel { Good, Risky, Blocked }

public sealed record CompatibilityReport(AndroidProfile Profile, CompatibilityLevel Level, IReadOnlyList<string> Notes);

/// <summary>Schätzt vor der Installation ein, unter welcher Android-Version eine App läuft.</summary>
public static class CompatibilityAdvisor
{
    public static IReadOnlyList<CompatibilityReport> Evaluate(ApkInfo app, double? hostRamGb = null)
        => [.. AndroidProfile.All.Select(profile => Evaluate(app, profile, hostRamGb))];

    /// <summary>Bestes Profil; bei Gleichstand entscheidet die Reihenfolge in <see cref="AndroidProfile.All"/>.</summary>
    public static CompatibilityReport? Recommend(IEnumerable<CompatibilityReport> reports)
        => reports.Where(r => r.Level != CompatibilityLevel.Blocked).MinBy(r => r.Level);

    private static CompatibilityReport Evaluate(ApkInfo app, AndroidProfile profile, double? hostRamGb)
    {
        var level = CompatibilityLevel.Good;
        var notes = new List<string>();

        if (app.MinSdk > profile.ApiLevel)
            Note(CompatibilityLevel.Blocked, F($"Die App verlangt mindestens API {app.MinSdk}."));
        if (app.TargetSdk < profile.MinTargetSdk)
            Note(CompatibilityLevel.Blocked, F($"Die App ist zu alt: {profile.Name} lehnt Apps unter Ziel-API {profile.MinTargetSdk} ab."));

        bool x64 = app.Abis.Contains("x86_64"), arm64 = app.Abis.Contains("arm64-v8a");
        bool x86 = app.Abis.Contains("x86"), arm32 = app.Abis.Contains("armeabi-v7a") || app.Abis.Contains("armeabi");
        if (app.Abis.Count > 0 && !x64 && !arm64)
        {
            if (!profile.Runs32BitCode) Note(CompatibilityLevel.Blocked, F($"Die App enthält nur 32-Bit-Code, {profile.Name} führt nur 64 Bit aus."));
            else if (x86) Note(CompatibilityLevel.Good, T("Alte 32-Bit-App, läuft direkt."));
            else if (arm32) Note(CompatibilityLevel.Good, T("Alte 32-Bit-ARM-App, läuft über die ARM-Übersetzung."));
            else Note(CompatibilityLevel.Blocked, T("Die App ist für einen Prozessor gebaut, den es nicht mehr gibt."));
        }
        else if (arm64 && !x64)
            Note(profile.ArmTranslationProven ? CompatibilityLevel.Good : CompatibilityLevel.Risky,
                profile.ArmTranslationProven
                    ? T("Reine ARM-App, läuft über die ARM-Übersetzung.")
                    : T("Reine ARM-App. Die ARM-Übersetzung ist hier noch nicht erprobt."));

        if (profile.Uses16KbPages && app.LegacyPageSizeLibraries.GetValueOrDefault(x64 ? "x86_64" : "arm64-v8a") is > 0 and var count)
            Note(CompatibilityLevel.Risky, count == 1
                ? T("Eine Bibliothek ist nicht für 16-KB-Speicherseiten gebaut, Abstürze sind möglich.")
                : F($"{count} Bibliotheken sind nicht für 16-KB-Speicherseiten gebaut, Abstürze sind möglich."));

        // Windows meldet etwas weniger als verbaut, deshalb ein Gigabyte Toleranz.
        if (hostRamGb is { } ram && ram + 1 < profile.RecommendedHostRamGb)
            Note(CompatibilityLevel.Risky, F($"Empfohlen sind {profile.RecommendedHostRamGb} GB RAM im PC."));

        return new CompatibilityReport(profile, level, notes);

        void Note(CompatibilityLevel severity, string text)
        {
            if (severity > level) level = severity;
            notes.Add(text);
        }
    }
}
