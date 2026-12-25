using System.Security.Cryptography;
using System.Text;

using MudAdmin.Modules.AiKnowledge.Application.Ports;

namespace MudAdmin.Modules.AiKnowledge.Application.Compile;

/// <summary>
/// 编译输入 digest：把「可见分段内容 + 结构元数据 + 编译版本 + Wiki 开关与摘要模型规格 +
/// 图谱/本体有效开关与抽取护栏 + 结构/页索引/Wiki 的产物形态参数」收敛成一个稳定哈希。
/// 内容不变且编译参数不变时 digest 相同，编译产物直接复用；任一输入变化即重建。
/// <para>
/// 只纳入影响编译产物的输入：向量、关键词、摘要等索引期字段不进 digest
/// （它们变化不应触发结构树/页索引/Wiki/图谱重建）。
/// </para>
/// </summary>
public static class AiKnowledgeCompileDigest
{
    /// <summary>当前编译算法版本；结构构建、摘要口径、抽取护栏或产物形态参数参与时递增一次（项目未发布，直接升版不保留旧产物兼容）。</summary>
    public const int CurrentVersion = 3;

    /// <summary>计算 digest，返回 64 位小写十六进制（与状态表 digest 列宽一致）。</summary>
    public static string Compute(IReadOnlyList<AiKnowledgeCompileChunkView> chunks,
        bool wikiSummaryEnabled, string? summarizerModelKey, bool graphEnabled, bool ontologyEnabled,
        int maxEntitiesPerDoc = 200, int maxRelationsPerDoc = 1_000, int structureMaxNodes = 200,
        int paragraphWindowSize = 5, int wikiMaxSections = 24, int wikiMaxContentChars = 6_000)
    {
        var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(hash, Encoding.UTF8.GetBytes($"v{CurrentVersion}"));
        Append(hash, new[] { (byte)(wikiSummaryEnabled ? 1 : 0) });
        Append(hash, Encoding.UTF8.GetBytes(summarizerModelKey ?? string.Empty));
        // 图谱/本体开关是编译产物的一部分：关闭→开启必须重编，否则旧产物与新开关语义不一致。
        Append(hash, new[] { (byte)(graphEnabled ? 1 : 0) });
        Append(hash, new[] { (byte)(ontologyEnabled ? 1 : 0) });
        // 抽取上限影响图谱/本体产物规模；结构树上界、段落窗口与章节摘要条数影响 Tree/PageIndex/Wiki 形态，
        // 这些参数变更必须触发重建，否则同 digest 会复用旧形态产物。
        Append(hash, BitConverter.GetBytes(maxEntitiesPerDoc));
        Append(hash, BitConverter.GetBytes(maxRelationsPerDoc));
        Append(hash, BitConverter.GetBytes(structureMaxNodes));
        Append(hash, BitConverter.GetBytes(paragraphWindowSize));
        Append(hash, BitConverter.GetBytes(wikiMaxSections));
        Append(hash, BitConverter.GetBytes(wikiMaxContentChars));
        Append(hash, BitConverter.GetBytes(chunks.Count));
        foreach (var chunk in chunks)
        {
            Append(hash, BitConverter.GetBytes(chunk.ChunkId));
            Append(hash, BitConverter.GetBytes(chunk.ChunkNo));
            Append(hash, BitConverter.GetBytes(chunk.StartPosition));
            Append(hash, BitConverter.GetBytes(chunk.EndPosition));
            Append(hash, BitConverter.GetBytes(chunk.Page ?? -1));
            Append(hash, BitConverter.GetBytes(chunk.HeadingLevel ?? -1));
            Append(hash, Encoding.UTF8.GetBytes(chunk.Heading ?? string.Empty));
            Append(hash, Encoding.UTF8.GetBytes(chunk.Content));
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static void Append(IncrementalHash hash, byte[] data)
    {
        hash.AppendData(data);
    }
}
