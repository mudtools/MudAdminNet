using System.Text;

namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>
/// 最小 OLE2 复合文档（CFB）写入器：只为测试构造 .msg 布局（FAT/miniFAT/目录树/属性流），
/// 不追求完整规范，仅保证生产读取器 <c>OleCompoundFile</c> 可消费。
/// </summary>
internal static class MsgCompoundFileBuilder
{
    private const uint EndOfChain = 0xFFFFFFFE;
    private const uint FreeSector = 0xFFFFFFFF;
    private const uint FatSectorMark = 0xFFFFFFFD;
    private const int SectorSize = 512;
    private const int HeaderSize = 512;
    private const int MiniSectorSize = 64;
    private const int MiniCutoff = 4096;

    /// <summary>
    /// 目录节点：类型为 1 存储、2 流、5 根。
    /// Children 为该节点的直接子节点，按顺序串成右兄弟链（首项为 Child）。
    /// </summary>
    public sealed record MsgNode(string Name, byte Type, byte[]? Data, params int[] Children);

    public static byte[] Build(IReadOnlyList<MsgNode> nodes)
    {
        // 常规扇区布局：FAT / 目录（可跨扇区）/ miniFAT / mini stream
        var directoryFirstSector = 1;
        var directorySectors = Math.Max(1,
            (nodes.Count + SectorSize / 128 - 1) / (SectorSize / 128));
        var miniFatSector = directoryFirstSector + directorySectors;
        var miniStreamFirstSector = miniFatSector + 1;

        // 小流统一走 mini 链：测试数据恒小于 cutoff，流按节点序号顺序分配 mini 扇区
        var miniStarts = new uint[nodes.Count];
        var miniChains = new List<uint>();
        var miniStream = new MemoryStream();
        for (var i = 0; i < nodes.Count; i++)
        {
            var data = nodes[i].Data;
            if (data is null || nodes[i].Type != 2)
            {
                continue;
            }
            if (data.Length >= MiniCutoff)
            {
                throw new InvalidOperationException("测试构建器只支持 mini 扇区规模的流");
            }
            miniStarts[i] = (uint)(miniStream.Length / MiniSectorSize);
            var padded = new byte[(data.Length + MiniSectorSize - 1) / MiniSectorSize * MiniSectorSize];
            Array.Copy(data, padded, data.Length);
            miniStream.Write(padded, 0, padded.Length);
            for (var s = 0; s < padded.Length / MiniSectorSize; s++)
            {
                miniChains.Add((uint)(s + 1 == padded.Length / MiniSectorSize ? EndOfChain : miniStarts[i] + s + 1));
            }
        }

        var miniStreamBytes = miniStream.ToArray();
        var miniStreamSectors = Math.Max(1, (miniStreamBytes.Length + SectorSize - 1) / SectorSize);
        var totalSectors = miniStreamFirstSector + miniStreamSectors;

        var fat = new uint[totalSectors];
        Array.Fill(fat, FreeSector);
        fat[0] = FatSectorMark;
        for (var s = 0; s < directorySectors; s++)
        {
            fat[directoryFirstSector + s] = s + 1 == directorySectors
                ? EndOfChain
                : (uint)(directoryFirstSector + s + 1);
        }
        fat[miniFatSector] = EndOfChain;
        for (var s = 0; s < miniStreamSectors; s++)
        {
            fat[miniStreamFirstSector + s] = s + 1 == miniStreamSectors
                ? EndOfChain
                : (uint)(miniStreamFirstSector + s + 1);
        }

        using var output = new MemoryStream();
        var header = new byte[SectorSize];
        Array.Copy(new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }, header, 8);
        WriteUInt16(header, 26, 3);
        WriteUInt16(header, 28, 0xFFFE);
        WriteUInt16(header, 30, 9);
        WriteUInt16(header, 32, 6);
        WriteUInt32(header, 44, 1);
        WriteUInt32(header, 48, (uint)directoryFirstSector);
        WriteUInt32(header, 56, MiniCutoff);
        WriteUInt32(header, 60, (uint)miniFatSector);
        WriteUInt32(header, 64, 1);
        WriteUInt32(header, 68, EndOfChain);
        WriteUInt32(header, 72, 0);
        WriteUInt32(header, 76, 0);
        for (var i = 80; i + 4 <= 512; i += 4)
        {
            WriteUInt32(header, i, FreeSector);
        }
        output.Write(header, 0, header.Length);

