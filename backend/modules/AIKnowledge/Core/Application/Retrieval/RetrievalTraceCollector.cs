using MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;
using MudAdmin.Modules.AiKnowledge.Dtos;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// 召回调试采集器。
/// <para>
/// 只在预览显式要求 <c>IncludeTrace</c> 时由 <c>AiKnowledgePreviewer.PreviewAsync</c> 创建并传入主链路；
/// 传入空实现时检索行为与既有实现完全一致（不产生任何额外对象与日志）。
/// </para>
/// <para>
/// 采集粒度刻意只到"通道命中数 / 阶段进出数"，不记录候选明细与向量：
/// 排障要的是"哪一步把候选吃掉了"，候选明细本来就在 <c>Items</c> 里。
/// </para>
/// </summary>
internal sealed class RetrievalTraceCollector : IRetrievalTraceSink
{
    /// <summary>向量通道名：<c>vector:{embeddingModelKey}:{collection}</c>，多存储/多模型时天然区分。</summary>
    public const string VectorChannelPrefix = "vector";

    /// <summary>关键词通道名。</summary>
    public const string KeywordChannel = "keyword";

    private readonly List<AiKnowledgePreviewChannel> _channels = [];
    private readonly List<AiKnowledgePreviewStage> _stages = [];
    private int? _coarseTopK;
    private int? _knnSecondPassIds;
    private IReadOnlyDictionary<string, double>? _termSimilarities;
    private string? _vectorProvider;
    private string? _vectorIndexType;
    private string? _hnswSkippedReason;

    public void AddChannel(string channel, int hitCount, string? fallbackReason = null)
        => _channels.Add(new AiKnowledgePreviewChannel(channel, hitCount, fallbackReason));

    public void AddStage(string stage, int before, int after, string? note = null)
        => _stages.Add(new AiKnowledgePreviewStage(stage, before, after, note));

    public void SetCoarsePoolSize(int size) => _coarseTopK = size;

    public void SetKnnSecondPass(int idCount, IReadOnlyDictionary<string, double> termSimilarities)
    {
        _knnSecondPassIds = idCount;
        _termSimilarities = termSimilarities;
    }

    public void SetIndexDiagnostics(string provider, string indexType, string? hnswSkippedReason)
    {
        _vectorProvider = provider;
        _vectorIndexType = indexType;
        _hnswSkippedReason = hnswSkippedReason;
    }

    public AiKnowledgePreviewTrace Build() => new(_channels, _stages, _coarseTopK, _knnSecondPassIds,
        _termSimilarities, _vectorProvider, _vectorIndexType, _hnswSkippedReason);
}
