using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 分块门面：按 <see cref="AiRagOptions"/> 选择策略并切分文档正文。
/// 替代原静态 <c>AiKnowledgeTextChunker</c>（未发布，直接替换，不保留旧路径）。
/// </summary>
public sealed class KnowledgeChunker(
    IOptions<AiRagOptions> ragOptions,
    ILogger<KnowledgeChunker>? logger = null)
{
    /// <summary>按当前配置切分纯文本（无结构化片段）；空文本抛出领域异常由索引器收口为失败。</summary>
    public IReadOnlyList<TextChunk> Chunk(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new DomainException("文档未包含可索引文本");
        }

        return EnsureContract(text, Resolve(null).Chunk(text, BuildOptions()));
    }

    /// <summary>
    /// 索引入口：先按 <c>ChunkingStrategy</c> 选策略，再按 <c>ParentChildEnabled</c> 决定是否做父子二次切分
    /// （父子是正交开关，不再隐式覆盖分块策略）。
    /// </summary>
    /// <param name="sections">结构化片段；与 <paramref name="text"/> 同源。</param>
    /// <param name="text">全文。</param>
    /// <param name="sentenceVectors">语义策略所需的预计算句向量；其余策略忽略。</param>
    /// <param name="sizing">知识库级数值覆盖；缺省表示全用全局值。</param>
    /// <param name="preset">库级场景预设；缺省表示沿用全局策略。</param>
    /// <param name="overlapPercent">库级重叠百分比（0–50）；缺省表示沿用固定重叠字符数。</param>
    public IReadOnlyList<TextChunk> ChunkForIndex(IReadOnlyList<DocumentSection> sections, string text,
        IReadOnlyList<SentenceVector>? sentenceVectors = null, ChunkSizingOverride? sizing = null,
        string? preset = null, int? overlapPercent = null)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new DomainException("文档未包含可索引文本");
        }

        var options = BuildOptions(sizing, overlapPercent) with { SentenceVectors = sentenceVectors };
        if (string.Equals(preset, AiKnowledgeChunkingPresets.One, StringComparison.OrdinalIgnoreCase))
        {
            // one：整文件一块（预发布阶段按预设语义直出，不再二次切分）。
            var trimmed = TextSpans.Trim(text, 0, text.Length);
            return EnsureContract(text,
                [new TextChunk
                {
                    Text = text[trimmed.Start..trimmed.End],
                    PrefixText = string.Empty,
                    ChunkIndex = 0,
                    StartPosition = trimmed.Start,
                    EndPosition = trimmed.End
                }]);
        }
        // B3 通用短路：分块后总长不超过一个目标块时直接整篇成块，避免 1 段碎片。
        if (!string.IsNullOrWhiteSpace(preset) && text.Length <= options.TargetChars)
        {
            var trimmed = TextSpans.Trim(text, 0, text.Length);
            return EnsureContract(text,
                [new TextChunk
                {
                    Text = text[trimmed.Start..trimmed.End],
                    PrefixText = string.Empty,
                    ChunkIndex = 0,
                    StartPosition = trimmed.Start,
                    EndPosition = trimmed.End
                }]);
        }

        var presentation = string.Equals(preset, AiKnowledgeChunkingPresets.Presentation,
            StringComparison.OrdinalIgnoreCase);
        var strategy = Resolve(preset);
        var chunks = presentation
            ? ChunkPresentation(sections, text, options)
            : ragOptions.Value.ParentChildEnabled
                ? ChunkParentChild(sections, text, strategy, options)
                : strategy.ChunkSections(sections, text, options);
        return EnsureContract(text, chunks);
    }

    /// <summary>按结构化片段切分；等价于 <see cref="ChunkForIndex"/>（保留既有调用点语义）。</summary>
    public IReadOnlyList<TextChunk> ChunkDocument(IReadOnlyList<DocumentSection> sections, string text)
        => ChunkForIndex(sections, text);

    /// <summary>当前策略是否需要调用方预计算句向量（父子模式下语义策略同样需要）。</summary>
    public bool RequiresSentenceEmbeddings => Resolve(null).RequiresSentenceEmbeddings;

    /// <summary>语义分块的句子拆分：超长无标点段落按目标字符上限硬切，避免单块超 embedding 上限。</summary>
    /// <param name="text">全文。</param>
    /// <param name="sizing">
    /// 知识库级数值覆盖。句拆分上限必须与分块目标取同一个生效值，
    /// 否则语义策略会按全局上限切句、再按覆盖值分块，切出超限块。
    /// </param>
    public IReadOnlyList<SentenceSpan> SplitSentences(string text, ChunkSizingOverride? sizing = null)
        => SemanticChunker.SplitSentences(text, BuildOptions(sizing).TargetChars);

    /// <summary>
    /// 父子分块：父块按 section 边界切（不跨章节），子块在父块正文内按当前策略再切，
    /// 子块继承父块的 <see cref="TextChunk.Heading"/>/<see cref="TextChunk.Page"/>，并携带父块正文
    /// （<see cref="TextChunk.ParentText"/>），命中子块即可以父块正文喂上下文。
    /// 位置仍为全文坐标，引用回链到命中子块。
    /// </summary>
    private List<TextChunk> ChunkParentChild(IReadOnlyList<DocumentSection> sections, string text,
        IChunkingStrategy childStrategy, ChunkingOptions options)
    {
        var rag = ragOptions.Value;
        var parentStrategy = new RecursiveChunkingStrategy();
        var parentOptions = options with
        {
            // 父块必须严格大于<b>生效</b>的子块目标（覆盖后全局 ChunkTargetChars 不再是唯一事实）：
            // 否则知识库把目标字符数调大到超过 ParentChunkTargetChars 时，父块会小于子块，父子语义反转。
            TargetChars = Math.Max(options.TargetChars + 1, rag.ParentChunkTargetChars),
            OverlapChars = 0,
            SentenceVectors = null
        };

        var regions = sections is { Count: > 0 }
            ? SectionRegions.Build(sections, text)
            : new List<SectionRegion> { new(0, text.Length, null, null, null) };

        var result = new List<TextChunk>();
        foreach (var region in regions)
        {
            var regionParents = parentStrategy.Chunk(text[region.Start..region.End], parentOptions);
            foreach (var parent in regionParents)
            {
                var parentStart = region.Start + parent.StartPosition;
                var parentEnd = region.Start + parent.EndPosition;
                var parentBody = text[parentStart..parentEnd];
                var childOptions = options with
                {
                    SentenceVectors = SliceSentenceVectors(options.SentenceVectors, parentStart, parentEnd)
                };
                foreach (var child in childStrategy.Chunk(parentBody, childOptions))
                {
                    result.Add(child with
                    {
                        ChunkIndex = result.Count,
                        StartPosition = parentStart + child.StartPosition,
                        EndPosition = parentStart + child.EndPosition,
                        Heading = region.Heading,
                        Page = region.Page,
                        ParentText = parent.Text
                    });
                }
            }
        }

        if (result.Count == 0)
        {
            throw new DomainException("文档未包含可索引文本");
        }

        return result;
    }

    /// <summary>把全文句向量裁到父块区间内并平移为父块局部坐标（父子 + 语义叠加时使用）。</summary>
    private static SentenceVector[]? SliceSentenceVectors(IReadOnlyList<SentenceVector>? sentenceVectors,
        int start, int end)
    {
        if (sentenceVectors is null || sentenceVectors.Count == 0)
        {
            return null;
        }

        var sliced = sentenceVectors
            .Where(item => item.Span.Start >= start && item.Span.End <= end)
            .Select(item => new SentenceVector(
                new SentenceSpan(item.Span.Text, item.Span.Start - start, item.Span.End - start), item.Vector))
            .ToArray();
        return sliced.Length == 0 ? null : sliced;
    }

    /// <summary>
    /// 演示/画册预设：每个结构化片段（页）一块；单页超目标时沿用递归护栏在页内切分。
    /// 位置保持全文坐标，Heading/Page 继承片段元数据。
    /// </summary>
    private static List<TextChunk> ChunkPresentation(IReadOnlyList<DocumentSection> sections, string text,
        ChunkingOptions options)
    {
        var regions = sections is { Count: > 0 }
            ? SectionRegions.Build(sections, text)
            : [new SectionRegion(0, text.Length, null, null, null)];
        var recursive = new RecursiveChunkingStrategy();
        var result = new List<TextChunk>();
        foreach (var region in regions)
        {
            var body = text[region.Start..region.End];
            if (string.IsNullOrWhiteSpace(body))
            {
                continue;
            }

            var regionOptions = options with { OverlapChars = 0, OverlapPercent = null };
            foreach (var chunk in recursive.Chunk(body, regionOptions))
            {
                result.Add(chunk with
                {
                    ChunkIndex = result.Count,
                    StartPosition = region.Start + chunk.StartPosition,
                    EndPosition = region.Start + chunk.EndPosition,
                    Heading = region.Heading,
                    Page = region.Page
                });
            }
        }

        if (result.Count == 0)
        {
            throw new DomainException("文档未包含可索引文本");
        }

        return result;
    }

    private IChunkingStrategy Resolve(string? preset)
    {
        return preset?.Trim().ToLowerInvariant() switch
        {
            AiKnowledgeChunkingPresets.Paper => new HierarchicalMergerChunkingStrategy(),
            AiKnowledgeChunkingPresets.Laws => new HierarchicalMergerChunkingStrategy(),
            AiKnowledgeChunkingPresets.Table => new RecursiveChunkingStrategy(),
            AiKnowledgeChunkingPresets.Presentation => new RecursiveChunkingStrategy(),
            AiKnowledgeChunkingPresets.One => new RecursiveChunkingStrategy(),
            _ => KnowledgeChunkingStrategies.Resolve(ragOptions.Value.ChunkingStrategy, logger),
        };
    }

    /// <summary>坐标契约自检开关：关闭后跳过逐块校验（仅排障用）。</summary>
    private IReadOnlyList<TextChunk> EnsureContract(string fullText, IReadOnlyList<TextChunk> chunks)
    {
        if (ragOptions.Value.ChunkCoordinateStrict)
        {
            ChunkCoordinateContract.Verify(fullText, chunks);
        }

        return chunks;
    }

    private ChunkingOptions BuildOptions(ChunkSizingOverride? sizing = null, int? overlapPercent = null)
    {
        var rag = ragOptions.Value;
        // 与写入侧共用同一套取值域/配对规则，避免"接口放行、索引期才炸"。
        var (targetChars, overlapChars) = AiKnowledgeChunkSizing.Resolve(sizing?.TargetChars, sizing?.OverlapChars,
            rag.ChunkTargetChars, rag.ChunkOverlapChars);
        // B4：百分比优先，并受"重叠 ≤ 目标一半"护栏约束（超出回落固定值）。
        if (overlapPercent is >= 0 and <= 50)
        {
            overlapChars = Math.Min(targetChars / 2,
                Math.Max(0, (int)Math.Round(targetChars * overlapPercent.Value / 100d)));
        }
        return new ChunkingOptions
        {
            TargetChars = targetChars,
            OverlapChars = overlapChars,
            OverlapPercent = overlapPercent,
            TargetTokens = rag.ChunkTargetTokens,
            OverlapTokens = rag.ChunkOverlapTokens,
            TokenizerModel = rag.ChunkTokenizerModel,
            BreakpointPercentile = rag.SemanticBreakpointPercentile,
            CrossSectionBreak = rag.SemanticCrossSectionBreak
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

    /// <summary>
    /// 按名称解析策略；<b>未知或空值直接抛 <see cref="DomainException"/></b>。
    /// <para>
    /// 静默回退会让"分段查看/召回调试"在非法配置下给出与实际索引完全不同的结果，比崩溃更坏；
    /// 配置自检（<c>ConfigConsistencyValidator</c>）已在启动期拦截非法值，运行期不会触达。
    /// </para>
    /// </summary>
    public static IChunkingStrategy Resolve(string? name, ILogger? logger = null)
    {
        if (string.Equals(name, TokenAware, StringComparison.OrdinalIgnoreCase))
        {
            return new TokenAwareChunkingStrategy();
        }

        if (string.Equals(name, Hierarchical, StringComparison.OrdinalIgnoreCase))
        {
            return new HierarchicalMergerChunkingStrategy();
        }

        if (string.Equals(name, Semantic, StringComparison.OrdinalIgnoreCase))
        {
            return new SemanticChunkingStrategy(logger);
        }

        if (string.Equals(name, Recursive, StringComparison.OrdinalIgnoreCase))
        {
            return new RecursiveChunkingStrategy();
        }

        throw new DomainException($"未知的分块策略：{name}");
    }

    /// <summary>是否为受支持的策略名。</summary>
    public static bool IsKnown(string? name)
        => string.Equals(name, Recursive, StringComparison.OrdinalIgnoreCase)
           || string.Equals(name, TokenAware, StringComparison.OrdinalIgnoreCase)
           || string.Equals(name, Hierarchical, StringComparison.OrdinalIgnoreCase)
           || string.Equals(name, Semantic, StringComparison.OrdinalIgnoreCase);
}
