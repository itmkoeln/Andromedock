using System.Globalization;

namespace Andromedock.Core;

/// <summary>System heißt: Deutsch auf deutschem Windows, sonst Englisch.</summary>
public enum LanguageChoice { System, German, English }

/// <summary>
/// Texte der Oberfläche. Im Code steht immer der deutsche Text, die englische Fassung wird darüber nachgeschlagen.
/// Fehlt eine Übersetzung, erscheint der deutsche Text. Ein Test sorgt dafür, dass keine fehlt.
/// </summary>
public static class Texts
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE"), British = CultureInfo.GetCultureInfo("en-GB");

    public static bool IsEnglish { get; private set; }

    /// <summary>Für Zahlen und Daten in Texten.</summary>
    public static CultureInfo Culture => IsEnglish ? British : German;

    public static void Use(LanguageChoice choice)
        => IsEnglish = choice == LanguageChoice.English || choice == LanguageChoice.System && CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "de";

    /// <summary>Fester Text.</summary>
    public static string T(string german) => IsEnglish ? English.Texts.GetValueOrDefault(german, german) : german;

    /// <summary>Text mit eingesetzten Werten: F($"{name} läuft"). Nachgeschlagen wird "{0} läuft".</summary>
    public static string F(FormattableString german) => string.Format(Culture, T(german.Format), german.GetArguments());
}
