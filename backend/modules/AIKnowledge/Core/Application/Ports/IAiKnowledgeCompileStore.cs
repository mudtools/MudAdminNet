using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Ports;

/// <summary>编译输入分段视图：只带结构构建所需字段，不暴露向量与隐藏父行。</summary>
public sealed record AiKnowledgeCompileChunkView(
    long ChunkId,
    int ChunkNo,
    string Content,
    string? Heading,
    int? HeadingLevel,
    int? Page,
    int StartPosition,
    int EndPosition,
    bool IsVisible);

/// <summary>编译抢占结果：未接受时带上当前状态供调用方判断降级原因。</summary>
public sealed record AiKnowledgeCompileBeginOutcome(bool Accepted, string Status);

/// <summary>
/// 编译产物持久化端口：产物写入、状态机 CAS 与健康读取；
/// 产物为只读派生物，不参与原文召回主链替换。
/// </summary>
public interface IAiKnowledgeCompileStore
{
    /// <summary>读取文档的可见分段（按分段号升序），作为编译输入。</summary>
    Task<IReadOnlyList<AiKnowledgeCompileChunkView>> LoadChunksAsync(long documentId,
        CancellationToken ct = default);

    /// <summary>列出库内已就绪文档主键（整库重编用）。</summary>
    Task<IReadOnlyList<long>> ListReadyDocumentIdsAsync(long knowledgeId, CancellationToken ct = default);

    /// <summary>读取编译状态行；从未编译过返回 <c>null</c>。</summary>
    Task<AiKnowledgeCompileState?> LoadStateAsync(long knowledgeId, long documentId,
        CancellationToken ct = default);

    /// <summary>
    /// 抢占编译：状态行不存在则创建；仅当当前状态非编译中（或 <paramref name="force"/> 为 true）时置为编译中。
    /// 重复抢占失败返回 <see cref="AiKnowledgeCompileBeginOutcome.Accepted"/> 为 false，由调用方按当前状态处理。
    /// </summary>
    Task<AiKnowledgeCompileBeginOutcome> TryBeginAsync(long knowledgeId, long documentId, string? digest,
        bool force, DateTime startedAtUtc, CancellationToken ct = default);

    /// <summary>
    /// 写入本代产物并置完成；已被更新的状态行不会被旧写者覆盖。
    /// <paramref name="graph"/> 为图谱/本体可选产物，实体写入后按归一化键解析关系端点主键。
    /// </summary>
    Task CompleteAsync(long knowledgeId, long documentId, string? digest, AiKnowledgeCompileArtifactCounts counts,
        IReadOnlyList<AiKnowledgeStructureNode> nodes, IReadOnlyList<AiKnowledgePageIndex> pages,
        IReadOnlyList<AiKnowledgeWiki> wiki, AiKnowledgeGraphArtifacts? graph, DateTime finishedAtUtc,
        IReadOnlyList<AiKnowledgeClaim>? claims = null, CancellationToken ct = default);

    /// <summary>置失败并记录分类与原因。</summary>
    Task FailAsync(long knowledgeId, long documentId, string errorCode, string? message, DateTime finishedAtUtc,
        CancellationToken ct = default);

    /// <summary>记录当前编译阶段（tree/page_index/wiki）；终态或已被抢占时忽略。</summary>
    Task UpdateStageAsync(long knowledgeId, long documentId, string stage, CancellationToken ct = default);

    /// <summary>置跳过并保留降级分类（编译关闭、无内容等）；错误码与原因一并写入状态行。</summary>
    Task SkipAsync(long knowledgeId, long documentId, string errorCode, string? reason,
        CancellationToken ct = default);

    /// <summary>库级编译健康：全部就绪文档 + 各自编译状态与产物计数。</summary>
    Task<AiKnowledgeCompileHealthVo> LoadHealthAsync(long knowledgeId, long? documentId, bool compileEnabled,
        CancellationToken ct = default);

    /// <summary>读取整棵结构树（按层级与顺序）；未编译返回空集合。</summary>
    Task<IReadOnlyList<AiKnowledgeStructureNode>> LoadTreeAsync(long knowledgeId, long documentId,
        CancellationToken ct = default);

    /// <summary>读取页面索引行（按页码升序）；未编译返回空集合。</summary>
    Task<IReadOnlyList<AiKnowledgePageIndex>> LoadPagesAsync(long knowledgeId, long documentId,
        CancellationToken ct = default);

    /// <summary>级联清理某文档的全部编译产物与状态（文档删除时调用）。</summary>
    Task PurgeAsync(long knowledgeId, long documentId, CancellationToken ct = default);
}
