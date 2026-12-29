namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;

/// <summary>检索链路追踪出口：采集器与空实现共同遵守，普通对话链路使用零分配空实现。</summary>
public interface IRetrievalTraceSink
{
    void AddChannel(string channel, int hitCount, string? fallbackReason = null);

    void AddStage(string stage, int before, int after, string? note = null);

    /// <summary>记录粗排池大小；空实现无需覆盖。</summary>
    void SetCoarsePoolSize(int size)
    {
    }

    /// <summary>记录两段融合的第二段 ID 数与词项相似度明细；空实现无需覆盖。</summary>
    void SetKnnSecondPass(int idCount, IReadOnlyDictionary<string, double> termSimilarities)
    {
    }

    /// <summary>
    /// 记录本次召回实际命中的向量库与索引形态（provider / hnsw|exact|n/a / 未用近似原因）；
    /// 只在预览采集时由检索链路写入，空实现无需覆盖。
    /// </summary>
    void SetIndexDiagnostics(string provider, string indexType, string? hnswSkippedReason)
    {
    }
}
