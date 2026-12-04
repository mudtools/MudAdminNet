namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 分块结果（模块内富模型）。
/// <para>
/// P0 尚无结构化解析，<see cref="StartPosition"/>/<see cref="EndPosition"/> 为相对全文的
/// UTF-16 字符区间；<see cref="Heading"/>/<see cref="Page"/> 预留（P2 结构化解析后填充）。
/// 引用可借位置回链原文区间。
/// </para>
/// </summary>
public sealed record TextChunk
{
    /// <summary>块正文。</summary>
    public required string Text { get; init; }

    /// <summary>块在所属文档内的 0 基序号。</summary>
    public required int ChunkIndex { get; init; }

    /// <summary>块在源文本中的起始字符偏移（含）。</summary>
    public int StartPosition { get; init; }

    /// <summary>块在源文本中的结束字符偏移（不含）。</summary>
    public int EndPosition { get; init; }

    /// <summary>所属标题（P2 结构化解析前为 null）。</summary>
    public string? Heading { get; init; }

    /// <summary>所属页码（PDF 等分页格式；无分页概念时为 null）。</summary>
    public int? Page { get; init; }

    /// <summary>父子分块时本块所属父块正文（用于检索时喂养更大上下文）；非父子模式为 null。</summary>
    public string? ParentText { get; init; }
}
