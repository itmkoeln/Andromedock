using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Andromedock.Core.Play;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Media.Editing;
using Windows.Storage;
using WinRT;

namespace Andromedock.App;

/// <summary>
/// Nimmt das Spiel mit seinem Ton auf, entweder in eine Datei oder fortlaufend in den Arbeitsspeicher.
/// Aus dem Speicher lassen sich die letzten 30 Sekunden nachträglich sichern, ohne die Festplatte dauernd zu beschreiben.
/// </summary>
internal sealed class Recorder : IAsyncDisposable
{
    public static readonly TimeSpan ReplayLength = TimeSpan.FromSeconds(30);
    private const int MaxPictures = 40;
    private const string Shader = """
        cbuffer Place : register(b0) { float2 Corner; float2 Size; };
        Texture2D<float4> Picture : register(t0);
        SamplerState Smooth : register(s0);
        float4 Cover(uint id : SV_VertexID) : SV_Position { return float4(id == 1 ? 3 : -1, id == 2 ? -3 : 1, 0, 1); }
        float4 Copy(float4 at : SV_Position) : SV_Target { return float4(Picture.SampleLevel(Smooth, (at.xy - Corner) / Size, 0).rgb, 1); }
        """;

    private sealed record Picture(ID3D11Texture2D Texture, IDirect3DSurface Surface);

    private readonly nint _window;
    private readonly WindowCapture _capture = new();
    private readonly ID3D11VertexShader _cover;
    private readonly ID3D11PixelShader _copy;
    private readonly ID3D11SamplerState _smooth;
    private readonly ID3D11Buffer _place;
    private readonly ID3D11Texture2D _latest;
    private readonly ID3D11RenderTargetView _latestTarget;
    private readonly ConcurrentBag<Picture> _free = [];
    private readonly List<Picture> _all = [];
    private readonly Lock _segments = new();
    private readonly List<(VideoSegment Segment, TimeSpan End)> _past = [];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly AudioTimeline _sound = new(ProcessAudio.Rate, ProcessAudio.FrameBytes);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _running;
    private ID3D11Texture2D? _input;
    private ID3D11ShaderResourceView? _inputView;
    private VideoSegment? _recording, _replay;
    private string _recordingPath = "";
    private bool _hasPicture, _wantsReplay;

    public Recorder(nint window)
    {
        _window = window;
        var crop = WindowCapture.CropOf(window);
        (Width, Height) = CaptureFiles.VideoSize(crop.Width, crop.Height);
        try
        {
            var device = _capture.Device;
            _cover = device.CreateVertexShader(Compiler.Compile(Shader, "Cover", "copy.hlsl", "vs_5_0").Span);
            _copy = device.CreatePixelShader(Compiler.Compile(Shader, "Copy", "copy.hlsl", "ps_5_0").Span);
            _smooth = device.CreateSamplerState(new SamplerDescription
            {
                Filter = Filter.MinMagMipLinear, AddressU = TextureAddressMode.Clamp, AddressV = TextureAddressMode.Clamp, AddressW = TextureAddressMode.Clamp,
                ComparisonFunc = ComparisonFunction.Never, MaxLOD = float.MaxValue,
            });
            _place = device.CreateBuffer(new BufferDescription(16, BindFlags.ConstantBuffer));
            _latest = _capture.Texture(Width, Height, BindFlags.RenderTarget | BindFlags.ShaderResource);
            _latestTarget = device.CreateRenderTargetView(_latest);
            _capture.Start(window, crop, Draw);
        }
        catch { _capture.Dispose(); throw; }
        _running = Task.Factory.StartNew(Run, TaskCreationOptions.LongRunning);
    }

    public int Width { get; }
    public int Height { get; }
    public bool IsRecording => _recording is not null;

    /// <summary>null, solange noch nicht feststeht, ob Windows den Ton hergibt.</summary>
    public bool? HasSound { get; private set; }

    public string? Error { get; private set; }

    /// <summary>Hält die letzten 30 Sekunden bereit.</summary>
    public bool KeepsReplay
    {
        get => _wantsReplay;
        set
        {
            lock (_segments)
            {
                if (value == _wantsReplay) return;
                _wantsReplay = value;
                if (value) return; // Run legt das erste Stück an
                _replay?.End();
                _replay = null;
                _past.Clear();
            }
        }
    }

    public void Start(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var file = new FileStream(path + ".unfertig", FileMode.Create, FileAccess.ReadWrite);
        lock (_segments) (_recording, _recordingPath) = (new VideoSegment(Width, Height, _clock.Elapsed, file), path);
    }

