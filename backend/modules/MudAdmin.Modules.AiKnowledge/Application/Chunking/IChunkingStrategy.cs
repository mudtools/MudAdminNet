namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 分块策略：把一段纯文本切成若干 <see cref="TextChunk"/>。
/// </summary>
public interface IChunkingStrategy
{
    /// <summary>策略标识（与配置值对应）。</summary>
    string Name { get; }

    /// <summary>切分文本；返回块顺序即文档顺序。</summary>
    IReadOnlyList<TextChunk> Chunk(string text, ChunkingOptions options);
}
