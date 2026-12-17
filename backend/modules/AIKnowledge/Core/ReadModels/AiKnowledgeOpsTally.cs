namespace MudAdmin.Modules.AiKnowledge.ReadModels;

/// <summary>
/// 治理端队列总览计数：按「文档状态」「向量同步状态」两个维度独立累计，
/// 取代逐组 switch；新增状态无需改分支，未登记状态只计入总数、读取时为 0（与改造前口径一致）。
/// </summary>
public sealed class AiKnowledgeOpsTally
{
    private readonly Dictionary<string, int> _documentCounts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _vectorCounts = new(StringComparer.Ordinal);

    public int Total { get; private set; }

    /// <summary>向量删除死信数由仓储单独统计后回填，避免与分组聚合混用一条查询。</summary>
    public int DeadLettered { get; set; }

    public void Add(string status, string? vectorSyncStatus, int count)
    {
        if (count <= 0)
        {
            return;
        }

        Total += count;
        Accumulate(_documentCounts, status, count);
        Accumulate(_vectorCounts, vectorSyncStatus, count);
    }

    public int DocumentCount(string status) => _documentCounts.GetValueOrDefault(status);

    public int VectorCount(string? status) => string.IsNullOrEmpty(status) ? 0 : _vectorCounts.GetValueOrDefault(status);

    private static void Accumulate(Dictionary<string, int> counts, string? key, int count)
    {
        if (string.IsNullOrEmpty(key))
        {
            return;
        }

        counts[key] = counts.GetValueOrDefault(key) + count;
    }
}
