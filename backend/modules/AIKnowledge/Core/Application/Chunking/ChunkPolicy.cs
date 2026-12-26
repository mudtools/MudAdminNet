using MudAdmin.Modules.AiKnowledge.Application.Chunking.Pipeline;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 分块策略覆盖：全部可选，缺省即沿用全局 <c>AiRagOptions</c>。
/// <para>只描述「怎么切」，不携带正文或归属标识（见 <see cref="ChunkRequest"/>）。</para>
/// <para>
/// 库绑定切块管线后传入 <see cref="Pipeline"/>，此时库级 Preset/Sizing 不再生效（单事实源）；
/// <see cref="ManualBoundaries"/> 仅 manual 预设使用，与自动块按坐标契约混排。
/// </para>
/// </summary>
public sealed record ChunkPolicy(
    string? Preset = null,
    ChunkSizingOverride? Sizing = null,
    int? OverlapPercent = null,
    bool? ParentChild = null,
    int? TableRowsPerChunk = null,
    AiKnowledgeChunkPipelineExecution? Pipeline = null,
    IReadOnlyList<AiKnowledgeManualChunkBoundary>? ManualBoundaries = null);
