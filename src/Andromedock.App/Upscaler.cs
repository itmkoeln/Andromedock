using System.IO;
using System.Runtime.InteropServices;
using Andromedock.Core.Play;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;
using static Vortice.Direct3D11.D3D11;

namespace Andromedock.App;

/// <summary>
/// Greift das Fenster des Emulators ab, rechnet es mit AMDs FSR 1 hoch und zeigt es in einem anderen Fenster.
/// Braucht nur Direct3D 11 und läuft damit auf jeder Grafikkarte.
/// </summary>
internal sealed class Upscaler : IDisposable
{
    private const float Sharpness = 0.2f; // in Blendenstufen, 0 wäre am schärfsten

    private readonly Lock _lock = new();
    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private readonly IDXGISwapChain1 _swapChain;
    private readonly IDirect3DDevice _captureDevice;
    private readonly Direct3D11CaptureFramePool _pool;
    private readonly GraphicsCaptureSession _session;
    private readonly ID3D11VertexShader _corner;
    private readonly ID3D11PixelShader _upscale, _sharpen;
    private readonly ID3D11SamplerState _clamped;
    private readonly ID3D11Buffer _constants;
    private readonly PixelRect _area; // Lage des Bilds im Zielfenster
    private readonly ID3D11Texture2D _scaled, _output;
    private readonly ID3D11RenderTargetView _scaledTarget, _outputTarget;
    private readonly ID3D11ShaderResourceView _scaledView;
    private ID3D11Texture2D? _input;
    private ID3D11ShaderResourceView? _inputView;
    private SizeInt32 _size;
    private PixelRect _crop;
    private bool _disposed;

    /// <summary>Gezeigte Bilder seit dem Start.</summary>
    public int Frames { get; private set; }

    /// <summary>Was schiefging, seitdem steht das Bild.</summary>
    public string? Error { get; private set; }

    /// <param name="target">Fenster, in dem das Ergebnis erscheint.</param>
    /// <param name="size">Größe des Zielfensters.</param>
    /// <param name="area">Lage des Bilds darin, der Rest bleibt schwarz.</param>
    public Upscaler(nint source, nint target, (int Width, int Height) size, PixelRect area)
    {
        _area = area;
        FeatureLevel[] levels = [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0];
        if (D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport, levels, out ID3D11Device? device, out ID3D11DeviceContext? context).Failure)
            D3D11CreateDevice(null, DriverType.Warp, DeviceCreationFlags.BgraSupport, levels, out device, out context).CheckError();
        (_device, _context) = (device!, context!);

        using var dxgi = _device.QueryInterface<IDXGIDevice1>();
        dxgi.MaximumFrameLatency = 1;
        using (var adapter = dxgi.GetAdapter())
        using (var factory = adapter.GetParent<IDXGIFactory2>())
        {
            _swapChain = factory.CreateSwapChainForHwnd(_device, target, new SwapChainDescription1
            {
                Width = (uint)size.Width, Height = (uint)size.Height, Format = Format.B8G8R8A8_UNorm, BufferCount = 2,
                BufferUsage = Usage.RenderTargetOutput, SampleDescription = new SampleDescription(1, 0),
                Scaling = Scaling.None, SwapEffect = SwapEffect.FlipDiscard, AlphaMode = Vortice.DXGI.AlphaMode.Ignore,
            });
            factory.MakeWindowAssociation(target, WindowAssociationFlags.IgnoreAll);
        }

