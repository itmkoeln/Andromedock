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
/// <summary>Kennt die Orte, an denen Andromedock den Emulator und die Android-Versionen ablegt.</summary>
public sealed record AndroidSdk(string Root, string AvdHome, string Person = "")
{
    /// <summary>Eigener Port, damit Andromedock und Android Studio sich nicht gegenseitig stören.</summary>
    private const string AdbServerPort = "5044";
    internal const string NamePrefix = "andromedock-";
    private static readonly string Exe = OperatingSystem.IsWindows() ? ".exe" : "";

    public static AndroidSdk Default
    {
        get
        {
            string home = Path.GetDirectoryName(AppSettings.DefaultPath)!;
            return new AndroidSdk(Path.Combine(home, "sdk"), Path.Combine(home, "avd"), People.Current.Id);
        }
    }

    public string Adb => Path.Combine(Root, "platform-tools", "adb" + Exe);
    public string Emulator => Path.Combine(Root, "emulator", "emulator" + Exe);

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
