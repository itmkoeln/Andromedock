namespace Andromedock.Core.Runtime;

/// <param name="SystemImage">Paketname für Googles sdkmanager.</param>
/// <param name="MinTargetSdk">Ältere Apps lehnt dieses Android bei der Installation ab.</param>
/// <param name="GuestRamMb">Arbeitsspeicher, den Andromedock dem Emulator zuteilt.</param>
/// <param name="Runs32BitCode">Ab Android 12 enthalten Googles Abbilder für PCs nur noch 64-Bit-Bibliotheken.</param>
/// <param name="RecommendedHostRamGb">0 = keine besondere Anforderung.</param>
public sealed record AndroidProfile(
    int ApiLevel,
    string Name,
    string Role,
    string SystemImage,
    int MinTargetSdk,
    int GuestRamMb,
    int RecommendedHostRamGb,
    bool Uses16KbPages,
    bool ArmTranslationProven,
    bool Runs32BitCode = false)
{
    /// <summary>Standard. Kompromiss aus Aktualität, RAM-Bedarf und Kompatibilität.</summary>
    public static AndroidProfile Android16 { get; } = new(36, "Android 16", "Standard",
        "system-images;android-36;google_apis_playstore;x86_64", 24, 2048, 0, false, false);

    /// <summary>Rückfalloption. Mit diesem Systemabbild wurde das Vorbild ApkStart entwickelt.</summary>
    public static AndroidProfile Android14 { get; } = new(34, "Android 14", "Kompatibel",
        "system-images;android-34;google_apis_playstore;x86_64", 23, 2048, 0, false, true);

    /// <summary>
    /// Für alte Spiele: führt als einziges auch 32-Bit-Code aus, für PC wie für ARM, und lehnt keine App wegen ihres Alters ab.
    /// Noch ältere Abbilder übersetzen kein ARM und brächten deshalb nichts.
    /// </summary>
    public static AndroidProfile Android11 { get; } = new(30, "Android 11", "Für alte Spiele",
        "system-images;android-30;google_apis_playstore;x86_64", 1, 2048, 0, false, true, Runs32BitCode: true);

    /// <summary>Experimentell. Google schreibt mindestens 4 GB RAM für das virtuelle Gerät vor.</summary>
    public static AndroidProfile Android17 { get; } = new(37, "Android 17", "Experimentell",
        "system-images;android-37.0;google_apis_playstore_ps16k;x86_64", 24, 4096, 16, true, false);

    /// <summary>In der Reihenfolge, in der Andromedock sie bevorzugt.</summary>
    public static IReadOnlyList<AndroidProfile> All { get; } = [Android16, Android14, Android11, Android17];
}
