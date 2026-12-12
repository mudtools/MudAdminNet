using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 分块策略：把一段纯文本切成若干 <see cref="TextChunk"/>。
/// </summary>
public interface IChunkingStrategy
{
    /// <summary>策略标识（与配置值对应）。</summary>
    string Name { get; }

    /// <summary>
    /// 是否需要调用方预先提供句向量（语义分块为 true）。
    /// <para>
    /// 索引器据此决定是否先对句子做一次 embedding；其余策略恒为 false，不产生额外成本。
    /// </para>
    /// </summary>
    bool RequiresSentenceEmbeddings => false;

    /// <summary>切分文本；返回块顺序即文档顺序。</summary>
    IReadOnlyList<TextChunk> Chunk(string text, ChunkingOptions options);

    /// <summary>
    /// 按结构化片段切分；<paramref name="fullText"/> 必须与 <paramref name="sections"/> 同源
    /// （<c>fullText == string.Join("\n", sections.Select(s => s.Text))</c>），否则坐标无法回链。
    /// <para>
    /// 默认实现忽略 <paramref name="sections"/> 直接按全文切分（Recursive/TokenAware 的坐标本就是全文坐标）；
    /// <c>Hierarchical</c> 与 <c>Semantic</c> 覆写本方法以回填 <see cref="TextChunk.Heading"/>/<see cref="TextChunk.Page"/>。
    /// </para>
    /// </summary>
    IReadOnlyList<TextChunk> ChunkSections(IReadOnlyList<DocumentSection> sections, string fullText,
        ChunkingOptions options)
        => Chunk(fullText, options);
}
