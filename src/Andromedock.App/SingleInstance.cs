using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Andromedock.App;

/// <summary>
/// Hält Andromedock auf ein Fenster begrenzt, dazu höchstens ein zweites für eine andere Person. Nie benutzen beide dasselbe Android.
/// Ein weiterer Aufruf, etwa über eine Verknüpfung, reicht seinen Wunsch an das offene Fenster weiter.
/// </summary>
internal static class SingleInstance
{
    private const int MaxMessage = 32 * 1024;
    private static bool _second;
    private static Mutex? _mutex, _person;

    private static string PipeName => $"Andromedock-{Environment.UserName}-{Process.GetCurrentProcess().SessionId}{(_second ? "-2" : "")}";
    private static string NameOf(bool second) => @"Local\Andromedock.SingleInstance" + (second ? ".2" : "");

    public static bool IsSecond => _second;

    /// <summary>Das jeweils andere der beiden Fenster ist offen.</summary>
    public static bool IsOtherOpen => Exists(NameOf(!_second));

    /// <summary>Diese Person spielt gerade in einem der Fenster.</summary>
    public static bool IsPlaying(string person) => Exists(PersonName(person));

    /// <returns>false, wenn sie schon im anderen Fenster spielt.</returns>
    public static bool TryTakePerson(string person)
    {
        _person = new Mutex(true, PersonName(person), out bool first);
        if (!first) { _person.Dispose(); _person = null; }
        return first;
    }

    private static string PersonName(string person) => @"Local\Andromedock.Person." + person;

    private static bool Exists(string name)
    {
        if (!Mutex.TryOpenExisting(name, out var mutex)) return false;
        mutex.Dispose();
        return true;
    }

    /// <returns>false, wenn schon ein Fenster offen ist und den Aufruf übernommen hat.</returns>
    public static bool TryStart(string[] args, bool second)
    {
        _second = second;
        _mutex = new Mutex(true, NameOf(second), out bool first);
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
        _person?.Dispose();
        (_mutex, _person) = (null, null);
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
