namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>
/// 索引阶段与进度口径：只在文档行上做展示型记录，不参与状态机判定；
/// 阶段权重来自 <c>Ai:Rag:IndexProgress*Weight</c>（代码默认值，不写配置文件）。
/// </summary>
public static class AiKnowledgeIndexProgress
{
    /// <summary>空闲阶段。</summary>
    public const int StageIdle = 0;

    /// <summary>解析阶段。</summary>
    public const int StageParsing = 1;

    /// <summary>分块阶段。</summary>
    public const int StageChunking = 2;

    /// <summary>向量化阶段。</summary>
    public const int StageEmbedding = 3;

    /// <summary>向量同步阶段。</summary>
    public const int StageSyncing = 4;

    /// <summary>完成阶段。</summary>
    public const int StageCompleted = 5;

    /// <summary>失败阶段。</summary>
    public const int StageFailed = -1;

    /// <summary>各阶段结束时的百分比；<see cref="SyncStart"/> 即外部向量同步的起点。</summary>
    public readonly record struct Plan(int ParseEnd, int ChunkEnd, int EmbedEnd)
    {
        /// <summary>外部向量同步的起始百分比。</summary>
        public int SyncStart => EmbedEnd;
    }

    /// <summary>按权重折算各阶段结束百分比；权重全为 0 时回退默认分配。</summary>
    public static Plan CreatePlan(int parseWeight, int chunkWeight, int embedWeight, int syncWeight)
    {
        var weights = new[]
        {
            Math.Max(0, parseWeight),
            Math.Max(0, chunkWeight),
            Math.Max(0, embedWeight),
            Math.Max(0, syncWeight)
        };
        var total = weights.Sum();
        if (total == 0)
        {
            weights = [15, 25, 55, 5];
            total = 100;
        }

        int Scale(int weight) => (int)Math.Round(weight * 100d / total, MidpointRounding.AwayFromZero);
        var parseEnd = Math.Clamp(Scale(weights[0]), 0, 100);
        var chunkEnd = Math.Clamp(parseEnd + Scale(weights[1]), 0, 100);
        var embedEnd = Math.Clamp(chunkEnd + Scale(weights[2]), 0, 100);
        return new Plan(parseEnd, chunkEnd, embedEnd);
    }
}
