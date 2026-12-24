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

    /// <summary>Hat der Emulator beim Beenden seinen Zustand wirklich gespeichert? "0 ms" meldet er, wenn er es gelassen hat.</summary>
    public bool HasSavedState { get; private set; }

    /// <summary>Hier legt der Emulator Port und Schlüssel seiner Steuerung ab.</summary>
    public string? ControlFile { get; private set; }

    /// <summary>Prozess, dem das Fenster gehört. null, solange der Emulator es noch nicht gemeldet hat.</summary>
    public int? ProcessId => ControlFile is { } file && ProcessNumber().Match(file) is { Success: true } found && int.TryParse(found.Groups[1].Value, out int id) ? id : null;

    public void Clear()
    {
        lock (_entries) _entries.Clear();
        ControlFile = null;
        HasSavedState = false;
    }

    public void Add(string? line)
    {
        if (string.IsNullOrWhiteSpace(line) || Noise().IsMatch(line)) return;
        line = line.Trim();
        if (Advertised().Match(line) is { Success: true } found) ControlFile = found.Groups[1].Value;
        HasSavedState |= SavedState().IsMatch(line);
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

    [GeneratedRegex(@"pid_(\d+)\.ini$")]
    private static partial Regex ProcessNumber();

    [GeneratedRegex(@"Saving snapshot 'default_boot' took [1-9]\d{2,} ms")]
    private static partial Regex SavedState();

    [GeneratedRegex(@"Advertising in: (.+\.ini)$")]
    private static partial Regex Advertised();

    /// <summary>Netzwerkdetails und die eingebaute Karte des Emulators, beides ohne Aussage für Spiele.</summary>
    [GeneratedRegex(@"Ignore IPv6 address|qrc:/html/|TLS backend|^\s*\w+: (None|true|false|Some\(|\w+ \{)|^\s*[})],?\s*$|^netsim I ")]
    private static partial Regex Noise();

    [GeneratedRegex(@"^(ERROR|WARNING|FATAL|PANIC|USER_|Play Store)|\berror\b|failed", RegexOptions.IgnoreCase)]
    private static partial Regex Important();

    [GeneratedRegex(@"\b(0x)?[0-9A-F]*\d[0-9A-F]*\b", RegexOptions.IgnoreCase)]
    private static partial Regex Numbers();
}
