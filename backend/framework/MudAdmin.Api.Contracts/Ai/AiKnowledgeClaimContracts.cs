namespace MudAdmin.Api.Contracts.Ai;

/// <summary>Claim 引文逐字证据状态。</summary>
public static class AiKnowledgeClaimQuoteStatus
{
    public const string Exact = "exact";
    public const string Unverified = "unverified";
}

/// <summary>编译模型提示词版本常量：任何提示词模板改动必须递增，并纳入编译 digest 与缓存键。</summary>
public static class AiKnowledgeCompilePromptVersions
{
    public const string WikiV1 = "wiki-prompt-v1";
    public const string ClaimExtractV1 = "claim-extract-prompt-v1";
    public const string GraphExtractV1 = "graph-extract-prompt-v1";
    public const string GraphMergeV1 = "graph-merge-prompt-v1";
}

/// <summary>按分段批量读取 Claim 查询：仅返回绑定集合内且库启用、有 ReadBit、文档就绪、分段当前代可见的项。</summary>
public sealed record KnowledgeClaimQuery(
    long UserId,
    IReadOnlyList<long> KnowledgeIds,
    IReadOnlyList<long>? DocumentIds,
    IReadOnlyList<long> ChunkIds,
    int Limit = 60);

/// <summary>面向工具消费的知识 Claim 只读项（Long 主键经全局序列化输出字符串）。</summary>
public sealed record KnowledgeClaimItem(
    long ClaimId,
    long ChunkId,
    long DocumentId,
    long KnowledgeId,
    string Statement,
    string? Quote,
    int? QuoteStart,
    int? QuoteEnd,
    string QuoteStatus,
    int ChunkNo,
    string FileName);

/// <summary>
/// Claim 只读端口：实现位于知识模块并注册 Scoped；ChunkIds 截断前 100 个，Limit 按 1~100 收敛（默认 60），
/// 按 ChunkNo、ClaimId 升序稳定排序，越权与不存在统一返回空列表。
/// </summary>
public interface IAiKnowledgeClaimReader
{
    Task<IReadOnlyList<KnowledgeClaimItem>> ListByChunksAsync(KnowledgeClaimQuery query,
        CancellationToken ct = default);
}

/// <summary>Claim 抽取输入分段。</summary>
public sealed record AiKnowledgeClaimExtractChunk(long ChunkId, string Content, string? Heading);

/// <summary>Claim 抽取请求：由模型适配器负责提示词拼装、逐字证据定位前的模型 JSON 解析与用量归因。</summary>
public sealed record AiKnowledgeClaimExtractRequest(
    long OwnerUserId,
    long KnowledgeId,
    long DocumentId,
    IReadOnlyList<AiKnowledgeClaimExtractChunk> Chunks,
    int PerChunkLimit = 12,
    int MaxQuoteChars = 512);

/// <summary>模型抽取出的原始 Claim（证据定位与门禁由知识模块证据门统一执行）。</summary>
public sealed record AiKnowledgeExtractedClaim(long ChunkId, string Statement, string Quote);

/// <summary>Claim 抽取结果：模型不可用/超时/解析失败返回 Succeeded=false 且不抛异常（调用方降级跳过该批）。</summary>
public sealed record AiKnowledgeClaimExtractResult(
    IReadOnlyList<AiKnowledgeExtractedClaim> Claims,
    bool Succeeded,
    string? Error = null);

public interface IAiKnowledgeClaimExtractor
{
    Task<AiKnowledgeClaimExtractResult> ExtractAsync(AiKnowledgeClaimExtractRequest request,
        CancellationToken ct = default);
}

/// <summary>图谱候选实体对裁决输入（0 基索引由列表位置确定）。</summary>
public sealed record AiKnowledgeGraphMergePairInput(
    string SourceName,
    string TargetName,
    string SourceType,
    string TargetType);

/// <summary>图谱候选实体对裁决结论（Index 对应输入列表下标，Merged 为保留实体名）。</summary>
public sealed record AiKnowledgeGraphMergeJudgment(int Index, bool Duplicated, string? Merged);

public sealed record AiKnowledgeGraphMergeJudgeResult(
    IReadOnlyList<AiKnowledgeGraphMergeJudgment> Judgments,
    bool Succeeded,
    string? Error = null);

/// <summary>图谱实体语义合并裁决端口：实现位于模型适配器（提示词版本见 <see cref="AiKnowledgeCompilePromptVersions.GraphMergeV1"/>）。</summary>
public interface IAiKnowledgeGraphMergeJudge
{
    /// <param name="pairs">候选实体对。</param>
    /// <param name="userId">用量归属用户（编译期取文档归属人；后台任务无环境用户时由调用方显式传入，不再回落 0）。</param>
    /// <param name="ct">取消令牌。</param>
    Task<AiKnowledgeGraphMergeJudgeResult> JudgeAsync(
        IReadOnlyList<AiKnowledgeGraphMergePairInput> pairs, long userId = 0, CancellationToken ct = default);
}

/// <summary>编译 LLM 缓存写入项。</summary>
public sealed record AiKnowledgeCompileCacheEntry(
    string CacheKey,
    string Kind,
    string ModelKey,
    string PromptVersion,
    string ResponseJson,
    DateTime ExpiresAtUtc,
    int InputTokens = 0,
    int OutputTokens = 0);

/// <summary>
/// 编译 LLM 结果缓存端口：实现位于知识模块并注册 Scoped。
/// <see cref="GetAsync"/> 仅返回未过期行的 <c>ResponseJson</c>；<see cref="SetAsync"/> 按键 upsert。
/// </summary>
public interface IAiKnowledgeCompileCache
{
    Task<string?> GetAsync(string cacheKey, CancellationToken ct = default);

    Task SetAsync(AiKnowledgeCompileCacheEntry entry, CancellationToken ct = default);

    Task<int> DeleteExpiredAsync(DateTime nowUtc, int batchSize, CancellationToken ct = default);
}
