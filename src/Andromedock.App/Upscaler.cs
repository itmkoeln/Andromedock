using System.IO;
using Andromedock.Core.Play;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace Andromedock.App;

/// <summary>
/// Greift das Fenster des Emulators ab, rechnet es mit AMDs FSR 1 hoch und zeigt es in einem anderen Fenster.
/// Braucht nur Direct3D 11 und läuft damit auf jeder Grafikkarte.
/// </summary>
internal sealed class Upscaler : IDisposable
{
    private const float Sharpness = 0.2f; // in Blendenstufen, 0 wäre am schärfsten

    private readonly WindowCapture _capture = new();
    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private readonly IDXGISwapChain1 _swapChain;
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

    /// <summary>Gezeigte Bilder seit dem Start.</summary>
    public int Frames { get; private set; }

    /// <summary>Was schiefging, seitdem steht das Bild.</summary>
    public string? Error => _capture.Error;

    /// <param name="target">Fenster, in dem das Ergebnis erscheint.</param>
    /// <param name="size">Größe des Zielfensters.</param>
    /// <param name="area">Lage des Bilds darin, der Rest bleibt schwarz.</param>
    public Upscaler(nint source, nint target, (int Width, int Height) size, PixelRect area)
    {
        try
        {
            _area = area;
            (_device, _context) = (_capture.Device, _capture.Context);
            using var dxgi = _device.QueryInterface<IDXGIDevice1>();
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

            _capture.Start(source, WindowCapture.CropOf(source), Draw);
        }
        catch
        {
            Dispose(); // sonst bliebe bei jedem Versuch Speicher der Grafikkarte belegt
            throw;
        }
    }

    /// <param name="crop">Lage des Android-Bilds innerhalb des Emulator-Fensters.</param>
    public void Use(PixelRect crop) => _capture.Use(crop);

    /// <summary>Farbe eines Bildpunkts im fertigen Bild, für Tests.</summary>
    public (byte R, byte G, byte B) Read(int x, int y)
    {
        lock (_capture.Lock)
        {
            byte[] data = _capture.Read(_output);
            int at = (y * _area.Width + x) * 4;
            return (data[at + 2], data[at + 1], data[at]);
        }
    }

    public void Dispose()
    {
        _capture.Stop();
        foreach (IDisposable? part in new IDisposable?[]
        {
            _inputView, _input, _scaledView, _scaledTarget, _outputTarget, _scaled, _output, _constants, _clamped, _sharpen, _upscale, _corner, _swapChain,
        }) part?.Dispose();
        _capture.Dispose();
    }

    private void Draw(ID3D11Texture2D picture, PixelRect crop)
    {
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

    private ID3D11Texture2D Texture(int width, int height, BindFlags use) => _capture.Texture(width, height, use);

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
}
