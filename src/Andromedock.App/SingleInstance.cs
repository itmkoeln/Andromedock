using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Andromedock.App;

/// <summary>
/// Hält Andromedock auf ein Fenster begrenzt. Zwei Instanzen würden sich denselben Emulator streitig machen.
/// Ein zweiter Aufruf, etwa über eine Verknüpfung, reicht seinen Wunsch an das offene Fenster weiter.
/// </summary>
internal static class SingleInstance
{
    private const int MaxMessage = 32 * 1024;
    private static readonly string PipeName = $"Andromedock-{Environment.UserName}-{Process.GetCurrentProcess().SessionId}";
    private static Mutex? _mutex;

    /// <returns>false, wenn schon ein Fenster offen ist und den Aufruf übernommen hat.</returns>
    public static bool TryStart(string[] args)
    {
        _mutex = new Mutex(true, @"Local\Andromedock.SingleInstance", out bool first);
        if (first) return true;
        try
        {
            _ = AllowSetForegroundWindow(-1);
            string[] absolute = [.. args.Select(a => File.Exists(a) ? Path.GetFullPath(a) : a)];
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(3000);
            JsonSerializer.Serialize(pipe, absolute);
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException) { }
        return false;
    }

    /// <summary>Vor einem Neustart, sonst hielte sich die neue Instanz für die zweite.</summary>
    public static void Release()
    {
        _mutex?.Dispose();
        _mutex = null;
    }

    public static async Task ListenAsync(Action<string[]> received)
    {
        var buffer = new byte[MaxMessage];
        while (true)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync();
                int length = await pipe.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false);
                received(JsonSerializer.Deserialize<string[]>(buffer.AsSpan(0, length)) ?? []);
            }
            catch (Exception e) when (e is IOException or JsonException) { await Task.Delay(500); }
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int processId);
}
