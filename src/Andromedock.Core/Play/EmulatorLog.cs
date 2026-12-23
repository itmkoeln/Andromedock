using System.Text.RegularExpressions;

namespace Andromedock.Core.Play;

/// <summary>Merkt sich die letzten Emulator-Meldungen. Wiederholungen werden gezählt statt aufgelistet.</summary>
internal sealed partial class EmulatorLog
{
    private const int Limit = 400, RecentCount = 8;

    private sealed class Entry(string key, string text)
    {
        public string Key { get; } = key;
        public string Text { get; } = text;
        public int Count { get; set; } = 1;
    }

    private readonly List<Entry> _entries = [];

    public void Clear() { lock (_entries) _entries.Clear(); }

    public void Add(string? line)
    {
        if (string.IsNullOrWhiteSpace(line) || Noise().IsMatch(line)) return;
        line = line.Trim();
        if (line.Length > 400) line = line[..400] + "…";
        string key = Numbers().Replace(line, "#"); // gleiche Meldung mit anderer Nummer oder Adresse
        lock (_entries)
        {
            if (_entries.Find(e => e.Key == key) is { } known) { known.Count++; return; }
            _entries.Add(new Entry(key, line));
            if (_entries.Count > Limit) _entries.RemoveAt(0);
        }
    }

    public override string ToString()
    {
        lock (_entries) return string.Join('\n', _entries.Select(Format));
    }

    public string Summarize()
    {
        lock (_entries)
        {
            var recent = _entries.TakeLast(RecentCount).ToHashSet();
            return string.Join('\n', _entries.Where(e => recent.Contains(e) || Important().IsMatch(e.Text)).Select(Format));
        }
    }

    private static string Format(Entry e) => e.Count == 1 ? e.Text : $"{e.Text} ({e.Count}×)";

    /// <summary>Netzwerkdetails und die eingebaute Karte des Emulators, beides ohne Aussage für Spiele.</summary>
    [GeneratedRegex(@"Ignore IPv6 address|qrc:/html/|TLS backend|^\s*\w+: (None|true|false|Some\(|\w+ \{)|^\s*[})],?\s*$|^netsim I ")]
    private static partial Regex Noise();

    [GeneratedRegex(@"^(ERROR|WARNING|FATAL|PANIC|USER_|Play Store)|\berror\b|failed", RegexOptions.IgnoreCase)]
    private static partial Regex Important();

    [GeneratedRegex(@"\b(0x)?[0-9A-F]*\d[0-9A-F]*\b", RegexOptions.IgnoreCase)]
    private static partial Regex Numbers();
}
