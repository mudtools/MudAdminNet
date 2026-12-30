using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;

/// <summary>
/// 单块向量计算结果：无有效向量时 <see cref="Vector"/> 固定为空，状态与原因码必须显式写出，
/// 禁止用"空字节"反推状态。<see cref="ChunkIndex"/> 与输入文本数组下标一致。
/// </summary>
public sealed record ChunkVectorOutcome(
    int ChunkIndex,
    ReadOnlyMemory<float> Vector,
    string Status,
    string? ReasonCode = null,
    int? EffectiveTokens = null,
    bool IsTruncated = false)
{
    /// <summary>是否为可参与向量召回的有效向量块。</summary>
    public bool HasVector => !Vector.IsEmpty && AiKnowledgeChunkVectorStatus.IsValid(Status);

    /// <summary>构造缺向量结果：向量置空、状态取预算/窗口类常量。</summary>
    public static ChunkVectorOutcome Empty(int chunkIndex, string status, string? reasonCode)
        => new(chunkIndex, ReadOnlyMemory<float>.Empty, status, reasonCode);
}
