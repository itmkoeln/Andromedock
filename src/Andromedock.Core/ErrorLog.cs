namespace Andromedock.Core;

/// <summary>Unerwartete Fehler, auch solche, mit denen das Programm endete. Bleibt auf dem PC, bis der Nutzer einen Bericht abschickt.</summary>
public static class ErrorLog
{
    private const int Keep = 5, MaxLength = 4000;
    private const string Separator = "\n----\n";

    public static string DefaultPath => Path.Combine(Path.GetDirectoryName(AppSettings.DefaultPath)!, "fehler.txt");

    public static void Add(string path, string version, DateTime now, Exception error)
    {
        string text = $"{now:yyyy-MM-dd HH:mm} Andromedock {version}\n{error}".ReplaceLineEndings("\n").Replace(Separator, "\n");
        if (text.Length > MaxLength) text = text[..MaxLength] + "…";
        SettingsFile.TryWrite(path, string.Join(Separator, Read(path).Append(text).TakeLast(Keep)));
    }

    /// <summary>Die beiden letzten, für den Bericht. Leer, wenn es keine gab.</summary>
    public static string Describe(string path) => string.Join("\n\n", Read(path).TakeLast(2));

    private static string[] Read(string path)
    {
        try { return File.ReadAllText(path).Split(Separator, StringSplitOptions.RemoveEmptyEntries); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
}
