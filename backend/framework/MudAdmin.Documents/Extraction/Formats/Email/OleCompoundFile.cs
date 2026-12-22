using System.Text;

namespace MudAdmin.Documents.Extraction.Formats.Email;

/// <summary>
/// OLE2 复合文档（CFB，.msg 容器）最小读取器：只实现知识库抽取需要的子集——
/// FAT/miniFAT 链、目录树与属性流（__substg1.0_*）。手写而非引入第三方包。
/// </summary>
internal sealed class OleCompoundFile
{
    private const uint EndOfChain = 0xFFFFFFFE;
    private const uint FreeSector = 0xFFFFFFFF;

    /// <summary>CFB 头部固定 512 字节，数据扇区编号从头部之后起算。</summary>
    private const int HeaderSize = 512;

    private readonly byte[] _data;
    private readonly int _sectorSize;
    private readonly int _miniSectorSize;
    private readonly uint _miniCutoff;
    private readonly uint[] _fat;
    private readonly uint[] _miniFat;
    private readonly byte[] _miniStream;
    private readonly IReadOnlyDictionary<string, DirEntry> _entries;
    private readonly DirEntry[] _byId;

    private OleCompoundFile(byte[] data, int sectorSize, int miniSectorSize, uint miniCutoff,
        uint[] fat, uint[] miniFat, byte[] miniStream, IReadOnlyDictionary<string, DirEntry> entries,
        DirEntry[] byId)
    {
        _data = data;
        _sectorSize = sectorSize;
        _miniSectorSize = miniSectorSize;
        _miniCutoff = miniCutoff;
        _fat = fat;
        _miniFat = miniFat;
        _miniStream = miniStream;
        _entries = entries;
        _byId = byId;
    }

    /// <summary>目录项（只保留读取所需字段；Left/Right/Child 为红黑树链接，0xFFFFFFFF 表示空）。</summary>
    internal readonly record struct DirEntry(string Name, byte Type, uint Left, uint Right, uint Child,
        uint StartSector, ulong Size);

    /// <summary>打开复合文档；签名/版本不支持或结构损坏时抛 <see cref="InvalidDataException"/>。</summary>
    public static OleCompoundFile Open(byte[] data)
    {
        if (data.Length < 512 || data[0] != 0xD0 || data[1] != 0xCF || data[2] != 0x11 || data[3] != 0xE0
            || data[4] != 0xA1 || data[5] != 0xB1 || data[6] != 0x1A || data[7] != 0xE1)
        {
            throw new InvalidDataException("不是有效的 OLE2 复合文档（.msg 头签名不匹配）");
        }
        var sectorShift = BitConverter.ToUInt16(data, 30);
        var miniSectorShift = BitConverter.ToUInt16(data, 32);
        if (sectorShift is < 9 or > 12 || miniSectorShift != 6)
        {
            throw new InvalidDataException($"不支持的 OLE2 扇区规格（sector={sectorShift}, mini={miniSectorShift}）");
        }
        var sectorSize = 1 << (int)sectorShift;
        var miniSectorSize = 1 << (int)miniSectorShift;
        var miniCutoff = BitConverter.ToUInt32(data, 56);
        var firstDirSector = BitConverter.ToUInt32(data, 48);
        var firstMiniFatSector = BitConverter.ToUInt32(data, 60);
        var numMiniFatSectors = BitConverter.ToUInt32(data, 64);
        var firstDifatSector = BitConverter.ToUInt32(data, 68);
        var numDifatSectors = BitConverter.ToUInt32(data, 72);

        var fatSectorIds = CollectDifat(data, firstDifatSector, numDifatSectors, sectorSize);
        var fat = BuildFat(data, fatSectorIds, sectorSize);
        // 目录流长度未知：沿链读到 ENDOFCHAIN 为止，再按 128 对齐截断
        var directoryBytes = ReadRegularChain(data, fat, firstDirSector, sectorSize);
        var table = ParseDirectory(directoryBytes);
        var entries = table.ByName;
        var root = table.Root;
        var miniStream = root.Type == 5 && root.Size > 0 && root.StartSector is not (EndOfChain or FreeSector)
            ? Truncate(ReadRegularChain(data, fat, root.StartSector, sectorSize), root.Size)
            : [];
        var miniFat = numMiniFatSectors > 0 && firstMiniFatSector is not (EndOfChain or FreeSector)
            ? BuildMiniFat(data, fat, firstMiniFatSector, numMiniFatSectors, sectorSize)
            : [];
        return new OleCompoundFile(data, sectorSize, miniSectorSize, miniCutoff, fat, miniFat, miniStream,
            entries, table.ById);
    }

