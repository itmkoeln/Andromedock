using System.Buffers.Binary;

namespace Andromedock.Core.Apk;

/// <summary>Prüft, ob eine 64-Bit-Bibliothek auf Systemen mit 16-KB-Speicherseiten ladbar ist.</summary>
internal static class ElfAlignment
{
    public const int HeaderBytes = 64 * 1024;
    private const ulong RequiredAlignment = 16 * 1024;

    /// <returns>null, wenn der Anfang keine auswertbare 64-Bit-ELF-Datei ist.</returns>
    public static bool? Supports16KbPages(ReadOnlySpan<byte> head)
    {
        if (head.Length < 64 || !head[..4].SequenceEqual("\u007fELF"u8) || head[4] != 2 || head[5] != 1) return null;
        ulong table = BinaryPrimitives.ReadUInt64LittleEndian(head[32..]);
        int stride = BinaryPrimitives.ReadUInt16LittleEndian(head[54..]);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(head[56..]);
        if (stride < 56 || count == 0 || table > (ulong)head.Length || table + (ulong)(stride * (long)count) > (ulong)head.Length) return null;

        for (int i = 0; i < count; i++)
        {
            var program = head[((int)table + i * stride)..];
            bool load = BinaryPrimitives.ReadUInt32LittleEndian(program) == 1;
            if (load && BinaryPrimitives.ReadUInt64LittleEndian(program[48..]) < RequiredAlignment) return false;
        }
        return true;
    }
}
