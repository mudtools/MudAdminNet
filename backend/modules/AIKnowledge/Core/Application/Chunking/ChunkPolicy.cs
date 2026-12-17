namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 分块策略覆盖：全部可选，缺省即沿用全局 <c>AiRagOptions</c>。
/// <para>只描述「怎么切」，不携带正文或归属标识（见 <see cref="ChunkRequest"/>）。</para>
/// </summary>
public sealed record ChunkPolicy(
    string? Preset = null,
    ChunkSizingOverride? Sizing = null,
    int? OverlapPercent = null,
    bool? ParentChild = null,
    int? TableRowsPerChunk = null);
