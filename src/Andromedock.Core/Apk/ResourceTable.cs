using System.Buffers.Binary;

namespace Andromedock.Core.Apk;

/// <summary>
/// Löst Verweise wie @0x7f010001 über resources.arsc auf. Merkt sich nur die Lage der Typblöcke
/// und liest Einträge bei Bedarf, damit große Tabellen wenig Speicher kosten.
/// </summary>
internal sealed class ResourceTable
{
    private const ushort TableType = 0x0002, PackageType = 0x0200, TypeType = 0x0201;
    private const ushort AnyDpi = 0xFFFE, NoDpi = 0xFFFF;
    private const int MaxReferences = 64;

    private readonly record struct Config(string Language, string Country, ushort Density, ushort Sdk, byte UiMode);
    private readonly record struct TypeChunk(int Start, Config Config);
    private readonly record struct Value(ResValueType Type, uint Data);

    private readonly byte[] _data;
    private readonly Dictionary<(uint Package, uint Type), List<TypeChunk>> _types = [];
    private StringPool _strings = StringPool.Empty;

    public ResourceTable(byte[] data)
    {
        _data = data;
        try { Index(); }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            throw new ApkFormatException(T("Beschädigte Ressourcentabelle."), e);
        }
    }

    /// <summary>Text in der bevorzugten Sprache, sonst in der Standardsprache der App.</summary>
    public string? ResolveString(uint reference, IReadOnlyList<string> languages)
        => Guard(() => Candidates(reference, c => TextScore(c, languages), []).FirstOrDefault());

    /// <summary>Dateipfade im APK, bestes Bild zuerst. XML-Icons (anydpi) kommen nach echten Bitmaps.</summary>
    public IReadOnlyList<string> ResolveFiles(uint reference)
        => Guard(() => Candidates(reference, ImageScore, []).Distinct().ToList()) ?? [];

    private static T? Guard<T>(Func<T?> read) where T : class
    {
        try { return read(); }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException) { return null; }
    }

    private void Index()
    {
        if (U16(0) != TableType) throw new ApkFormatException(T("Keine Android-Ressourcentabelle."));
        foreach (var (pos, type, _) in Chunks(U16(2), _data.Length))
        {
            if (type == StringPool.ChunkType && _strings.Count == 0) _strings = StringPool.Read(_data, pos);
            else if (type == PackageType) IndexPackage(pos);
        }
    }

    private void IndexPackage(int start)
    {
        uint package = U32(start + 8);
        foreach (var (pos, type, _) in Chunks(start + U16(start + 2), Math.Min(_data.Length, start + (long)U32(start + 4))))
        {
            if (type != TypeType) continue;
            var key = (package, (uint)_data[pos + 8]);
            if (!_types.TryGetValue(key, out var list)) _types[key] = list = [];
            list.Add(new TypeChunk(pos, ReadConfig(pos + 20)));
        }
    }

    private IEnumerable<(int Pos, ushort Type, uint Size)> Chunks(long pos, long end)
    {
        while (pos + 8 <= end)
        {
            uint size = U32((int)pos + 4);
            if (size < 8) yield break;
            yield return ((int)pos, U16((int)pos), size);
            pos += size;
        }
    }

    private Config ReadConfig(int at)
    {
        uint size = U32(at);
        if (size < 16) return new Config("", "", 0, 0, 0);
        return new Config(Code(at + 8), Code(at + 10), U16(at + 14),
            size >= 28 ? U16(at + 24) : (ushort)0, size >= 30 ? _data[at + 29] : (byte)0);

        // Dreibuchstabige Codes sind gepackt (oberstes Bit gesetzt); "?" passt nie auf eine Wunschsprache.
        string Code(int p) => _data[p] == 0 ? "" : (_data[p] & 0x80) != 0 ? "?" : $"{(char)_data[p]}{(char)_data[p + 1]}";
    }

    private IEnumerable<string> Candidates(uint reference, Func<Config, int> score, HashSet<uint> seen)
    {
        // Jede Ressource nur einmal: beendet Kreise und verhindert explodierende Verweisketten.
        if (seen.Count > MaxReferences || !seen.Add(reference)) yield break;
        uint entry = reference & 0xFFFF;
        if (!_types.TryGetValue((reference >> 24, reference >> 16 & 0xFF), out var chunks)) yield break;

        foreach (var chunk in chunks.OrderByDescending(c => score(c.Config)))
        {
            if (ReadEntry(chunk.Start, entry) is not { } value) continue;
            if (value.Type == ResValueType.String)
            {
                if (_strings[value.Data] is { } text) yield return text;
            }
            else if (value.Type is ResValueType.Reference or ResValueType.DynamicReference)
            {
                foreach (var nested in Candidates(value.Data, score, seen)) yield return nested;
            }
        }
    }

    private Value? ReadEntry(int start, uint index)
    {
        byte flags = _data[start + 9];
        uint count = U32(start + 12);
        int offsets = start + U16(start + 2);
        long offset = -1;

        if ((flags & 0x01) != 0) // dünn besetzt: Paare aus Index und Offset/4
        {
            for (int i = 0; i < count; i++)
            {
                if (U16(offsets + i * 4) != index) continue;
                offset = U16(offsets + i * 4 + 2) * 4L;
                break;
            }
        }
        else if (index < count)
        {
            if ((flags & 0x02) != 0) offset = U16(offsets + (int)index * 2) is var o and not 0xFFFF ? o * 4L : -1;
            else offset = U32(offsets + (int)index * 4) is var o and not 0xFFFFFFFF ? o : -1;
        }
        if (offset < 0) return null;

        int at = checked((int)(start + U32(start + 16) + offset));
        ushort entryFlags = U16(at + 2);
        if ((entryFlags & 0x0008) != 0) return new Value((ResValueType)(entryFlags >> 8), U32(at + 4)); // kompakt
        if ((entryFlags & 0x0001) != 0) return null; // Stil oder Array
        int valueAt = at + U16(at);
        return new Value((ResValueType)_data[valueAt + 3], U32(valueAt + 4));
    }

    private static int TextScore(Config c, IReadOnlyList<string> languages)
    {
        int score = 0;
        if (c.Language.Length > 0)
        {
            int rank = -1;
            for (int i = 0; i < languages.Count && rank < 0; i++)
                if (languages[i].Equals(c.Language, StringComparison.OrdinalIgnoreCase)) rank = i;
            score = rank >= 0 ? 1000 - rank * 10 : -1000;
            if (c.Country.Length > 0) score -= 5;
        }
        if (c.Density != 0) score -= 1;
        if (c.Sdk != 0) score -= 1;
        if (c.UiMode != 0) score -= 2;
        return score;
    }

    private static int ImageScore(Config c)
    {
        int density = c.Density switch { AnyDpi => 1, NoDpi => 2, 0 => 160, var d => d };
        return density * 10 - (c.Language.Length > 0 ? 5 : 0) - (c.UiMode != 0 ? 2 : 0);
    }

    private ushort U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(at));
    private uint U32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(_data.AsSpan(at));
}
