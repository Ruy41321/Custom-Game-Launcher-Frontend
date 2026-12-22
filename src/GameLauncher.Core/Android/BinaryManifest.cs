using System.Buffers.Binary;
using System.Text;

namespace GameLauncher.Core.Android;

/// <summary>
/// The compiled form of <c>AndroidManifest.xml</c>, read only as far as the attributes of
/// <c>manifest</c> and <c>uses-sdk</c>.
///
/// Attributes are recognised by resource id and not by name: a shrinking build tool may blank the
/// names, and the ids are what Android itself reads.
/// </summary>
internal static class BinaryManifest
{
    public const uint VersionCode = 0x0101021b;
    public const uint VersionName = 0x0101021c;
    public const uint MinSdk = 0x0101020c;
    public const uint TargetSdk = 0x01010270;
    public const uint VersionCodeMajor = 0x01010576;

    /// <summary>These two have no resource id, so they get numbers no resource can have.</summary>
    public const uint Package = 1;
    public const uint Split = 2;

    private const ushort StringPoolChunk = 0x0001;
    private const ushort XmlChunk = 0x0003;
    private const ushort StartElementChunk = 0x0102;
    private const ushort ResourceMapChunk = 0x0180;

    private const byte StringValue = 0x03;
    private const byte DecimalValue = 0x10;
    private const byte HexadecimalValue = 0x11;

    /// <summary>An <c>int</c> or a <c>string</c> for each attribute found.</summary>
    public static Dictionary<uint, object> Read(ReadOnlySpan<byte> document)
    {
        if (U16(document, 0) != XmlChunk)
        {
            throw new InvalidDataException("The manifest is not in Android's compiled form.");
        }

        Dictionary<uint, object> found = [];
        string[] strings = [];
        uint[] resources = [];

        for (int offset = U16(document, 2); offset + 8 <= document.Length;)
        {
            int size = I32(document, offset + 4);
            if (size < 8)
            {
                throw new InvalidDataException("The manifest holds an empty chunk.");
            }

            ReadOnlySpan<byte> chunk = document.Slice(offset, size);
            switch (U16(chunk, 0))
            {
                case StringPoolChunk:
                    strings = ReadStrings(chunk);
                    break;
                case ResourceMapChunk:
                    resources = new uint[(size - 8) / 4];
                    for (int i = 0; i < resources.Length; i++)
                    {
                        resources[i] = (uint)I32(chunk, 8 + (i * 4));
                    }

                    break;
                case StartElementChunk:
                    ReadElement(chunk, strings, resources, found);
                    break;
                default:
                    break;
            }

            offset += size;
        }

        return found;
    }

    private static void ReadElement(
        ReadOnlySpan<byte> chunk,
        string[] strings,
        uint[] resources,
        Dictionary<uint, object> found)
    {
        const int header = 16;
        string element = strings[I32(chunk, header + 4)];
        if (element is not ("manifest" or "uses-sdk"))
        {
            return;
        }

        int attribute = header + U16(chunk, header + 8);
        int stride = U16(chunk, header + 10);
        int count = U16(chunk, header + 12);

        for (int i = 0; i < count; i++, attribute += stride)
        {
            int name = I32(chunk, attribute + 4);
            uint id = name < resources.Length ? resources[name] : 0;
            if (id == 0)
            {
                id = strings[name] switch
                {
                    "package" => Package,
                    "split" => Split,
                    _ => 0,
                };
            }

            int value = I32(chunk, attribute + 16);
            object? parsed = chunk[attribute + 15] switch
            {
                StringValue => strings[value],
                DecimalValue or HexadecimalValue => value,
                _ => null,
            };

            if (id != 0 && parsed is not null)
            {
                found.TryAdd(id, parsed);
            }
        }
    }

    private static string[] ReadStrings(ReadOnlySpan<byte> chunk)
    {
        const int utf8Flag = 1 << 8;
        int count = I32(chunk, 8);
        bool utf8 = (I32(chunk, 16) & utf8Flag) != 0;
        int start = I32(chunk, 20);

        // The offsets are part of the chunk, so a count larger than it can hold is a lie worth
        // catching before it sizes an allocation.
        if (count < 0 || count > chunk.Length / 4)
        {
            throw new InvalidDataException("The manifest's string pool has an impossible size.");
        }

        string[] strings = new string[count];
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> text = chunk[(start + I32(chunk, U16(chunk, 2) + (i * 4)))..];
            strings[i] = utf8 ? ReadUtf8(text) : ReadUtf16(text);
        }

        return strings;
    }

    private static string ReadUtf8(ReadOnlySpan<byte> text)
    {
        // Two lengths: in UTF-16 units, which is not needed, then in bytes. Each takes a second
        // byte when the first has its high bit set.
        int offset = (text[0] & 0x80) != 0 ? 2 : 1;
        int length = text[offset++];
        if ((length & 0x80) != 0)
        {
            length = ((length & 0x7f) << 8) | text[offset++];
        }

        return Encoding.UTF8.GetString(text.Slice(offset, length));
    }

    private static string ReadUtf16(ReadOnlySpan<byte> text)
    {
        int offset = 2;
        int length = U16(text, 0);
        if ((length & 0x8000) != 0)
        {
            length = ((length & 0x7fff) << 16) | U16(text, 2);
            offset = 4;
        }

        return Encoding.Unicode.GetString(text.Slice(offset, checked(length * 2)));
    }

    private static ushort U16(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);

    private static int I32(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
}
