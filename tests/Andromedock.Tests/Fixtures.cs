using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Andromedock.Tests;

/// <summary>Baut kleine, aber echte Android-Dateien im Speicher, damit kein fremdes APK im Repo liegt.</summary>
internal static class Fixtures
{
    public const uint Label = 0x01010001, IconAttr = 0x01010002, Name = 0x01010003, Orientation = 0x0101001E,
        MinSdk = 0x0101020C, VersionCode = 0x0101021B, VersionName = 0x0101021C, TargetSdk = 0x01010270;

    public static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    public sealed record Attr(uint Id, string Name, byte Type, uint Data, string? Text = null);
    public sealed record Node(string Name, Attr[] Attrs, params Node[] Children);

    public static Attr Str(uint id, string value, string name = "") => new(id, name, 0x03, 0, value);
    public static Attr Num(uint id, int value) => new(id, "", 0x10, (uint)value);
    public static Attr Ref(uint id, uint value) => new(id, "", 0x01, value);

    public static Node Manifest(string package = "de.beispiel.app", int min = 26, int target = 36, string? split = null,
        int? orientation = null, Attr? label = null, Attr? icon = null)
    {
        Attr[] root = [Str(0, package, "package"), Num(VersionCode, 42), Str(VersionName, "1.2.3")];
        if (split is not null) root = [.. root, Str(0, split, "split")];
        Attr[] activity = [Str(Name, ".Start")];
        if (orientation is { } o) activity = [.. activity, Num(Orientation, o)];
        Attr[] app = [label ?? Str(Label, "Beispiel")];
        if (icon is not null) app = [.. app, icon];
        return new Node("manifest", root,
            new Node("uses-sdk", [Num(MinSdk, min), Num(TargetSdk, target)]),
            new Node("application", app, new Node("activity", activity, new Node("intent-filter", [],
                new Node("action", [Str(Name, "android.intent.action.MAIN")]),
                new Node("category", [Str(Name, "android.intent.category.LAUNCHER")])))));
    }

    public static byte[] Axml(Node root, bool utf8 = true)
    {
        var ids = new List<uint>();
        Visit(root, n => { foreach (var a in n.Attrs) if (a.Id != 0 && !ids.Contains(a.Id)) ids.Add(a.Id); });
        // Attributnamen mit Kennung bleiben leer, wie nach einem Obfuskator.
        var strings = ids.Select(_ => "").ToList();
        uint Intern(string s)
        {
            int i = strings.FindIndex(ids.Count, x => x == s);
            if (i < 0) { i = strings.Count; strings.Add(s); }
            return (uint)i;
        }

        var body = new MemoryStream();
        Write(root);
        byte[] pool = Pool(strings, utf8);
        byte[] map = Chunk(0x0180, [], [.. ids.SelectMany(U32)]);
        return Chunk(0x0003, [], [.. pool, .. map, .. body.ToArray()]);

        void Write(Node node)
        {
            uint name = Intern(node.Name);
            var attrs = node.Attrs.SelectMany(a =>
            {
                uint raw = a.Text is null ? 0xFFFFFFFF : Intern(a.Text);
                uint key = a.Id != 0 ? (uint)ids.IndexOf(a.Id) : Intern(a.Name);
                return (byte[])[.. U32(0xFFFFFFFF), .. U32(key), .. U32(raw), 8, 0, 0, a.Type, .. U32(a.Text is null ? a.Data : raw)];
            }).ToArray();
            byte[] line = [.. U32(1), .. U32(0xFFFFFFFF)];
            body.Write(Chunk(0x0102, line, [.. U32(0xFFFFFFFF), .. U32(name), .. U16(20), .. U16(20),
                .. U16(node.Attrs.Length), .. U16(0), .. U16(0), .. U16(0), .. attrs]));
            foreach (var child in node.Children) Write(child);
            body.Write(Chunk(0x0103, line, [.. U32(0xFFFFFFFF), .. U32(name)]));
        }
    }

    public sealed record Resource(byte Type, string Text, string Language = "", ushort Density = 0, uint Reference = 0, bool Compact = false);

