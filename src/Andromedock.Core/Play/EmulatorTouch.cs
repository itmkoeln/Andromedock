using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;

namespace Andromedock.Core.Play;

/// <param name="X">Bildpunkt von links auf dem Android-Bildschirm.</param>
/// <param name="Finger">Kennung des Fingers. Mehrere können gleichzeitig aufliegen.</param>
/// <param name="Down">false hebt den Finger ab.</param>
public readonly record struct Contact(int X, int Y, int Finger, bool Down);

/// <summary>
/// Schickt Berührungen über die gRPC-Schnittstelle des Emulators, nur auf diesem PC. Über adb dauerte jede ein Vielfaches,
/// und mehrere Finger zugleich gingen nicht. Für diesen einen Aufruf lohnt keine gRPC-Bibliothek.
/// </summary>
internal sealed class EmulatorTouch : IDisposable
{
    private const string Service = "/android.emulation.control.EmulatorController/sendTouch";
    private readonly HttpClient _http;

    public EmulatorTouch(int port, string? token)
    {
        _http = new HttpClient(new SocketsHttpHandler { UseProxy = false, EnableMultipleHttp2Connections = false })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{port}"),
            Timeout = TimeSpan.FromSeconds(2),
            DefaultRequestVersion = HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact,
        };
        if (token is not null) _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        _http.DefaultRequestHeaders.TE.ParseAdd("trailers");
    }

    /// <summary>Der Emulator legt Port und Schlüssel in einer Datei ab, die nur der eigene Benutzer lesen kann.</summary>
    /// <returns>null, wenn die Datei fehlt oder unvollständig ist.</returns>
    public static EmulatorTouch? Open(string file)
    {
        try
        {
            var values = File.ReadAllLines(file).Select(l => l.Split('=', 2)).Where(p => p.Length == 2).DistinctBy(p => p[0]).ToDictionary(p => p[0].Trim(), p => p[1].Trim());
            return values.TryGetValue("grpc.port", out string? text) && int.TryParse(text, out int port) && values.TryGetValue("grpc.token", out string? token)
                ? new EmulatorTouch(port, token) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <returns>null bei Erfolg, sonst der Grund.</returns>
    public async Task<string?> SendAsync(params Contact[] touches)
    {
        using var content = new ByteArrayContent(Encode(touches));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/grpc");
        try
        {
            using var response = await _http.PostAsync(Service, content);
            await response.Content.CopyToAsync(Stream.Null);
            string status = Value(response.TrailingHeaders, "grpc-status") ?? Value(response.Headers, "grpc-status") ?? $"HTTP {(int)response.StatusCode}";
            return status == "0" ? null : $"{status} {Value(response.TrailingHeaders, "grpc-message") ?? Value(response.Headers, "grpc-message")}".Trim();
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException) { return e.Message; }

        static string? Value(HttpHeaders headers, string name) => headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;
    }

    /// <summary>gRPC-Rahmen um die Nachricht TouchEvent { repeated Touch touches = 1; }.</summary>
    internal static byte[] Encode(IEnumerable<Contact> touches)
    {
        var message = new List<byte>();
        foreach (var touch in touches)
        {
            var body = new List<byte>();
            Field(1, touch.X);
            Field(2, touch.Y);
            Field(3, touch.Finger);
            Field(4, touch.Down ? 1024 : 0); // Druck 0 heißt: abgehoben
            message.Add(0x0A);
            Varint(message, (uint)body.Count);
            message.AddRange(body);

            void Field(int number, int value)
            {
                body.Add((byte)(number << 3));
                Varint(body, (uint)Math.Max(0, value));
            }
        }
        byte[] frame = new byte[5 + message.Count];
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(1), (uint)message.Count);
        message.CopyTo(frame, 5);
        return frame;

        static void Varint(List<byte> target, uint value)
        {
            for (; value >= 0x80; value >>= 7) target.Add((byte)(value | 0x80));
            target.Add((byte)value);
        }
    }

    public void Dispose() => _http.Dispose();
}
