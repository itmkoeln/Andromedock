using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Andromedock.Core;

/// <summary>Gemeinsames für alles, was Nutzer über GitHub einreichen. Jeder Text darin gilt als fremd.</summary>
internal static partial class Submissions
{
    public const int MaxBytes = 64 * 1024;
    private const string New = "https://github.com/itmkoeln/Andromedock/issues/new";

    public static string Link(string title, string? body = null) => $"{New}?title={Uri.EscapeDataString(title)}" + (body is null ? "" : $"&body={Uri.EscapeDataString(body)}");

    public static string Wrap(string greeting, string json) => $"{greeting}\n\n```json\n{json}\n```\n";

    /// <returns>Der JSON-Block oder null.</returns>
    public static string? Unwrap(string body) => body.Length <= MaxBytes && CodeBlock().Match(body) is { Success: true } match ? match.Groups[1].Value : null;

    /// <summary>Name bei GitHub.</summary>
    public static bool IsLogin(string? name) => name is not null && Login().IsMatch(name);

    public static string? Text(JsonElement json, string name) => json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>Eine Zeile ohne Steuerzeichen und ohne Zeichen, die Text rückwärts laufen lassen. Rune statt char, damit Emojis ganz bleiben.</summary>
    public static string Clean(string? text, int limit)
    {
        var runes = (text ?? "").ReplaceLineEndings(" ").EnumerateRunes().Where(r => Rune.GetUnicodeCategory(r) is not (UnicodeCategory.Control or UnicodeCategory.Format
            or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned));
        return string.Concat(runes.Take(limit)).Replace("`", "'").Trim();
    }

    [GeneratedRegex(@"```(?:json)?\s*(\{.*?\})\s*```", RegexOptions.Singleline)]
    private static partial Regex CodeBlock();

    [GeneratedRegex(@"\A[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})\z")]
    private static partial Regex Login();
}
