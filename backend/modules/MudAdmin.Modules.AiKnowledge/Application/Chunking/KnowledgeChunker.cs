using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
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

        var options = BuildOptions();
        var strategy = KnowledgeChunkingStrategies.Resolve(ragOptions.Value.ChunkingStrategy);
        return strategy.Chunk(text, options);
    }

    /// <summary>
    /// 按结构化片段切分：Hierarchical 策略走标题树合并；其余策略忽略分段、直接按全文切分
    /// （Recursive/TokenAware 的位置本就是全文坐标）。
    /// </summary>
    public IReadOnlyList<TextChunk> ChunkDocument(IReadOnlyList<DocumentSection> sections, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new DomainException("文档未包含可索引文本");
        }

        var options = BuildOptions();
        if (string.Equals(ragOptions.Value.ChunkingStrategy, KnowledgeChunkingStrategies.Hierarchical,
                StringComparison.OrdinalIgnoreCase)
            && sections is { Count: > 0 })
        {
            return HierarchicalMergerChunkingStrategy.ChunkSections(sections, text, options);
        }

        var strategy = KnowledgeChunkingStrategies.Resolve(ragOptions.Value.ChunkingStrategy);
        return strategy.Chunk(text, options);
    }

    /// <summary>索引入口：父子 → 结构化/普通策略（语义由索引器异步驱动）。</summary>
    public IReadOnlyList<TextChunk> ChunkForIndex(IReadOnlyList<DocumentSection> sections, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new DomainException("文档未包含可索引文本");
        }
        if (ragOptions.Value.ParentChildEnabled)
        {
            return ChunkParentChild(text);
        }
        return ChunkDocument(sections, text);
    }

    /// <summary>是否为语义分块；父子模式下不启用（由索引器先算句向量再分组）。</summary>
    public bool UsesSemanticStrategy
        => !ragOptions.Value.ParentChildEnabled
           && string.Equals(ragOptions.Value.ChunkingStrategy, KnowledgeChunkingStrategies.Semantic,
               StringComparison.OrdinalIgnoreCase);

    /// <summary>语义分块的句子拆分：超长无标点段落按目标字符上限硬切，避免单块超 embedding 上限。</summary>
    public IReadOnlyList<SentenceSpan> SplitSentences(string text)
        => SemanticChunker.SplitSentences(text, ragOptions.Value.ChunkTargetChars);

    public IReadOnlyList<TextChunk> GroupSemantic(IReadOnlyList<SentenceSpan> sentences,
        IReadOnlyList<ReadOnlyMemory<float>> embeddings)
        => SemanticChunker.Group(sentences, embeddings, ragOptions.Value.ChunkTargetChars,
            ragOptions.Value.SemanticBreakpointPercentile);

    /// <summary>
    /// 父子分块：先用较大父块切全文，再在每个父块内切小（子）块；子块携带父块正文
    /// （<see cref="TextChunk.ParentText"/>），命中子块即可以父块正文喂上下文。
    /// 位置仍为全文坐标，引用回链到命中子块。
    /// </summary>
    public IReadOnlyList<TextChunk> ChunkParentChild(string text)
    {
        var rag = ragOptions.Value;
        var parentOptions = BuildOptions() with
        {
            TargetChars = Math.Max(rag.ChunkTargetChars + 1, rag.ParentChunkTargetChars),
            OverlapChars = 0
        };
        var parents = new RecursiveChunkingStrategy().Chunk(text, parentOptions);

        var childStrategy = KnowledgeChunkingStrategies.Resolve(rag.ChunkingStrategy);
        var childOptions = BuildOptions();
        var result = new List<TextChunk>();
        var chunkIndex = 0;
        foreach (var parent in parents)
        {
            // 子策略在父块文本内再切；Hierarchical 的纯文本回退等价递归，可直接用。
            foreach (var child in childStrategy.Chunk(parent.Text, childOptions))
            {
                result.Add(child with
                {
                    ChunkIndex = chunkIndex++,
                    StartPosition = parent.StartPosition + child.StartPosition,
                    EndPosition = parent.StartPosition + child.EndPosition,
                    ParentText = parent.Text
                });
            }
        }

        if (result.Count == 0)
        {
            throw new DomainException("文档未包含可索引文本");
        }
        return result;
    }

    private ChunkingOptions BuildOptions()
    {
        var rag = ragOptions.Value;
        return new ChunkingOptions
        {
            TargetChars = rag.ChunkTargetChars,
            OverlapChars = rag.ChunkOverlapChars,
            TargetTokens = rag.ChunkTargetTokens,
            OverlapTokens = rag.ChunkOverlapTokens,
            TokenizerModel = rag.ChunkTokenizerModel
        };
    }
}

/// <summary>策略解析与已知取值判定，供门面与配置校验共用同一事实源。</summary>
public static class KnowledgeChunkingStrategies
{
    public const string Recursive = AiRagOptions.ChunkingStrategyRecursive;
    public const string TokenAware = AiRagOptions.ChunkingStrategyTokenAware;
    public const string Hierarchical = AiRagOptions.ChunkingStrategyHierarchical;
    public const string Semantic = AiRagOptions.ChunkingStrategySemantic;

    /// <summary>按名称解析策略；未知或空值、以及 Semantic（异步专用）均回退 Recursive。</summary>
    public static IChunkingStrategy Resolve(string? name)
        => string.Equals(name, TokenAware, StringComparison.OrdinalIgnoreCase)
            ? new TokenAwareChunkingStrategy()
            : string.Equals(name, Hierarchical, StringComparison.OrdinalIgnoreCase)
                ? new HierarchicalMergerChunkingStrategy()
                : new RecursiveChunkingStrategy();

    /// <summary>是否为受支持的策略名。</summary>
    public static bool IsKnown(string? name)
        => string.Equals(name, Recursive, StringComparison.OrdinalIgnoreCase)
           || string.Equals(name, TokenAware, StringComparison.OrdinalIgnoreCase)
           || string.Equals(name, Hierarchical, StringComparison.OrdinalIgnoreCase)
           || string.Equals(name, Semantic, StringComparison.OrdinalIgnoreCase);
}
