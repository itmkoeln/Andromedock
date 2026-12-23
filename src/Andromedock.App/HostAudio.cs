using System.Diagnostics;
using System.Runtime.InteropServices;
using Andromedock.Core;

namespace Andromedock.App;

/// <param name="Peak">Aktueller Ausschlag von 0 bis 1. Größer als 0 heißt: Der Emulator schickt gerade Ton an Windows.</param>
internal sealed record HostAudioState(string Device, bool Muted, float Volume, float Peak);

/// <summary>Liest wie der Windows-Lautstärkemixer, was der Emulator ausgibt. Verändert nichts und hört nichts mit.</summary>
internal static class HostAudio
{
    private static readonly PropertyKey FriendlyName = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);

    /// <returns>null, wenn der Emulator in Windows gar keine Tonausgabe geöffnet hat.</returns>
    public static HostAudioState? Read(IReadOnlyCollection<int> processIds)
    {
        if (processIds.Count == 0) return null;
        try
        {
            HostAudioState? best = null;
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            enumerator.EnumAudioEndpoints(DataFlowRender, StateActive, out var devices);
            devices.GetCount(out uint deviceCount);
            for (uint d = 0; d < deviceCount; d++)
            {
                devices.Item(d, out var device);
                var managerId = typeof(IAudioSessionManager2).GUID;
                device.Activate(ref managerId, ClsctxAll, 0, out object manager);
                ((IAudioSessionManager2)manager).GetSessionEnumerator(out var sessions);
                sessions.GetCount(out int sessionCount);
                for (int s = 0; s < sessionCount; s++)
                {
                    sessions.GetSession(s, out object session);
                    ((IAudioSessionControl2)session).GetProcessId(out uint processId);
                    if (!processIds.Contains((int)processId)) continue;
                    ((ISimpleAudioVolume)session).GetMasterVolume(out float volume);
                    ((ISimpleAudioVolume)session).GetMute(out bool muted);
                    ((IAudioMeterInformation)session).GetPeakValue(out float peak);
                    if (best is null || peak > best.Peak) best = new HostAudioState(NameOf(device), muted, volume, peak);
                }
            }
            return best;
        }
        catch (Exception e) when (e is COMException or InvalidCastException)
        {
            Debug.WriteLine(e);
            return null;
        }
    }

    public static string DefaultDevice
    {
        get
        {
            try
            {
                ((IMMDeviceEnumerator)new MMDeviceEnumerator()).GetDefaultAudioEndpoint(DataFlowRender, 0, out var device);
                return NameOf(device);
            }
            catch (Exception e) when (e is COMException or InvalidCastException) { return T("keins gefunden"); }
        }
    }

    private static string NameOf(IMMDevice device)
    {
        device.OpenPropertyStore(0, out var store);
        var key = FriendlyName;
        store.GetValue(ref key, out var value);
        try { return value.Type == 31 ? ProblemReport.DeviceKind(Marshal.PtrToStringUni(value.Pointer) ?? T("unbekannt")) : T("unbekannt"); }
        finally { _ = PropVariantClear(ref value); }
    }

    private const int DataFlowRender = 0, StateActive = 1, ClsctxAll = 23;

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private readonly struct PropertyKey(Guid format, uint id)
    {
        public readonly Guid Format = format;
        public readonly uint Id = id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort Type, Reserved1, Reserved2, Reserved3;
        public nint Pointer, Pointer2;
    }

    // Nicht benutzte Methoden stehen nur für die richtige Reihenfolge in der COM-Tabelle.

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int flow, int stateMask, out IMMDeviceCollection devices);
        void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        void GetCount(out uint count);
        void Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(ref Guid id, int context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        void OpenPropertyStore(int access, out IPropertyStore store);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropertyKey key);
        void GetValue(ref PropertyKey key, out PropVariant value);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        void GetAudioSessionControl(nint session, int flags, out nint control);
        void GetSimpleAudioVolume(nint session, int flags, out nint volume);
        void GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        void GetCount(out int count);
        void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        void GetState(out int state);
        void GetDisplayName(out nint name);
        void SetDisplayName(nint name, nint context);
        void GetIconPath(out nint path);
        void SetIconPath(nint path, nint context);
        void GetGroupingParam(out Guid group);
        void SetGroupingParam(nint group, nint context);
        void RegisterAudioSessionNotification(nint events);
        void UnregisterAudioSessionNotification(nint events);
        void GetSessionIdentifier(out nint id);
        void GetSessionInstanceIdentifier(out nint id);
        void GetProcessId(out uint processId);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        void SetMasterVolume(float level, nint context);
        void GetMasterVolume(out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, nint context);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation
    {
        void GetPeakValue(out float peak);
    }
}