    /// <summary>按名称查找条目（忽略大小写）。</summary>
    public bool TryGetEntry(string name, out DirEntry entry) => _entries.TryGetValue(name, out entry);

    /// <summary>按目录项 id 取条目（id 来自 Child/Left/Right）。</summary>
    public bool TryGetEntry(uint id, out DirEntry entry)
    {
        if (id < _byId.Length)
        {
            entry = _byId[id];
            return entry.Type is not 0;
        }
        entry = default;
        return false;
    }

    /// <summary>全部非空目录项（含根）。</summary>
    public IEnumerable<DirEntry> EnumerateEntries()
    {
        foreach (var entry in _entries.Values)
        {
            if (entry.Type is not 0)
            {
                yield return entry;
            }
        }
    }

    /// <summary>读取条目内容（按体积自动选择常规扇区或 mini 扇区链）。</summary>
    public byte[] ReadStream(DirEntry entry)
    {
        if (entry.Size == 0 || entry.StartSector is EndOfChain or FreeSector)
        {
            return [];
        }
        return entry.Size >= _miniCutoff
            ? Truncate(ReadRegularChain(_data, _fat, entry.StartSector, _sectorSize), entry.Size)
            : ReadMiniChain(entry.StartSector, (long)entry.Size);
    }

    private static byte[] Truncate(byte[] bytes, ulong size)
    {
        var limit = (int)Math.Min(size, int.MaxValue);
        return bytes.Length <= limit ? bytes : bytes[..limit];
    }

    private static List<uint> CollectDifat(byte[] data, uint firstDifatSector, uint numDifatSectors, int sectorSize)
    {
        var ids = new List<uint>(128);
        for (var i = 76; i + 4 <= 512; i += 4)
        {
            var id = BitConverter.ToUInt32(data, i);
            if (id is not (EndOfChain or FreeSector))
            {
                ids.Add(id);
            }
        }
        var sector = firstDifatSector;
        for (var n = 0; n < numDifatSectors && sector is not (EndOfChain or FreeSector); n++)
        {
            var offset = HeaderSize + (long)sector * sectorSize;
            if (offset + sectorSize > data.Length)
            {
                break;
            }
            var perSector = sectorSize / 4 - 1;
            for (var k = 0; k < perSector; k++)
            {
                var id = BitConverter.ToUInt32(data, (int)(offset + k * 4));
                if (id is not (EndOfChain or FreeSector))
                {
                    ids.Add(id);
                }
            }
            sector = BitConverter.ToUInt32(data, (int)(offset + perSector * 4));
        }
        return ids;
    }

    private static uint[] BuildFat(byte[] data, List<uint> fatSectorIds, int sectorSize)
    {
        var perSector = sectorSize / 4;
        var fatLength = Math.Max(fatSectorIds.Count * perSector, 1);
        var fat = new uint[fatLength];
        for (var s = 0; s < fatSectorIds.Count; s++)
        {
            var offset = HeaderSize + (long)fatSectorIds[s] * sectorSize;
            if (offset + sectorSize > data.Length)
            {
                break;
            }
            for (var k = 0; k < perSector && s * perSector + k < fatLength; k++)
            {
                fat[s * perSector + k] = BitConverter.ToUInt32(data, (int)(offset + k * 4));
            }
        }
        return fat;
    }

