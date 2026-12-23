using System.Buffers.Binary;
using System.Text;

namespace Andromedock.Core.Apk;

/// <summary>Zeichenkettentabelle aus AXML und resources.arsc. Dekodiert erst beim Zugriff.</summary>
internal sealed class StringPool
{
    internal const ushort ChunkType = 0x0001;

    public static readonly StringPool Empty = new([], 0, 0, 0, 0, false);

    private readonly byte[] _data;
    private readonly int _offsets, _strings, _end;
    private readonly bool _utf8;

    public int Count { get; }

    private StringPool(byte[] data, int offsets, int strings, int end, int count, bool utf8)
        => (_data, _offsets, _strings, _end, Count, _utf8) = (data, offsets, strings, end, count, utf8);

    public static StringPool Read(byte[] data, int start)
    {
        var chunk = data.AsSpan(start);
        if (BinaryPrimitives.ReadUInt16LittleEndian(chunk) != ChunkType)
            throw new ApkFormatException(T("Beschädigte Zeichenkettentabelle."));

        int header = BinaryPrimitives.ReadUInt16LittleEndian(chunk[2..]);
        uint size = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(chunk[8..]);
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(chunk[16..]);
        uint strings = BinaryPrimitives.ReadUInt32LittleEndian(chunk[20..]);

        if (size > chunk.Length || header + count * 4L > size || strings > size)
            throw new ApkFormatException(T("Beschädigte Zeichenkettentabelle."));

        return new StringPool(data, start + header, start + (int)strings, start + (int)size,
            (int)count, (flags & 0x100) != 0);
    }

    public string? this[uint index]
    {
        get
        {
            if (index >= (uint)Count) return null;
            long at = _strings + (long)BinaryPrimitives.ReadUInt32LittleEndian(_data.AsSpan(_offsets + (int)index * 4));
            if (at >= _end) return null;
            var s = _data.AsSpan((int)at, _end - (int)at);

            if (_utf8)
            {
                s = s[(((s[0] & 0x80) != 0) ? 2 : 1)..]; // Länge in UTF-16-Einheiten, hier unnötig
                int bytes = s[0], skip = 1;
                if ((bytes & 0x80) != 0) (bytes, skip) = ((bytes & 0x7F) << 8 | s[1], 2);
                return Encoding.UTF8.GetString(s.Slice(skip, bytes));
            }

            int length = BinaryPrimitives.ReadUInt16LittleEndian(s), prefix = 2;
            if ((length & 0x8000) != 0)
                (length, prefix) = ((length & 0x7FFF) << 16 | BinaryPrimitives.ReadUInt16LittleEndian(s[2..]), 4);
            return Encoding.Unicode.GetString(s.Slice(prefix, checked(length * 2)));
        }
    }
}
