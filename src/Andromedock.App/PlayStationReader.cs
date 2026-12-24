using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Andromedock.Core.Play;
using Microsoft.Win32.SafeHandles;

namespace Andromedock.App;

/// <summary>Verbindung zu einem PlayStation-Gamepad per USB oder Bluetooth. Es wird nur gelesen.</summary>
internal sealed class PlayStationReader : IDisposable
{
    private const uint Read = 0x80000000, ShareReadWrite = 3, OpenExisting = 3;
    private const int PresentInterfaces = 0x12, CapsSize = 64;

    private readonly SafeFileHandle _device;
    private readonly int _product, _length;
    private volatile bool _gone;
    private volatile bool _hasReported;
    private PadState _state;
    private readonly Lock _lock = new();

    private PlayStationReader(SafeFileHandle device, int product, int length)
    {
        (_device, _product, _length) = (device, product, length);
        new Thread(Listen) { IsBackground = true, Name = "PlayStation-Gamepad" }.Start();
    }

    /// <summary>Hat sich mindestens einmal gemeldet. Manche Programme sperren das Gamepad so, dass es sich öffnen, aber nicht lesen lässt.</summary>
    public bool HasReported => _hasReported;

    /// <returns>false, sobald das Gamepad weg ist.</returns>
    public bool TryGet(out PadState state)
    {
        lock (_lock) state = _state;
        return !_gone;
    }

    /// <returns>Das erste gefundene Gamepad oder null.</returns>
    public static PlayStationReader? Find()
    {
        HidD_GetHidGuid(out var hid);
        nint list = SetupDiGetClassDevs(ref hid, null, 0, PresentInterfaces);
        if (list is 0 or -1) return null;
        try
        {
            var item = new InterfaceData { Size = Marshal.SizeOf<InterfaceData>() };
            for (int i = 0; SetupDiEnumDeviceInterfaces(list, 0, ref hid, i, ref item); i++)
                if (PathOf(list, ref item) is { } path && Open(path) is { } reader) return reader;
            return null;
        }
        finally { SetupDiDestroyDeviceInfoList(list); }
    }

    public void Dispose()
    {
        _gone = true;
        CancelIoEx(_device, 0); // sonst hinge der Lesevorgang bis zur nächsten Meldung
        _device.Dispose();
    }

    private void Listen()
    {
        byte[] report = new byte[_length];
        try
        {
            while (!_gone && ReadFile(_device, report, report.Length, out int read, 0))
                if (PlayStationPad.Parse(report.AsSpan(0, read), _product, _length) is { } state)
                {
                    lock (_lock) _state = state;
                    _hasReported = true;
                }
        }
        catch (ObjectDisposedException) { }
        _gone = true;
    }

    private static PlayStationReader? Open(string path)
    {
        // Erst ohne Zugriffsrechte nachsehen, welches Gerät es ist. Fremde Geräte werden gar nicht zum Lesen geöffnet.
        var attributes = new Attributes { Size = Marshal.SizeOf<Attributes>() };
        using (var probe = CreateFile(path, 0, ShareReadWrite, 0, OpenExisting, 0, 0))
            if (probe.IsInvalid || !HidD_GetAttributes(probe, ref attributes) || !PlayStationPad.IsSupported(attributes.Vendor, attributes.Product)) return null;

        var device = CreateFile(path, Read, ShareReadWrite, 0, OpenExisting, 0, 0);
        if (!device.IsInvalid && HidD_GetPreparsedData(device, out nint parsed))
        {
            var caps = new byte[CapsSize];
            _ = HidP_GetCaps(parsed, caps);
            HidD_FreePreparsedData(parsed);
            int usage = BitConverter.ToUInt16(caps, 0), page = BitConverter.ToUInt16(caps, 2), length = BitConverter.ToUInt16(caps, 4);
            if (page == 1 && usage == 5 && length > 9) return new PlayStationReader(device, attributes.Product, length); // Spielsteuerung
        }
        device.Dispose();
        return null;
    }

    private static string? PathOf(nint list, ref InterfaceData item)
    {
        SetupDiGetDeviceInterfaceDetail(list, ref item, 0, 0, out int size, 0);
        if (size <= 0) return null;
        nint detail = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.WriteInt32(detail, 8); // Größe des festen Teils bei 64 Bit
            return SetupDiGetDeviceInterfaceDetail(list, ref item, detail, size, out _, 0) ? Marshal.PtrToStringUni(detail + 4) : null;
        }
        finally { Marshal.FreeHGlobal(detail); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InterfaceData { public int Size; public Guid Class; public int Flags; public nint Reserved; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Attributes { public int Size; public ushort Vendor, Product, Version; }

    [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetAttributes(SafeFileHandle device, ref Attributes attributes);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetPreparsedData(SafeFileHandle device, out nint data);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_FreePreparsedData(nint data);
    [DllImport("hid.dll")] private static extern int HidP_GetCaps(nint data, byte[] caps);
    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", CharSet = CharSet.Unicode)] private static extern nint SetupDiGetClassDevs(ref Guid guid, string? enumerator, nint window, int flags);
    [DllImport("setupapi.dll")] private static extern bool SetupDiEnumDeviceInterfaces(nint list, nint info, ref Guid guid, int index, ref InterfaceData data);
    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInterfaceDetailW")] private static extern bool SetupDiGetDeviceInterfaceDetail(nint list, ref InterfaceData data, nint detail, int size, out int required, nint info);
    [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(nint list);
    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint mode, uint flags, nint template);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool ReadFile(SafeFileHandle file, byte[] buffer, int size, out int read, nint overlapped);
    [DllImport("kernel32.dll")] private static extern bool CancelIoEx(SafeFileHandle file, nint overlapped);
}
