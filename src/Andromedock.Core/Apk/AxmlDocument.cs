using System.Buffers.Binary;

namespace Andromedock.Core.Apk;

internal enum ResValueType : byte
{
    Reference = 0x01, String = 0x03, DynamicReference = 0x07,
    IntDec = 0x10, IntHex = 0x11, IntBoolean = 0x12,
}

/// <summary>Feste Kennungen der Android-Attribute. Zuverlässiger als Namen, die Obfuskatoren leeren.</summary>
internal static class AndroidAttr
{
    public const uint Label = 0x01010001, Icon = 0x01010002, Name = 0x01010003, ScreenOrientation = 0x0101001E,
        Src = 0x01010119, Drawable = 0x01010199, TargetActivity = 0x01010202, MinSdkVersion = 0x0101020C,
        VersionCode = 0x0101021B, VersionName = 0x0101021C, TargetSdkVersion = 0x01010270, RoundIcon = 0x0101052C;
}

internal sealed record AxmlAttribute(uint ResourceId, string Name, ResValueType Type, uint Data, string? Text)
{
    public uint? Reference => Type is ResValueType.Reference or ResValueType.DynamicReference ? Data : null;
    public int? Int => Type is ResValueType.IntDec or ResValueType.IntHex ? (int)Data : null;
}

internal sealed class AxmlElement(string name)
{
    public string Name { get; } = name;
    public List<AxmlAttribute> Attributes { get; } = [];
    public List<AxmlElement> Children { get; } = [];

    public IEnumerable<AxmlElement> Elements(string name) => Children.Where(c => c.Name == name);
    public AxmlAttribute? Attr(uint resourceId) => Attributes.Find(a => a.ResourceId == resourceId);
    /// <summary>Für Attribute ohne Android-Kennung wie "package" oder "split".</summary>
    public AxmlAttribute? Attr(string name) => Attributes.Find(a => a.ResourceId == 0 && a.Name == name);
}

/// <summary>Liest das binäre XML, in dem Android Manifest und Icons speichert.</summary>
internal static class AxmlDocument
{
    private const ushort XmlType = 0x0003, StartElement = 0x0102, EndElement = 0x0103, ResourceMap = 0x0180;
    private const uint None = 0xFFFFFFFF;
    private const int MaxDepth = 256;

    public static AxmlElement Parse(byte[] data)
    {
        try { return ParseCore(data); }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            throw new ApkFormatException(T("Beschädigtes Android-XML."), e);
        }
    }

    private static AxmlElement ParseCore(byte[] data)
    {
        if (U16(0) != XmlType) throw new ApkFormatException(T("Kein binäres Android-XML."));

        var strings = StringPool.Empty;
        int mapStart = 0, mapCount = 0;
        var document = new AxmlElement("#document");
        var stack = new Stack<AxmlElement>([document]);

        for (long next = U16(2); next + 8 <= data.Length;)
        {
            int pos = (int)next;
            uint size = U32(pos + 4);
            if (size < 8) break;

            switch (U16(pos))
            {
                case StringPool.ChunkType:
                    strings = StringPool.Read(data, pos);
                    break;
                case ResourceMap:
                    (mapStart, mapCount) = (pos + U16(pos + 2), (int)((size - U16(pos + 2)) / 4));
                    break;
                case StartElement:
                    if (stack.Count > MaxDepth) throw new ApkFormatException(T("Android-XML ist zu tief verschachtelt."));
                    var element = ReadElement(pos);
                    stack.Peek().Children.Add(element);
                    stack.Push(element);
                    break;
                case EndElement when stack.Count > 1:
                    stack.Pop();
                    break;
            }
            next += size;
        }

        return document.Children.FirstOrDefault() ?? throw new ApkFormatException(T("Leeres Android-XML."));

        AxmlElement ReadElement(int pos)
        {
            var element = new AxmlElement(strings[U32(pos + 20)] ?? "");
            int first = pos + 16 + U16(pos + 24), stride = U16(pos + 26), count = U16(pos + 28);
            for (int i = 0; i < count; i++)
            {
                int a = first + i * stride;
                uint name = U32(a + 4), raw = U32(a + 8), value = U32(a + 16);
                var type = (ResValueType)data[a + 15];
                uint id = name < (uint)mapCount ? U32(mapStart + (int)name * 4) : 0;
                string? text = raw != None ? strings[raw] : type == ResValueType.String ? strings[value] : null;
                element.Attributes.Add(new AxmlAttribute(id, strings[name] ?? "", type, value, text));
            }
            return element;
        }

        ushort U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at));
        uint U32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));
    }
}
