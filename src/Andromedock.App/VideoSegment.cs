using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Channels;
using Andromedock.Core.Play;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;

namespace Andromedock.App;

/// <summary>Ein Stück Video mit Ton. Windows schreibt es mit dem Encoder der Grafikkarte als MP4, notfalls mit dem Prozessor.</summary>
internal sealed class VideoSegment
{
    public const int Fps = 60;
    private const int MaxWaiting = 12;
    private readonly Channel<MediaStreamSample> _video = Channel.CreateUnbounded<MediaStreamSample>(), _audio = Channel.CreateUnbounded<MediaStreamSample>();
    private readonly VideoStreamDescriptor _videoTrack;

    /// <param name="start">Zeit der Aufnahme, bei der dieses Stück beginnt.</param>
    /// <param name="target">Speicher oder Datei. Wird nach dem Ende nicht geschlossen.</param>
    public VideoSegment(int width, int height, TimeSpan start, Stream target)
    {
        (Start, Target) = (start, target);
        var picture = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)width, (uint)height);
        (picture.FrameRate.Numerator, picture.FrameRate.Denominator) = (Fps, 1);
        _videoTrack = new VideoStreamDescriptor(picture);
        var source = new MediaStreamSource(_videoTrack, new AudioStreamDescriptor(AudioEncodingProperties.CreatePcm(ProcessAudio.Rate, ProcessAudio.Channels, 16)))
        {
            BufferTime = TimeSpan.Zero,
        };
        source.Starting += (_, e) => e.Request.SetActualStartPosition(TimeSpan.Zero);
        source.SampleRequested += OnSampleRequested;
        Finished = Task.Run(() => EncodeAsync(source, ProfileFor(width, height), target));
    }

    public TimeSpan Start { get; }
    public Stream Target { get; }
    public Task Finished { get; }
    public bool IsBehind => _video.Reader.Count >= MaxWaiting;

    public static MediaEncodingProfile ProfileFor(int width, int height)
    {
        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
        (profile.Video.Width, profile.Video.Height, profile.Video.Bitrate) = ((uint)width, (uint)height, CaptureFiles.Bitrate(width, height, Fps));
        (profile.Video.FrameRate.Numerator, profile.Video.FrameRate.Denominator) = (Fps, 1);
        profile.Audio = AudioEncodingProperties.CreateAac(ProcessAudio.Rate, ProcessAudio.Channels, 192_000);
        return profile;
    }

    /// <param name="processed">Danach darf das Bild wieder überschrieben werden.</param>
    public void AddPicture(IDirect3DSurface surface, TimeSpan time, Action processed)
    {
        var sample = MediaStreamSample.CreateFromDirect3D11Surface(surface, time - Start);
        sample.Duration = TimeSpan.FromSeconds(1.0 / Fps);
        sample.Processed += (_, _) => processed();
        if (!_video.Writer.TryWrite(sample)) processed();
    }

    /// <param name="first">Stelle des ersten Abtastwerts seit Beginn der ganzen Aufnahme.</param>
    public void AddSound(long first, byte[] data)
    {
        long begin = (long)(Start.TotalSeconds * ProcessAudio.Rate);
        int skip = (int)Math.Clamp((begin - first) * ProcessAudio.FrameBytes, 0, data.Length);
        if (skip == data.Length) return;
        var time = TimeSpan.FromSeconds((Math.Max(first, begin) - begin) / (double)ProcessAudio.Rate);
        var sample = MediaStreamSample.CreateFromBuffer(data.AsBuffer(skip, data.Length - skip), time);
        sample.Duration = TimeSpan.FromSeconds((data.Length - skip) / (double)(ProcessAudio.Rate * ProcessAudio.FrameBytes));
        sample.KeyFrame = true;
        _audio.Writer.TryWrite(sample);
    }

    public void End()
    {
        _video.Writer.TryComplete();
        _audio.Writer.TryComplete();
    }

    private async void OnSampleRequested(MediaStreamSource source, MediaStreamSourceSampleRequestedEventArgs e)
    {
        var request = e.Request;
        var reader = (request.StreamDescriptor is VideoStreamDescriptor ? _video : _audio).Reader;
        if (reader.TryRead(out var ready)) { request.Sample = ready; return; }
        var deferral = request.GetDeferral();
        // Ohne Sample ist die Spur zu Ende.
        if (await reader.WaitToReadAsync() && reader.TryRead(out var next)) request.Sample = next;
        deferral.Complete();
    }

    private static async Task EncodeAsync(MediaStreamSource source, MediaEncodingProfile profile, Stream target)
    {
        var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = true };
        var plan = await transcoder.PrepareMediaStreamSourceTranscodeAsync(source, target.AsRandomAccessStream(), profile);
        if (!plan.CanTranscode) throw new IOException(F($"Windows kann kein Video schreiben: {plan.FailureReason}"));
        await plan.TranscodeAsync();
        await target.FlushAsync();
    }
}