    /// <returns>Das fertige Video.</returns>
    public async Task<string> FinishAsync()
    {
        VideoSegment segment;
        string path;
        lock (_segments)
        {
            (segment, path) = (_recording ?? throw new InvalidOperationException(), _recordingPath);
            PassSound(flush: true);
            segment.End();
            _recording = null;
        }
        try { await segment.Finished; }
        finally { await segment.Target.DisposeAsync(); }
        File.Move(path + ".unfertig", path);
        return path;
    }

    /// <summary>Schreibt die letzten 30 Sekunden in eine Datei. Die laufende Aufnahme geht weiter.</summary>
    public async Task SaveReplayAsync(string path)
    {
        VideoSegment[] parts;
        lock (_segments)
        {
            Rotate();
            parts = [.. _past.Select(p => p.Segment)];
        }
        if (parts.Length == 0) throw new IOException(T("Es ist noch nichts aufgezeichnet."));
        string folder = Directory.CreateTempSubdirectory("andromedock-").FullName;
        try
        {
            var film = new MediaComposition();
            foreach (var (part, i) in parts.Select((p, i) => (p, i)))
            {
                await part.Finished;
                string file = Path.Combine(folder, $"{i}.mp4");
                await File.WriteAllBytesAsync(file, ((MemoryStream)part.Target).ToArray());
                film.Clips.Add(await MediaClip.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(file)));
            }
            var surplus = TimeSpan.FromTicks(film.Clips.Sum(c => c.OriginalDuration.Ticks)) - ReplayLength;
            while (film.Clips.Count > 1 && surplus >= film.Clips[0].OriginalDuration)
            {
                surplus -= film.Clips[0].OriginalDuration;
                film.Clips.RemoveAt(0);
            }
            if (surplus > TimeSpan.Zero) film.Clips[0].TrimTimeFromStart = surplus;
            string target = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(target);
            var output = await (await StorageFolder.GetFolderFromPathAsync(target)).CreateFileAsync(Path.GetFileName(path));
            var failure = await film.RenderToFileAsync(output, MediaTrimmingPreference.Fast, VideoSegment.ProfileFor(Width, Height));
            if (failure != Windows.Media.Transcoding.TranscodeFailureReason.None)
            {
                await output.DeleteAsync();
                throw new IOException(F($"Windows kann kein Video schreiben: {failure}"));
            }
        }
        finally
        {
            try { Directory.Delete(folder, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // Windows räumt Temp selbst auf
        }
    }

    /// <summary>Eine laufende Aufnahme vorher mit FinishAsync abschließen.</summary>
    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        await _running;
        var open = new List<Task>();
        lock (_segments)
        {
            foreach (var segment in new[] { _recording, _replay }.OfType<VideoSegment>())
            {
                segment.End();
                open.Add(segment.Finished);
            }
            _past.Clear();
        }
        // Der Encoder liest noch aus unseren Texturen.
        try { await Task.WhenAll(open).WaitAsync(TimeSpan.FromSeconds(15)); }
        catch (Exception e) { Debug.WriteLine(e); } // die Fehler von Windows sind vielfältig, hier zählt nur noch das Aufräumen
        _capture.Stop();
        foreach (var picture in _all) { picture.Surface.Dispose(); picture.Texture.Dispose(); }
        foreach (IDisposable? part in new IDisposable?[] { _inputView, _input, _latestTarget, _latest, _place, _smooth, _copy, _cover }) part?.Dispose();
        _capture.Dispose();
    }

    private void Draw(ID3D11Texture2D picture, PixelRect crop)
    {
        var (device, context) = (_capture.Device, _capture.Context);
        if (_input is null || _input.Description.Width != crop.Width || _input.Description.Height != crop.Height)
        {
            _inputView?.Dispose();
            _input?.Dispose();
            _input = _capture.Texture(crop.Width, crop.Height, BindFlags.ShaderResource);
            _inputView = device.CreateShaderResourceView(_input);
        }
        context.CopySubresourceRegion(_input, 0, 0, 0, 0, picture, 0, new Box(crop.Left, crop.Top, 0, crop.Right, crop.Bottom, 1));
        // Ändert sich das Fenster mitten in der Aufnahme, bleibt die Größe des Videos und das Bild passt sich mittig ein.
        var area = new PixelRect(0, 0, Width, Height).Fit(crop.Width, crop.Height);
        context.UpdateSubresource(new float[] { area.Left, area.Top, area.Width, area.Height }, _place);
        context.ClearRenderTargetView(_latestTarget, new Color4(0, 0, 0, 1));
        context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        context.RSSetViewport(area.Left, area.Top, area.Width, area.Height);
        context.OMSetRenderTargets(_latestTarget);
        context.VSSetShader(_cover);
        context.PSSetShader(_copy);
        context.PSSetSampler(0, _smooth);
        context.PSSetConstantBuffer(0, _place);
        context.PSSetShaderResource(0, _inputView!);
        context.Draw(3, 0);
        context.PSUnsetShaderResource(0);
        context.OMSetRenderTargets((ID3D11RenderTargetView)null!);
        _hasPicture = true;
    }

