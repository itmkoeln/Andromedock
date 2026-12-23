using System.Runtime.InteropServices;

namespace Andromedock.App;

/// <summary>Nimmt nur den Ton eines Prozesses auf, hier des Emulators. Musik, Discord und Mikrofon sind nicht dabei.</summary>
internal sealed class ProcessAudio : IDisposable
{
    public const int Rate = 48000, Channels = 2, FrameBytes = Channels * 2;
    private const int Silent = 2;
    private readonly IAudioClient _client;
    private readonly IAudioCaptureClient _capture;

    private ProcessAudio(IAudioClient client)
    {
        _client = client;
        const uint loopback = 0x00020000, convert = 0x80000000, goodConversion = 0x08000000;
        var format = new WaveFormat { Tag = 1, Channels = Channels, Rate = Rate, BytesPerSecond = Rate * FrameBytes, BlockAlign = FrameBytes, Bits = 16 };
        Marshal.ThrowExceptionForHR(client.Initialize(0, loopback | convert | goodConversion, 2_000_000, 0, ref format, 0));
        var id = typeof(IAudioCaptureClient).GUID;
        Marshal.ThrowExceptionForHR(client.GetService(ref id, out object service));
        _capture = (IAudioCaptureClient)service;
        Marshal.ThrowExceptionForHR(client.Start());
    }

    /// <summary>Nicht aus dem Thread der Oberfläche aufrufen.</summary>
    /// <returns>null, wenn Windows den Ton nicht hergibt. Das Video entsteht dann ohne.</returns>
    public static async Task<ProcessAudio?> StartAsync(int processId)
    {
        var parameters = new ActivationParameters { Type = 1, ProcessId = processId, Mode = 0 }; // samt Unterprozessen
        nint data = Marshal.AllocHGlobal(Marshal.SizeOf<ActivationParameters>());
        try
        {
            Marshal.StructureToPtr(parameters, data, false);
            var blob = new Blob { Type = 65, Size = Marshal.SizeOf<ActivationParameters>(), Data = data };
            var id = typeof(IAudioClient).GUID;
            var done = new Completion();
            Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback", ref id, ref blob, done, out _));
            return new ProcessAudio((IAudioClient)await done.Result.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        catch (Exception e) when (e is COMException or InvalidCastException or TimeoutException or NotImplementedException or ArgumentException or UnauthorizedAccessException or EntryPointNotFoundException)
        {
            System.Diagnostics.Debug.WriteLine(e);
            return null;
        }
        finally { Marshal.FreeHGlobal(data); }
    }

    /// <summary>Alles, was seit dem letzten Aufruf kam.</summary>
    public byte[] Read()
    {
        var result = new List<byte>();
        while (_capture.GetNextPacketSize(out uint size) == 0 && size > 0)
        {
            if (_capture.GetBuffer(out nint data, out uint frames, out uint flags, out _, out _) != 0) break;
            byte[] part = new byte[frames * FrameBytes];
            if ((flags & Silent) == 0) Marshal.Copy(data, part, 0, part.Length);
            result.AddRange(part);
            _capture.ReleaseBuffer(frames);
        }
        return [.. result];
    }

    public void Dispose()
    {
        _client.Stop();
        Marshal.ReleaseComObject(_capture);
        Marshal.ReleaseComObject(_client);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ActivationParameters { public int Type, ProcessId, Mode; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob
    {
        public ushort Type, Reserved1, Reserved2, Reserved3;
        public int Size;
        public nint Data;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public short Tag, Channels;
        public int Rate, BytesPerSecond;
        public short BlockAlign, Bits, Extra;
    }

    [ClassInterface(ClassInterfaceType.None)]
    private sealed class Completion : ICompletionHandler, IAgileObject
    {
        public TaskCompletionSource<object> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ActivateCompleted(IAsyncOperation operation)
        {
            int error = operation.GetActivateResult(out int result, out object client);
            if (error == 0 && result == 0) Result.TrySetResult(client);
            else Result.TrySetException(Marshal.GetExceptionForHR(error != 0 ? error : result)!);
        }
    }

    [ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAgileObject;

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICompletionHandler { void ActivateCompleted(IAsyncOperation operation); }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAsyncOperation { [PreserveSig] int GetActivateResult(out int result, [MarshalAs(UnmanagedType.IUnknown)] out object client); }

    // Nicht benutzte Methoden stehen nur für die richtige Reihenfolge in der COM-Tabelle.

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int share, uint flags, long buffer, long period, ref WaveFormat format, nint session);
        void GetBufferSize(out uint frames);
        void GetStreamLatency(out long latency);
        void GetCurrentPadding(out uint frames);
        void IsFormatSupported(int share, nint format, out nint closest);
        void GetMixFormat(out nint format);
        void GetDevicePeriod(out long usual, out long minimum);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        void Reset();
        void SetEventHandle(nint handle);
        [PreserveSig] int GetService(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out nint data, out uint frames, out uint flags, out ulong position, out ulong time);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }

    [DllImport("mmdevapi.dll", CharSet = CharSet.Unicode)]
    private static extern int ActivateAudioInterfaceAsync(string device, ref Guid id, ref Blob parameters, ICompletionHandler done, out IAsyncOperation operation);
}
