using Microsoft.Extensions.Options;

using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 分块门面：按 <see cref="AiRagOptions"/> 选择策略并切分文档正文。
/// 替代原静态 <c>AiKnowledgeTextChunker</c>（未发布，直接替换，不保留旧路径）。
/// </summary>
public sealed class KnowledgeChunker(IOptions<AiRagOptions> ragOptions)
{
    /// <summary>按当前配置切分文本；空文本抛出领域异常由索引器收口为失败。</summary>
    public IReadOnlyList<TextChunk> Chunk(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new DomainException("文档未包含可索引文本");
        }

        var rag = ragOptions.Value;
        var options = new ChunkingOptions
        {
            TargetChars = rag.ChunkTargetChars,
            OverlapChars = rag.ChunkOverlapChars,
            TargetTokens = rag.ChunkTargetTokens,
            OverlapTokens = rag.ChunkOverlapTokens,
            TokenizerModel = rag.ChunkTokenizerModel
        };

        var strategy = KnowledgeChunkingStrategies.Resolve(rag.ChunkingStrategy);
        return strategy.Chunk(text, options);
    }
}

/// <summary>策略解析与已知取值判定，供门面与配置校验共用同一事实源。</summary>
public static class KnowledgeChunkingStrategies
{
    public const string Recursive = AiRagOptions.ChunkingStrategyRecursive;
    public const string TokenAware = AiRagOptions.ChunkingStrategyTokenAware;

    /// <summary>按名称解析策略；未知或空值按 Recursive 处理。</summary>
    public static IChunkingStrategy Resolve(string? name)
        => string.Equals(name, TokenAware, StringComparison.OrdinalIgnoreCase)
            ? new TokenAwareChunkingStrategy()
            : new RecursiveChunkingStrategy();

    /// <summary>是否为受支持的策略名。</summary>
    public static bool IsKnown(string? name)
        => string.Equals(name, Recursive, StringComparison.OrdinalIgnoreCase)
           || string.Equals(name, TokenAware, StringComparison.OrdinalIgnoreCase);
}
