using Andromedock.Core.Runtime;

namespace Andromedock.Core.Play;

/// <summary>Fehler mit einer Meldung, die direkt in der Oberfläche stehen kann.</summary>
public class PlayException(string message) : Exception(message);

/// <summary>WHPX fehlt. Die Oberfläche bietet daraufhin die Einrichtung an.</summary>
public sealed class HypervisorMissingException()
    : PlayException(T("Android braucht die Windows-Hypervisor-Plattform (WHPX), sie ist aber nicht aktiv."));

/// <summary>Android fehlt noch ganz oder teilweise. Die Oberfläche bietet daraufhin die Einrichtung an.</summary>
public sealed class SetupRequiredException(AndroidProfile profile) : PlayException(F($"{profile.Name} ist noch nicht eingerichtet."))
{
    public AndroidProfile Profile { get; } = profile;
}

/// <param name="Person">Kennung aus People. Jede Person hat eigene virtuelle Geräte, Emulator und Android-Image teilen sich alle.</param>
/// <param name="Slot">0 oder 1 für das zweite Fenster. Beide Androids brauchen eigene Ports.</param>
/// <summary>Kennt die Orte, an denen Andromedock den Emulator und die Android-Versionen ablegt.</summary>
public sealed record AndroidSdk(string Root, string AvdHome, string Person = "", int Slot = 0)
{
    /// <summary>Eigener Port, damit Andromedock und Android Studio sich nicht gegenseitig stören.</summary>
    private const string AdbServerPort = "5044";
    internal const string NamePrefix = "andromedock-";
    private static readonly string Exe = OperatingSystem.IsWindows() ? ".exe" : "";

    /// <summary>Einmal beim Programmstart gesetzt.</summary>
    public static int ActiveSlot { get; set; }

    public static AndroidSdk Default
    {
        get
        {
            string home = Path.GetDirectoryName(AppSettings.DefaultPath)!;
            return new AndroidSdk(Path.Combine(home, "sdk"), Path.Combine(home, "avd"), People.Current.Id, ActiveSlot);
        }
    }

    public string Adb => Path.Combine(Root, "platform-tools", "adb" + Exe);
    public string Emulator => Path.Combine(Root, "emulator", "emulator" + Exe);

    /// <summary>Port des Emulators. adb findet ihn von selbst nur zwischen 5554 und 5584, Android Studio beginnt vorn.</summary>
    public static int PortOf(AndroidProfile profile, int slot) => (profile.ApiLevel switch { 30 => 5578, 34 => 5580, 36 => 5582, _ => 5584 }) - slot * 8;

    public string AvdName(AndroidProfile profile) => NamePrefix + profile.ApiLevel + (Person.Length > 0 ? "-" + Person : "");
    public string AvdConfig(AndroidProfile profile) => Path.Combine(AvdHome, AvdName(profile) + ".avd", "config.ini");

    public IReadOnlyDictionary<string, string> Environment => new Dictionary<string, string>
    {
        ["ANDROID_HOME"] = Root,
        ["ANDROID_SDK_ROOT"] = Root,
        ["ANDROID_AVD_HOME"] = AvdHome,
        ["ANDROID_ADB_SERVER_PORT"] = AdbServerPort,
    };

    public string PackagePath(string package) => Path.Combine([Root, .. package.Split(';')]);

    /// <summary>Jedes Paket bringt diese Datei mit. Weil es erst fertig entpackt an seinen Platz kommt, ist es dann vollständig.</summary>
    public bool HasPackage(string package) => File.Exists(Path.Combine(PackagePath(package), "source.properties"));

    public bool IsReady(AndroidProfile profile)
        => File.Exists(Adb) && File.Exists(Emulator) && HasPackage(profile.SystemImage) && File.Exists(AvdConfig(profile));

    public void EnsureReady(AndroidProfile profile)
    {
        if (!IsReady(profile)) throw new SetupRequiredException(profile);
    }
}
