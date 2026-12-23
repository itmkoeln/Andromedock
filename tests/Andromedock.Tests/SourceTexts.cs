using System.Text;
using System.Text.RegularExpressions;

namespace Andromedock.Tests;

/// <summary>Findet Texte im Quellcode, damit der Test vergessene Übersetzungen bemerkt.</summary>
internal static partial class SourceTexts
{
    public sealed record Literal(string File, string Text, bool Wrapped, bool Raw);

    /// <summary>null, wenn der Quellcode nicht da ist.</summary>
    public static string? Root
    {
        get
        {
            for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
                if (File.Exists(Path.Combine(folder.FullName, "Andromedock.slnx"))) return Path.Combine(folder.FullName, "src");
            return null;
        }
    }

    public static IEnumerable<string> Files(string root, string pattern) => Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories)
        .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    /// <summary>Alle Zeichenketten einer C#-Datei, auch verschachtelte. Eingesetzte Werte werden zu {0}, {1} wie bei FormattableString.</summary>
    public static List<Literal> Read(string file)
    {
        string s = File.ReadAllText(file);
        var found = new List<Literal>();
        for (int i = 0; i < s.Length;)
        {
            if (Starts("//", i)) { i = s.IndexOf('\n', i); if (i < 0) break; }
            else if (s[i] == '\'') i += s[i + 1] == '\\' ? s.IndexOf('\'', i + 3) - i + 1 : 3;
            else if (IsString(i)) i = String(i);
            else i++;
        }
        return found;

        bool Starts(string text, int at) => string.CompareOrdinal(s, at, text, 0, text.Length) == 0;
        bool IsString(int at) => s[at] == '"' || (s[at] is '$' or '@' && StringStart().Match(s, at) is { Success: true } m && m.Index == at);

        int String(int start)
        {
            int i = start;
            bool holes = false, verbatim = false;
            for (; s[i] != '"'; i++) { holes |= s[i] == '$'; verbatim |= s[i] == '@'; }
            bool raw = Starts("\"\"\"", i);
            i += raw ? 3 : 1;
            var text = new StringBuilder();
            for (int count = 0; ;)
            {
                if (raw ? Starts("\"\"\"", i) : s[i] == '"' && !(verbatim && s[i + 1] == '"')) break;
                if (s[i] == '\\' && !raw && !verbatim)
                {
                    text.Append(s[i + 1] switch { 'n' => '\n', 't' => '\t', 'r' => '\r', var c => c });
                    i += 2;
                }
                else if (holes && s[i] == '{' && s[i + 1] != '{')
                {
                    int depth = 0;
                    string format = "";
                    for (i++; ;)
                    {
                        if (IsString(i)) { i = String(i); continue; }
                        if (s[i] == '\'') { i += s[i + 1] == '\\' ? 4 : 3; continue; }
                        if (s[i] is '(' or '[' or '{') depth++;
                        else if (s[i] == '}' && depth == 0) break;
                        else if (s[i] is ')' or ']' or '}') depth--;
                        else if (s[i] == ':' && depth == 0) { int end = s.IndexOf('}', i); format = s[i..end]; i = end; break; }
                        i++;
                    }
                    text.Append($"{{{count++}{format}}}");
                    i++;
                }
                else text.Append(s[i++]);
            }
            i += raw ? 3 : 1;
            bool wrapped = start > 1 && s[start - 1] == '(' && s[start - 2] is 'T' or 'F' && !char.IsLetterOrDigit(s[start - 3]);
            found.Add(new Literal(Path.GetFileName(file), text.ToString(), wrapped, raw));
            return i;
        }
    }

    public static IEnumerable<string> ReadXaml(string file) => XamlText().Matches(File.ReadAllText(file)).Select(m => m.Groups[1].Value);

    /// <summary>Umlaute, Anführungszeichen oder Wörter, die es nur im Deutschen gibt.</summary>
    public static bool LooksGerman(string text) => German().IsMatch(text);

    [GeneratedRegex("""\G[$@]+"|\G\$?"+""")] private static partial Regex StringStart();
    [GeneratedRegex(@"\{t:T '([^']*)'\}")] private static partial Regex XamlText();
    [GeneratedRegex(@"[äöüßÄÖÜ„]|\b(ist|nicht|wird|und|oder|der|die|das|kein|keine|mit|von|noch|auf|Spiel|Bilder|Abbrechen|Bibliothek|beenden|starten|Aus|An|Fertig)\b")] private static partial Regex German();
}
