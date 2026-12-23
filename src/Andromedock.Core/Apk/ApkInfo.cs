namespace Andromedock.Core.Apk;

public enum AppOrientation { Any, Portrait, Landscape }

/// <param name="LegacyPageSizeLibraries">64-Bit-Bibliotheken je ABI, die 16-KB-Speicherseiten nicht unterstützen.</param>
/// <param name="Icon">PNG-, WebP- oder JPEG-Daten; null bei reinen Vektor-Icons.</param>
public sealed record ApkInfo(
    string FilePath,
    long SizeBytes,
    string PackageName,
    string Label,
    string VersionName,
    long VersionCode,
    int MinSdk,
    int TargetSdk,
    string? LaunchActivity,
    AppOrientation Orientation,
    IReadOnlyList<string> Abis,
    IReadOnlyDictionary<string, int> LegacyPageSizeLibraries,
    bool IsBundle,
    byte[]? Icon);