        string code = ReadShader();
        _corner = _device.CreateVertexShader(Compiler.Compile(code, "Corner", "scale.hlsl", "vs_5_0").Span);
        _upscale = _device.CreatePixelShader(Compiler.Compile(code, "Upscale", "scale.hlsl", "ps_5_0").Span);
        _sharpen = _device.CreatePixelShader(Compiler.Compile(code, "Sharpen", "scale.hlsl", "ps_5_0").Span);
        _clamped = _device.CreateSamplerState(new SamplerDescription
        {
            Filter = Filter.MinMagMipLinear, AddressU = TextureAddressMode.Clamp, AddressV = TextureAddressMode.Clamp, AddressW = TextureAddressMode.Clamp,
            ComparisonFunc = ComparisonFunction.Never, MaxLOD = float.MaxValue,
        });
        _constants = _device.CreateBuffer(new BufferDescription(64, BindFlags.ConstantBuffer));
        (_scaled, _output) = (Texture(area.Width, area.Height, BindFlags.RenderTarget | BindFlags.ShaderResource), Texture(area.Width, area.Height, BindFlags.RenderTarget));
        (_scaledTarget, _outputTarget) = (_device.CreateRenderTargetView(_scaled), _device.CreateRenderTargetView(_output));
        _scaledView = _device.CreateShaderResourceView(_scaled);

        Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi.NativePointer, out nint shared));
        try { _captureDevice = MarshalInspectable<IDirect3DDevice>.FromAbi(shared); }
        finally { Marshal.Release(shared); }

        var item = ItemFor(source);
        _size = item.Size;
        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_captureDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _size);
        _session = _pool.CreateCaptureSession(item);
        _session.IsCursorCaptureEnabled = false;
        TrySet(() => _session.IsBorderRequired = false);                       // der gelbe Rahmen von Windows
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100)) _session.MinUpdateInterval = TimeSpan.FromMilliseconds(1); // sonst höchstens 60 Bilder
        _pool.FrameArrived += OnFrame;
        _session.StartCapture();
    }

    /// <param name="crop">Lage des Android-Bilds innerhalb des Emulator-Fensters.</param>
    public void Use(PixelRect crop) { lock (_lock) _crop = crop; }

    /// <summary>Farbe eines Bildpunkts im fertigen Bild, für Tests.</summary>
    public (byte R, byte G, byte B) Read(int x, int y)
    {
        lock (_lock)
        {
            var description = _output.Description;
            (description.Usage, description.BindFlags, description.CPUAccessFlags) = (ResourceUsage.Staging, BindFlags.None, CpuAccessFlags.Read);
            using var copy = _device.CreateTexture2D(description);
            _context.CopyResource(copy, _output);
            var map = _context.Map(copy, 0, MapMode.Read);
            nint at = map.DataPointer + y * (int)map.RowPitch + x * 4;
            var color = (Marshal.ReadByte(at, 2), Marshal.ReadByte(at, 1), Marshal.ReadByte(at));
            _context.Unmap(copy, 0);
            return color;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _pool.FrameArrived -= OnFrame;
        _session.Dispose();
        _pool.Dispose();
        foreach (IDisposable? part in new IDisposable?[]
        {
            _inputView, _input, _scaledView, _scaledTarget, _outputTarget, _scaled, _output, _constants, _clamped, _sharpen, _upscale, _corner, _swapChain, _context, _device,
        }) part?.Dispose();
        _captureDevice.Dispose();
    }

    private void OnFrame(Direct3D11CaptureFramePool pool, object? unused)
    {
        lock (_lock)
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
                Draw(picture);
            }
            // Treiber neu gestartet oder Fenster weg. Der Aufrufer schaltet dann auf das normale Vollbild um.
            catch (Exception e) when (e is COMException or SharpGen.Runtime.SharpGenException or ObjectDisposedException) { Error = e.Message; }
        }
    }

    private void Draw(ID3D11Texture2D picture)
    {
        var whole = picture.Description;
        var crop = new PixelRect(Math.Max(0, _crop.Left), Math.Max(0, _crop.Top), Math.Min((int)whole.Width, _crop.Right), Math.Min((int)whole.Height, _crop.Bottom));
        if (crop.Width < 16 || crop.Height < 16) return;
        if (_input is null || _input.Description.Width != crop.Width || _input.Description.Height != crop.Height)
        {
            _inputView?.Dispose();
            _input?.Dispose();
            _input = Texture(crop.Width, crop.Height, BindFlags.ShaderResource);
            _inputView = _device.CreateShaderResourceView(_input);
        }
        _context.CopySubresourceRegion(_input, 0, 0, 0, 0, picture, 0, new Box(crop.Left, crop.Top, 0, crop.Right, crop.Bottom, 1));

        _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _context.VSSetShader(_corner);
        _context.PSSetSampler(0, _clamped);
        _context.PSSetConstantBuffer(0, _constants);
        _context.RSSetViewport(0, 0, _area.Width, _area.Height);

        float inW = crop.Width, inH = crop.Height, outW = _area.Width, outH = _area.Height;
        Pass(_upscale, _inputView!, _scaledTarget,
        [
            inW / outW, inH / outH, 0.5f * inW / outW - 0.5f, 0.5f * inH / outH - 0.5f,
            1 / inW, 1 / inH, 1 / inW, -1 / inH,
            -1 / inW, 2 / inH, 1 / inW, 2 / inH,
            0, 4 / inH, 0, 0,
        ]);
        Pass(_sharpen, _scaledView, _outputTarget, [MathF.Pow(2, -Sharpness), 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);

        using (var back = _swapChain.GetBuffer<ID3D11Texture2D>(0))
        {
            using (var view = _device.CreateRenderTargetView(back)) _context.ClearRenderTargetView(view, new Color4(0, 0, 0, 1));
            _context.CopySubresourceRegion(back, 0, (uint)_area.Left, (uint)_area.Top, 0, _output, 0);
        }
        _swapChain.Present(0, PresentFlags.None).CheckError();
        Frames++;
    }

    private void Pass(ID3D11PixelShader shader, ID3D11ShaderResourceView from, ID3D11RenderTargetView to, float[] constants)
    {
        _context.UpdateSubresource(constants, _constants);
        _context.OMSetRenderTargets(to);
        _context.PSSetShaderResource(0, from);
        _context.PSSetShader(shader);
        _context.Draw(3, 0);
        _context.PSUnsetShaderResource(0);
        _context.OMSetRenderTargets((ID3D11RenderTargetView)null!);
    }

    private ID3D11Texture2D Texture(int width, int height, BindFlags use)
        => _device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)width, (uint)height, 1, 1, use));

    /// <summary>AMDs Dateien liegen unverändert bei und werden hier an ihre Stelle gesetzt.</summary>
    private static string ReadShader()
    {
        return Load("scale.hlsl").Replace("//#include ffx_a.h", Load("ffx_a.h")).Replace("//#include ffx_fsr1.h", Load("ffx_fsr1.h"));

        static string Load(string name)
        {
            using var reader = new StreamReader(typeof(Upscaler).Assembly.GetManifestResourceStream(name)!);
            return reader.ReadToEnd();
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
}
