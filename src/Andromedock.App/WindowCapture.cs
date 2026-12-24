using System.Runtime.InteropServices;
using Andromedock.Core.Play;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;
using static Vortice.Direct3D11.D3D11;

namespace Andromedock.App;

/// <summary>Greift ein Fenster ab, auch wenn es verdeckt ist. Braucht nur Direct3D 11 und läuft damit auf jeder Grafikkarte.</summary>
internal sealed class WindowCapture : IDisposable
{
    private readonly IDirect3DDevice _captureDevice;
    private Direct3D11CaptureFramePool? _pool;
    private GraphicsCaptureSession? _session;
    private Action<ID3D11Texture2D, PixelRect>? _draw;
    private SizeInt32 _size;
    private PixelRect _crop;
    private bool _disposed;

    public WindowCapture()
    {
        FeatureLevel[] levels = [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0];
        if (D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport, levels, out ID3D11Device? device, out ID3D11DeviceContext? context).Failure)
            D3D11CreateDevice(null, DriverType.Warp, DeviceCreationFlags.BgraSupport, levels, out device, out context).CheckError();
        (Device, Context) = (device!, context!);
        try
        {
            using (var threads = Device.QueryInterface<ID3D11Multithread>()) threads.SetMultithreadProtected(true);
            using var dxgi = Device.QueryInterface<IDXGIDevice1>();
            dxgi.MaximumFrameLatency = 1;
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi.NativePointer, out nint shared));
            try { _captureDevice = MarshalInspectable<IDirect3DDevice>.FromAbi(shared); }
            finally { Marshal.Release(shared); }
        }
        catch
        {
            Context.Dispose();
            Device.Dispose();
            throw;
        }
    }

    /// <summary>Schützt Device und Context, denn die Bilder kommen aus einem eigenen Thread.</summary>
    public Lock Lock { get; } = new();
    public ID3D11Device Device { get; }
    public ID3D11DeviceContext Context { get; }

    /// <summary>Was schiefging, seitdem kommen keine Bilder mehr.</summary>
    public string? Error { get; private set; }

    /// <param name="draw">Bekommt jedes neue Bild und den Ausschnitt daraus, innerhalb von Lock.</param>
    public void Start(nint window, PixelRect crop, Action<ID3D11Texture2D, PixelRect> draw)
    {
        (_crop, _draw) = (crop, draw);
        var item = ItemFor(window);
        _size = item.Size;
        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_captureDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _size);
        _session = _pool.CreateCaptureSession(item);
        _session.IsCursorCaptureEnabled = false;
        TrySet(() => _session.IsBorderRequired = false);                       // der gelbe Rahmen von Windows
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100)) _session.MinUpdateInterval = TimeSpan.FromMilliseconds(1); // sonst höchstens 60 Bilder
        _pool.FrameArrived += OnFrame;
        _session.StartCapture();
    }

    public void Use(PixelRect crop) { lock (Lock) _crop = crop; }

    /// <summary>Lage des Android-Bilds innerhalb des Emulator-Fensters.</summary>
    public static PixelRect CropOf(nint window)
    {
        if (EmulatorWindow.ScreenOf(window) is not { } screen) screen = EmulatorWindow.BoundsOf(window);
        const int extendedFrameBounds = 9; // darauf bezieht sich das abgegriffene Bild, ohne den unsichtbaren Rand
        if (DwmGetWindowAttribute(window, extendedFrameBounds, out var frame, Marshal.SizeOf<PixelRect>()) != 0) frame = EmulatorWindow.BoundsOf(window);
        return new PixelRect(screen.Left - frame.Left, screen.Top - frame.Top, screen.Right - frame.Left, screen.Bottom - frame.Top);
    }

    public ID3D11Texture2D Texture(int width, int height, BindFlags use)
        => Device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)width, (uint)height, 1, 1, use));

    /// <summary>Holt ein Bild aus dem Speicher der Grafikkarte. Nur innerhalb von Lock.</summary>
    /// <returns>Vier Bytes je Bildpunkt: Blau, Grün, Rot, ungenutzt.</returns>
    public byte[] Read(ID3D11Texture2D texture)
    {
        var description = texture.Description;
        (description.Usage, description.BindFlags, description.CPUAccessFlags, description.MiscFlags) = (ResourceUsage.Staging, BindFlags.None, CpuAccessFlags.Read, ResourceOptionFlags.None);
        using var copy = Device.CreateTexture2D(description);
        Context.CopyResource(copy, texture);
        var map = Context.Map(copy, 0, MapMode.Read);
        int row = (int)description.Width * 4;
        byte[] data = new byte[row * (int)description.Height];
        for (int y = 0; y < description.Height; y++) Marshal.Copy(map.DataPointer + y * (nint)map.RowPitch, data, y * row, row);
        Context.Unmap(copy, 0);
        return data;
    }

    /// <summary>Danach kommt kein Bild mehr. Erst jetzt darf der Aufrufer seine eigenen Texturen freigeben.</summary>
    public void Stop()
    {
        lock (Lock)
        {
            if (_disposed) return;
            _disposed = true;
        }
        if (_pool is not null) _pool.FrameArrived -= OnFrame;
        _session?.Dispose();
        _pool?.Dispose();
    }

    public void Dispose()
    {
        Stop();
        Context.Dispose();
        Device.Dispose();
        _captureDevice.Dispose();
    }

    private void OnFrame(Direct3D11CaptureFramePool pool, object? unused)
    {
        lock (Lock)
        {
            if (_disposed || Error is not null) return;
            try
            {
                using var frame = pool.TryGetNextFrame();
                if (frame is null) return;
                if (frame.ContentSize != _size)
                {
                    _size = frame.ContentSize;
                    pool.Recreate(_captureDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _size);
                    return; // das nächste Bild passt wieder
                }
                using var picture = new ID3D11Texture2D(frame.Surface.As<ISurfaceAccess>().GetInterface(typeof(ID3D11Texture2D).GUID));
                var whole = picture.Description;
                var crop = new PixelRect(Math.Max(0, _crop.Left), Math.Max(0, _crop.Top), Math.Min((int)whole.Width, _crop.Right), Math.Min((int)whole.Height, _crop.Bottom));
                if (crop.Width >= 16 && crop.Height >= 16) _draw!(picture, crop);
            }
            // Treiber neu gestartet oder Fenster weg.
            catch (Exception e) when (e is COMException or SharpGen.Runtime.SharpGenException or ObjectDisposedException) { Error = e.Message; }
        }
    }

    /// <summary>Der Weg für Programme ohne Store-Paket.</summary>
    private static GraphicsCaptureItem ItemFor(nint window)
    {
        const string type = "Windows.Graphics.Capture.GraphicsCaptureItem";
        Guid factoryId = typeof(IItemInterop).GUID, itemId = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        Marshal.ThrowExceptionForHR(WindowsCreateString(type, type.Length, out nint name));
        try
        {
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(name, ref factoryId, out var factory));
            factory.CreateForWindow(window, ref itemId, out nint item);
            if (item == 0) throw new InvalidOperationException(T("Das Fenster lässt sich nicht abgreifen."));
            try { return MarshalInspectable<GraphicsCaptureItem>.FromAbi(item); }
            finally { Marshal.Release(item); }
        }
        finally { _ = WindowsDeleteString(name); }
    }

    /// <summary>Eigenschaften, die es erst in neueren Windows-Versionen gibt.</summary>
    private static void TrySet(Action set)
    {
        try { set(); }
        catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException or MissingMethodException) { }
    }

    [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISurfaceAccess { nint GetInterface(in Guid type); }

    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IItemInterop { void CreateForWindow(nint window, ref Guid type, out nint item); }

    [DllImport("combase.dll", CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string text, int length, out nint result);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(nint text);
    [DllImport("combase.dll")] private static extern int RoGetActivationFactory(nint type, ref Guid id, [MarshalAs(UnmanagedType.Interface)] out IItemInterop factory);
    [DllImport("d3d11.dll")] private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, out nint device);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out PixelRect value, int size);
}
