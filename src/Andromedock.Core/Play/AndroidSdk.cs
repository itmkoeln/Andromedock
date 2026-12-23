using Andromedock.Core.Runtime;

namespace Andromedock.Core.Play;

/// <summary>Fehler mit einer Meldung, die direkt in der Oberfläche stehen kann.</summary>
public class PlayException(string message) : Exception(message);

/// <summary>WHPX fehlt. Die Oberfläche bietet daraufhin die Einrichtung an.</summary>
public sealed class HypervisorMissingException()
    : PlayException("Android braucht die Windows-Hypervisor-Plattform (WHPX), sie ist aber nicht aktiv.");

/// <summary>Kennt die Orte, an denen tools/setup.ps1 Android ablegt.</summary>
public sealed record AndroidSdk(string Root, string AvdHome)
{
    /// <summary>Eigener Port, damit Andromedock und Android Studio sich nicht gegenseitig stören.</summary>
    private const string AdbServerPort = "5044";
    private static readonly string Exe = OperatingSystem.IsWindows() ? ".exe" : "";

    public static AndroidSdk Default
    {
        get
        {
            string home = Path.GetDirectoryName(AppSettings.DefaultPath)!;
            return new AndroidSdk(Path.Combine(home, "sdk"), Path.Combine(home, "avd"));
        }
    }

    public string Adb => Path.Combine(Root, "platform-tools", "adb" + Exe);
    public string Emulator => Path.Combine(Root, "emulator", "emulator" + Exe);

    public static string AvdName(AndroidProfile profile) => $"andromedock-{profile.ApiLevel}";
    public string AvdConfig(AndroidProfile profile) => Path.Combine(AvdHome, AvdName(profile) + ".avd", "config.ini");

    public IReadOnlyDictionary<string, string> Environment => new Dictionary<string, string>
    {
        ["ANDROID_HOME"] = Root,
        ["ANDROID_SDK_ROOT"] = Root,
        ["ANDROID_AVD_HOME"] = AvdHome,
        ["ANDROID_ADB_SERVER_PORT"] = AdbServerPort,
    };

    public void EnsureReady(AndroidProfile profile)
    {
        if (!File.Exists(Adb) || !File.Exists(Emulator))
            throw new PlayException("Android ist noch nicht eingerichtet. Führe einmal tools\\setup.ps1 aus.");
        if (!File.Exists(AvdConfig(profile)))
            throw new PlayException($"{profile.Name} ist noch nicht eingerichtet. Führe tools\\setup.ps1 erneut aus, Vorhandenes wird übersprungen.");
    }
}
