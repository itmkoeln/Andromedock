using Andromedock.Core.Runtime;

namespace Andromedock.Core.Play;

/// <summary>Die Daten einer älteren Android-Version mitnehmen, wie bei einem großen Update auf dem Handy.</summary>
public sealed partial class DeviceBackup
{
    /// <summary>
    /// Mit einem echten Android geprüft ist nur dieser Weg. Android 17 arbeitet mit größeren Speicherseiten und kann eine Platte
    /// von hier vermutlich nicht lesen, und zurück auf eine ältere Version kann Android grundsätzlich nicht.
    /// </summary>
    private static AndroidProfile? OlderThan(AndroidProfile profile) => profile == AndroidProfile.Android16 ? AndroidProfile.Android14 : null;

    /// <summary>Von hier ließen sich die Daten übernehmen. null, wenn es nichts gibt.</summary>
    public AndroidProfile? Older => OlderThan(profile) is { } older && new DeviceBackup(sdk, older).HasData ? older : null;

    /// <summary>
    /// Danach hat dieses Android alles, was das ältere hatte. Das ältere bleibt unverändert, der bisherige Stand hier wird zur Sicherung.
    /// </summary>
    public async Task TakeOverAsync(DateTime now, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        if (Older is not { } older) throw new PlayException(T("Es gibt keine ältere Android-Version, aus der sich etwas übernehmen lässt."));
        // Was das Gerät ausmacht, kommt von hier. Der Emulator legt alles Übrige beim ersten Start neu an.
        if (!File.Exists(sdk.AvdConfig(profile))) throw new SetupRequiredException(profile);
        var source = new DeviceBackup(sdk, older);
        await source.WaitUntilStoppedAsync(cancel);
        await WaitUntilStoppedAsync(cancel);
        Delete(Staging);
        try
        {
            await CopyAsync(source.Device, Staging, progress, cancel, IsUserData);
            File.Copy(sdk.AvdConfig(profile), Path.Combine(Staging, "config.ini"));
            Relocate(Staging, foreign: false);
        }
        catch { TryDelete(Staging); throw; }
        await SwapInAsync(now, progress, cancel);
    }

    /// <summary>Die Platte mit allen Daten und die mit ihren Schlüsseln, jeweils samt Vorlage.</summary>
    private static bool IsUserData(string name) => name is "userdata-qemu.img" or DataFile or "encryptionkey.img" or "encryptionkey.img.qcow2";
}