    private static uint[] BuildMiniFat(byte[] data, uint[] fat, uint firstMiniFatSector, uint numMiniFatSectors,
        int sectorSize)
    {
        var bytes = ReadRegularChain(data, fat, firstMiniFatSector, sectorSize, (long)numMiniFatSectors * sectorSize);
        var count = bytes.Length / 4;
        var miniFat = new uint[count];
        for (var i = 0; i < count; i++)
        {
            miniFat[i] = BitConverter.ToUInt32(bytes, i * 4);
        }
        return miniFat;
    }

    private static byte[] ReadRegularChain(byte[] data, uint[] fat, uint startSector, int sectorSize,
        long? limit = null)
    {
        using var output = new MemoryStream(limit is > 0 and < (1 << 20) ? (int)limit : 4096);
        var sector = startSector;
        long written = 0;
        while (sector is not (EndOfChain or FreeSector) && sector < fat.Length && written < (limit ?? long.MaxValue))
        {
            var offset = HeaderSize + (long)sector * sectorSize;
            if (offset + sectorSize > data.Length)
            {
                break;
            }
            var take = limit is null ? sectorSize : (int)Math.Min(sectorSize, limit.Value - written);
            output.Write(data, (int)offset, take);
            written += take;
            sector = fat[sector];
        }
        return output.ToArray();
    }

    private byte[] ReadMiniChain(uint startSector, long size)
    {
        using var output = new MemoryStream((int)Math.Min(size, 1 << 20));
        var sector = startSector;
        long written = 0;
        while (sector is not (EndOfChain or FreeSector) && sector < _miniFat.Length && written < size)
        {
            var offset = (long)sector * _miniSectorSize;
            if (offset + _miniSectorSize > _miniStream.Length)
            {
                break;
            }
            var take = (int)Math.Min(_miniSectorSize, size - written);
            output.Write(_miniStream, (int)offset, take);
            written += take;
            sector = _miniFat[sector];
        }
        return output.ToArray();
    }

    private static DirectoryTable ParseDirectory(byte[] directoryBytes)
    {
        var byName = new Dictionary<string, DirEntry>(StringComparer.OrdinalIgnoreCase);
        const int entrySize = 128;
        var count = directoryBytes.Length / entrySize;
        var byId = new DirEntry[count];
        DirEntry root = default;
        for (var i = 0; i < count; i++)
        {
            var offset = i * entrySize;
            var nameLength = BitConverter.ToUInt16(directoryBytes, offset + 64);
            if (nameLength is < 2 or > 64)
            {
                continue;
            }
            var chars = new char[nameLength / 2 - 1];
            for (var c = 0; c < chars.Length; c++)
            {
                var code = BitConverter.ToUInt16(directoryBytes, offset + c * 2);
                if (code == 0)
                {
                    break;
                }
                chars[c] = (char)code;
            }
            var name = new string(chars).TrimEnd('\0');
            if (name.Length == 0)
            {
                continue;
            }
            var type = directoryBytes[offset + 66];
            var left = BitConverter.ToUInt32(directoryBytes, offset + 68);
            var right = BitConverter.ToUInt32(directoryBytes, offset + 72);
            var child = BitConverter.ToUInt32(directoryBytes, offset + 76);
            var startSector = BitConverter.ToUInt32(directoryBytes, offset + 116);
            var sizeLow = BitConverter.ToUInt32(directoryBytes, offset + 120);
            var sizeHigh = BitConverter.ToUInt32(directoryBytes, offset + 124);
            var entry = new DirEntry(name, type, left, right, child, startSector,
                ((ulong)sizeHigh << 32) | sizeLow);
            if (i == 0)
            {
                root = entry;
            }
            byId[i] = entry;
            if (!byName.ContainsKey(name))
            {
                byName[name] = entry;
            }
        }
        return new DirectoryTable(byName, byId, root);
    }

    private sealed record DirectoryTable(IReadOnlyDictionary<string, DirEntry> ByName, DirEntry[] ById, DirEntry Root);
}