        WriteFat(output, fat);
        WriteDirectory(output, nodes, miniStarts, miniStreamFirstSector, miniStreamBytes.Length);
        WriteMiniFat(output, miniChains);
        output.Write(miniStreamBytes, 0, miniStreamBytes.Length);
        // 文件总长 = 512 头部 + 全部数据扇区，缺了头部会把尾部 mini 流截掉
        output.SetLength(HeaderSize + (long)totalSectors * SectorSize);
        return output.ToArray();
    }

    private static void WriteFat(MemoryStream output, uint[] fat)
    {
        var sector = new byte[SectorSize];
        for (var i = 0; i < fat.Length; i++)
        {
            WriteUInt32(sector, i * 4, fat[i]);
        }
        output.Write(sector, 0, sector.Length);
    }

    private static void WriteDirectory(MemoryStream output, IReadOnlyList<MsgNode> nodes, uint[] miniStarts,
        int miniStreamFirstSector, int miniStreamLength)
    {
        var entriesPerSector = SectorSize / 128;
        var sectors = Math.Max(1, (nodes.Count + entriesPerSector - 1) / entriesPerSector);
        var directory = new byte[sectors * SectorSize];
        var miniStreamStartSector = (uint)miniStreamFirstSector;
        // 树链接先统一置空，再由父节点写入，避免子节点迭代把父级设置的 Right 覆盖掉
        for (var i = 0; i < nodes.Count; i++)
        {
            WriteUInt32(directory, i * 128 + 68, 0xFFFFFFFF);
            WriteUInt32(directory, i * 128 + 72, 0xFFFFFFFF);
            WriteUInt32(directory, i * 128 + 76, 0xFFFFFFFF);
        }
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            var offset = i * 128;
            var nameBytes = Encoding.Unicode.GetBytes(node.Name + "\0");
            Array.Copy(nameBytes, 0, directory, offset, nameBytes.Length);
            WriteUInt16(directory, offset + 64, (ushort)nameBytes.Length);
            directory[offset + 66] = node.Type;
            directory[offset + 69] = 1;
            var children = node.Children;
            var child = children.Length > 0 && children[0] >= 0 ? (uint)children[0] : 0xFFFFFFFF;
            // Right 链统一由父节点在下方循环里写入，避免子节点迭代覆盖父级设置
            WriteUInt32(directory, offset + 76, child);
            for (var k = 0; k + 1 < children.Length; k++)
            {
                if (children[k] >= 0 && children[k + 1] >= 0)
                {
                    WriteUInt32(directory, children[k] * 128 + 72, (uint)children[k + 1]);
                }
            }
            var start = node.Type == 5 ? miniStreamStartSector : node.Type == 2 ? miniStarts[i] : EndOfChain;
            var size = node.Type == 5 ? miniStreamLength : node.Data?.Length ?? 0;
            WriteUInt32(directory, offset + 116, start);
            WriteUInt32(directory, offset + 120, (uint)size);
            WriteUInt32(directory, offset + 124, 0);
        }
        output.Write(directory, 0, directory.Length);
    }

    private static void WriteMiniFat(MemoryStream output, List<uint> chains)
    {
        var sector = new byte[SectorSize];
        for (var i = 0; i < chains.Count; i++)
        {
            WriteUInt32(sector, i * 4, chains[i]);
        }
        output.Write(sector, 0, sector.Length);
    }

    private static void WriteUInt16(byte[] buffer, int offset, ushort value)
    {
        buffer[offset] = (byte)value;
        buffer[offset + 1] = (byte)(value >> 8);
    }

    private static void WriteUInt32(byte[] buffer, int offset, uint value)
    {
        buffer[offset] = (byte)value;
        buffer[offset + 1] = (byte)(value >> 8);
        buffer[offset + 2] = (byte)(value >> 16);
        buffer[offset + 3] = (byte)(value >> 24);
    }
}
