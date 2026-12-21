using System.Text;

namespace MudAdmin.Documents.Extraction.Formats.Email;

/// <summary>
/// MSG 属性流读取：定位 __substg1.0_&lt;tag&gt;&lt;type&gt; 流并按类型解码。
/// 只支持抽取需要的属性类型（Unicode/ANSI 字符串、二进制、整数、FILETIME）。
/// </summary>
internal sealed class MsgPropertyReader
{
    private const string StreamPrefix = "__substg1.0_";
    private const ushort TypeUnicode = 0x001F;
    private const ushort TypeAnsi = 0x001E;
    private const ushort TypeBinary = 0x0102;
    private const ushort TypeBinaryLegacy = 0x000E;
    private const ushort TypeInt32 = 0x0003;
    private const ushort TypeSystemTime = 0x0040;

    private readonly OleCompoundFile _file;
    private readonly Dictionary<ushort, (ushort Type, byte[] Bytes)> _properties = new();

    private MsgPropertyReader(OleCompoundFile file)
    {
        _file = file;
    }

    /// <summary>读取指定容器（根为 0，或 __attach 存储的目录项 id）下的全部属性流。</summary>
    public static MsgPropertyReader ForContainer(OleCompoundFile file, uint containerId)
    {
        var reader = new MsgPropertyReader(file);
        if (!file.TryGetEntry(containerId, out var container))
        {
            return reader;
        }
        reader.CollectChildProperties(file, container.Child, depth: 0);
        return reader;
    }

    /// <summary>读取根容器属性（根目录项 id 恒为 0）。</summary>
    public static MsgPropertyReader ForRoot(OleCompoundFile file) => ForContainer(file, 0);

    public bool TryGetBytes(ushort tag, out byte[] value)
    {
        if (_properties.TryGetValue(tag, out var property))
        {
            value = property.Bytes;
            return true;
        }
        value = [];
        return false;
    }

    /// <summary>按字符串语义解码（Unicode/ANSI/二进制 bytes）；无值或类型不支持时 null。</summary>
    public string? GetString(ushort tag)
    {
        if (!_properties.TryGetValue(tag, out var property))
        {
            return null;
        }
        return property.Type switch
        {
            TypeUnicode => DecodeUnicode(property.Bytes),
            TypeAnsi => DecodeAnsi(property.Bytes),
            TypeBinary or TypeBinaryLegacy => DecodeAnsi(property.Bytes),
            TypeInt32 => BitConverter.ToInt32(property.Bytes, 0).ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => null,
        };
    }

    /// <summary>FILETIME（UTC）转换；无效值返回 null。</summary>
    public DateTime? GetSystemTime(ushort tag)
    {
        if (!_properties.TryGetValue(tag, out var property) || property.Type != TypeSystemTime
            || property.Bytes.Length < 8)
        {
            return null;
        }
        var fileTime = BitConverter.ToInt64(property.Bytes, 0);
        if (fileTime is 0 or < 0)
        {
            return null;
        }
        try
        {
            return DateTime.FromFileTimeUtc(fileTime);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private void CollectChildProperties(OleCompoundFile file, uint childId, int depth)
    {
        if (depth > 2 || childId is 0xFFFFFFFF)
        {
            return;
        }
        var queue = new Queue<uint>();
        queue.Enqueue(childId);
        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            if (!file.TryGetEntry(id, out var entry) || entry.Name.Length == 0)
            {
                continue;
            }
            // 目录项是红黑树：属性流作为叶子也可能通过 Left/Right 挂在兄弟位上，
            // 处理完属性流后仍要继续走兄弟边，否则同容器后续属性会被漏读
            if (entry.Name.StartsWith(StreamPrefix, StringComparison.OrdinalIgnoreCase))
            {
                TryAddProperty(entry);
            }
            if (entry.Child is not 0xFFFFFFFF)
            {
                queue.Enqueue(entry.Child);
            }
            if (entry.Left is not 0xFFFFFFFF)
            {
                queue.Enqueue(entry.Left);
            }
            if (entry.Right is not 0xFFFFFFFF)
            {
                queue.Enqueue(entry.Right);
            }
        }
    }

    private void TryAddProperty(OleCompoundFile.DirEntry entry)
    {
        var suffix = entry.Name["__substg1.0_".Length..];
        if (suffix.Length is < 6 or > 8)
        {
            return;
        }
        if (!TryParseHex(suffix[..4], out var tag) || !TryParseHex(suffix[4..], out var type))
        {
            return;
        }
        if (_properties.ContainsKey(tag))
        {
            return;
        }
        _properties[tag] = ((ushort)type, _file.ReadStream(entry));
    }

    private static bool TryParseHex(string text, out ushort value) =>
        ushort.TryParse(text, System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture, out value);

    private static string DecodeUnicode(byte[] bytes)
    {
        var end = 0;
        while (end + 1 < bytes.Length && !(bytes[end] == 0 && bytes[end + 1] == 0))
        {
            end += 2;
        }
        return Encoding.Unicode.GetString(bytes, 0, end);
    }

    private static string DecodeAnsi(byte[] bytes)
    {
        var end = 0;
        while (end < bytes.Length && bytes[end] != 0)
        {
            end++;
        }
        var payload = bytes[..end];
        try
        {
            return new UTF8Encoding(false, true).GetString(payload);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(payload);
        }
    }
}