    /// <summary>Jede Ressource bekommt Eintrag 0 ihres Typs, also die Kennung 0x7fTT0000.</summary>
    public static byte[] Table(params Resource[] resources)
    {
        var strings = resources.Select(r => r.Text).ToList();
        var types = resources.SelectMany((r, i) =>
        {
            byte[] config = new byte[32];
            config[0] = 32;
            Encoding.ASCII.GetBytes(r.Language).CopyTo(config, 8);
            BinaryPrimitives.WriteUInt16LittleEndian(config.AsSpan(14), r.Density);
            byte type = r.Reference != 0 ? (byte)1 : (byte)3;
            uint data = r.Reference != 0 ? r.Reference : (uint)i;
            byte[] entry = r.Compact
                ? [.. U16(0), .. U16(0x0008 | type << 8), .. U32(data)]
                : [.. U16(8), .. U16(0), .. U32(0), .. U16(8), 0, type, .. U32(data)];
            const int header = 20 + 32;
            return Chunk(0x0201, [r.Type, 0, .. U16(0), .. U32(1), .. U32(header + 4), .. config], [.. U32(0), .. entry]);
        }).ToArray();
        byte[] packageHeader = [.. U32(0x7F), .. new byte[256], .. new byte[20]];
        byte[] package = Chunk(0x0200, packageHeader, types);
        return Chunk(0x0002, U32(1), [.. Pool(strings, false), .. package]);
    }

    public static byte[] Elf(ulong alignment)
    {
        var elf = new byte[64 + 56];
        "\u007fELF"u8.CopyTo(elf);
        (elf[4], elf[5]) = (2, 1);
        BinaryPrimitives.WriteUInt64LittleEndian(elf.AsSpan(32), 64);
        BinaryPrimitives.WriteUInt16LittleEndian(elf.AsSpan(54), 56);
        BinaryPrimitives.WriteUInt16LittleEndian(elf.AsSpan(56), 1);
        elf[64] = 1;
        BinaryPrimitives.WriteUInt64LittleEndian(elf.AsSpan(64 + 48), alignment);
        return elf;
    }

    public static byte[] Zip(params (string Name, byte[] Data)[] files)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
            foreach (var (name, data) in files)
                using (var entry = zip.CreateEntry(name).Open()) entry.Write(data);
        return stream.ToArray();
    }

    private static byte[] Pool(List<string> strings, bool utf8)
    {
        var data = new MemoryStream();
        var offsets = new List<byte>();
        foreach (string s in strings)
        {
            offsets.AddRange(U32((uint)data.Length));
            byte[] text = utf8 ? Encoding.UTF8.GetBytes(s) : Encoding.Unicode.GetBytes(s);
            data.Write(utf8 ? [(byte)s.Length, (byte)text.Length, .. text, 0] : [.. U16(s.Length), .. text, 0, 0]);
        }
        while (data.Length % 4 != 0) data.WriteByte(0);
        return Chunk(0x0001, [.. U32((uint)strings.Count), .. U32(0), .. U32(utf8 ? 0x100u : 0),
            .. U32((uint)(28 + offsets.Count)), .. U32(0)], [.. offsets, .. data.ToArray()]);
    }

    private static byte[] Chunk(int type, byte[] header, byte[] body)
        => [.. U16(type), .. U16(8 + header.Length), .. U32((uint)(8 + header.Length + body.Length)), .. header, .. body];

    private static void Visit(Node node, Action<Node> action) { action(node); foreach (var c in node.Children) Visit(c, action); }
    private static byte[] U16(int v) => [(byte)v, (byte)(v >> 8)];
    private static byte[] U32(uint v) => [(byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24)];
}

/// <summary>Beantwortet Anfragen aus dem Speicher, samt Fortsetzen und Verbindungsabbruch.</summary>
internal sealed class FakeServer(Dictionary<string, byte[]> files) : HttpMessageHandler
{
    public int? BreakAfter { get; set; }
    public bool Resumed { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        if (!files.TryGetValue(request.RequestUri!.AbsolutePath, out byte[]? data)) return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
        int from = (int)(request.Headers.Range?.Ranges.First().From ?? 0);
        Resumed |= from > 0;
        data = data[from..];
        if (BreakAfter is { } limit && data.Length > limit) data = data[..limit];
        return Task.FromResult(new HttpResponseMessage(from > 0 ? System.Net.HttpStatusCode.PartialContent : System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(data) });
    }
}
