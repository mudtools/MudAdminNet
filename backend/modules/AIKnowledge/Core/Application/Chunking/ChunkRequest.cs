using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 分块输入：正文与同源结构化片段。
/// <para>
/// 只描述「切什么」：<see cref="FileName"/> 供 qa 预设判定文件类型，
/// <see cref="KnowledgeId"/>/<see cref="DocumentId"/> 仅参与父块键生成。
/// 策略与调参归 <see cref="ChunkPolicy"/>，避免两类语义挤在同一参数表。
/// </para>
/// </summary>
public sealed record ChunkRequest(
    IReadOnlyList<DocumentSection> Sections,
    string Text,
    IReadOnlyList<SentenceVector>? SentenceVectors = null,
    string? FileName = null,
    long KnowledgeId = 0,
    long DocumentId = 0);
