using System.Buffers.Binary;
using System.Text;

namespace Andromedock.Core.Play;

/// <summary>
/// Die Platten von Android speichern nur, was sich gegenüber einer Vorlage geändert hat, und nennen diese mit vollem Pfad.
/// In einem anderen Ordner oder auf einem anderen PC stimmt der nicht mehr.
/// </summary>
internal static class Qcow2
{
    private const uint Magic = 0x514649FB; // "QFI" und 0xFB
    private const ulong ExternalData = 4;
    private const int MaxName = 1023;

    /// <returns>null, wenn es keine solche Platte ist oder sie ohne Vorlage auskommt.</returns>
    public static string? BackingOf(string file)
    {
        using var disk = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        return ReadHeader(disk) is { Length: > 0 } header ? ReadName(disk, header) : null;
    }

    /// <summary>Die Platte läge woanders, etwa in einer beliebigen Datei dieses PCs.</summary>
    public static bool HasExternalData(string file)
    {
        using var disk = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        Span<byte> header = stackalloc byte[80];
        return disk.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length
            && BinaryPrimitives.ReadUInt32BigEndian(header) == Magic && BinaryPrimitives.ReadUInt32BigEndian(header[4..]) >= 3
            && (BinaryPrimitives.ReadUInt64BigEndian(header[72..]) & ExternalData) != 0;
    }

    /// <summary>Trägt einen anderen Pfad ein. Der Inhalt der Platte bleibt unberührt.</summary>
    public static void SetBacking(string file, string path)
    {
        using var disk = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        if (ReadHeader(disk) is not { Length: > 0 } header) throw new InvalidDataException(file);
        byte[] name = Encoding.UTF8.GetBytes(path);
        // Der Name steht als Letztes im ersten Block, dahinter ist dort nichts mehr.
        if (name.Length > MaxName || header.Offset + name.Length > 1L << header.ClusterBits) throw new PathTooLongException(path);
        disk.Position = header.Offset;
        disk.Write(name);
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, name.Length);
        disk.Position = 16;
        disk.Write(length);
        disk.Flush(flushToDisk: true);
    }

    private static string ReadName(FileStream disk, Header header)
    {
        if (header.Length > MaxName) throw new InvalidDataException(disk.Name);
        byte[] name = new byte[header.Length];
        disk.Position = header.Offset;
        disk.ReadExactly(name);
        return Encoding.UTF8.GetString(name);
    }

    private static Header? ReadHeader(FileStream disk)
    {
        Span<byte> start = stackalloc byte[24];
        if (disk.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) < start.Length || BinaryPrimitives.ReadUInt32BigEndian(start) != Magic) return null;
        var header = new Header((long)BinaryPrimitives.ReadUInt64BigEndian(start[8..]), (int)BinaryPrimitives.ReadUInt32BigEndian(start[16..]), (int)BinaryPrimitives.ReadUInt32BigEndian(start[20..]));
        if (header.Offset == 0 || header.Length == 0) return null;
        return header is { Offset: > 0, Length: > 0, ClusterBits: >= 9 and <= 21 } ? header : throw new InvalidDataException(disk.Name);
    }

    private sealed record Header(long Offset, int Length, int ClusterBits);
}