    /// <summary>Taktgeber: Windows liefert nur bei Änderungen ein Bild, ein Video braucht sie gleichmäßig.</summary>
    private void Run()
    {
        _ = timeBeginPeriod(1);
        ProcessAudio? sound = null;
        try
        {
            sound = ProcessAudio.StartAsync(EmulatorWindow.ProcessOf(_window)).GetAwaiter().GetResult();
            HasSound = sound is not null;
            long next = 0;
            var measured = TimeSpan.Zero;
            while (!_stop.IsCancellationRequested)
            {
                var now = _clock.Elapsed;
                long current = (long)(now.TotalSeconds * VideoSegment.Fps);
                if (current < next) { Thread.Sleep(1); continue; }
                next = current + 1;
                if (now - measured > TimeSpan.FromMilliseconds(250) && !EmulatorWindow.IsMinimized(_window))
                {
                    measured = now;
                    _capture.Use(WindowCapture.CropOf(_window));
                }
                if (sound is not null) _sound.Add(sound.Read());
                lock (_segments)
                {
                    if (_wantsReplay && _hasPicture && (_replay is null || now - _replay.Start >= ReplayLength)) Rotate();
                    PassSound(flush: false);
                    foreach (var segment in new[] { _recording, _replay }.OfType<VideoSegment>())
                        if (now >= segment.Start && !segment.IsBehind && TakePicture() is { } picture) segment.AddPicture(picture.Surface, now, () => _free.Add(picture));
                }
                Error = _capture.Error ?? _recording?.Finished.Exception?.GetBaseException().Message ?? _replay?.Finished.Exception?.GetBaseException().Message;
            }
        }
        catch (Exception e) when (e is COMException or SharpGen.Runtime.SharpGenException or InvalidCastException) { Error = e.Message; }
        finally
        {
            sound?.Dispose();
            _ = timeEndPeriod(1);
        }
    }

    private void PassSound(bool flush)
    {
        var (first, data) = _sound.Take(_clock.Elapsed, flush);
        if (data.Length == 0) return;
        _recording?.AddSound(first, data);
        _replay?.AddSound(first, data);
    }

    /// <summary>Schließt das laufende Stück ab und beginnt ein neues. Nur innerhalb von _segments.</summary>
    private void Rotate()
    {
        PassSound(flush: true);
        var now = _clock.Elapsed;
        if (_replay is { } old)
        {
            old.End();
            _past.Add((old, now));
        }
        _replay = _wantsReplay ? new VideoSegment(Width, Height, now, new MemoryStream()) : null;
        while (_past.Count > 0 && now - _past[0].End > ReplayLength) _past.RemoveAt(0);
    }

    private Picture? TakePicture()
    {
        lock (_capture.Lock)
        {
            if (!_free.TryTake(out var picture))
            {
                if (_all.Count >= MaxPictures) return null; // der Encoder kommt nicht nach, ein Bild auslassen
                var texture = _capture.Texture(Width, Height, BindFlags.RenderTarget | BindFlags.ShaderResource);
                using var surface = texture.QueryInterface<IDXGISurface>();
                Marshal.ThrowExceptionForHR(CreateDirect3D11SurfaceFromDXGISurface(surface.NativePointer, out nint shared));
                try { picture = new Picture(texture, MarshalInspectable<IDirect3DSurface>.FromAbi(shared)); }
                finally { Marshal.Release(shared); }
                _all.Add(picture);
            }
            _capture.Context.CopyResource(picture.Texture, _latest);
            return picture;
        }
    }

    [DllImport("d3d11.dll")] private static extern int CreateDirect3D11SurfaceFromDXGISurface(nint dxgi, out nint surface);
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint milliseconds);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint milliseconds);
}
