using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 分块门面：解析预设与调参、装配各协作者，并在出口统一做区域语义、坐标回填与坐标契约自检。
/// <para>算法本体已下沉到 TablePresetChunker / ParentChildChunker / PresentationChunker /
/// RegionSemanticApplier / ChunkCoordinateFiller，门面只做编排。</para>
/// </summary>
public sealed partial class KnowledgeChunker(
    IOptions<AiRagOptions> ragOptions,
    ILogger<KnowledgeChunker>? logger = null)
{
    /// <summary>按当前配置切分纯文本（无结构化片段）；空文本抛出领域异常由索引器收口为失败。</summary>
    public IReadOnlyList<TextChunk> Chunk(string text)
        => Chunk(new ChunkRequest([], text), new ChunkPolicy());

    /// <summary>按结构化片段切分；等价于 <see cref="Chunk(ChunkRequest, ChunkPolicy, ICollection{string}?)"/>（保留既有调用点语义）。</summary>
    public IReadOnlyList<TextChunk> ChunkDocument(IReadOnlyList<DocumentSection> sections, string text)
        => Chunk(new ChunkRequest(sections, text), new ChunkPolicy());

    /// <summary>
    /// 索引入口：先按 <see cref="ChunkPolicy.Preset"/> 决定整篇/问答/表格/演示等特例与策略，
    /// 再按 <see cref="ChunkPolicy.ParentChild"/>（正交开关）决定是否做父子二次切分，最后统一收尾。
    /// </summary>
    public IReadOnlyList<TextChunk> Chunk(ChunkRequest request, ChunkPolicy? policy = null,
        ICollection<string>? notes = null)
    {
        policy ??= new ChunkPolicy();
        var text = request.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new DomainException("文档未包含可索引文本");
        }

        // manual/dsl 依赖切块管线快照，本期仅留枚举位：显式拒绝，避免静默按全局策略误切。
        if (IsPreset(policy.Preset, AiKnowledgeChunkingPresets.Manual)
            || IsPreset(policy.Preset, AiKnowledgeChunkingPresets.Dsl))
        {
            throw new DomainException($"预设「{policy.Preset}」需绑定切块管线后启用");
        }

        var options = BuildOptions(policy.Sizing, policy.OverlapPercent) with
        {
            SentenceVectors = request.SentenceVectors
        };
        if (IsPreset(policy.Preset, AiKnowledgeChunkingPresets.One))
        {
            // one：整文件一块（预发布阶段按预设语义直出，不再二次切分）。
            return Finalize(request, [WholeDocumentChunk(text)]);
        }
        if (IsPreset(policy.Preset, AiKnowledgeChunkingPresets.Qa))
        {
            // qa：纯规则按问答对成块，必须在“短文档整篇成块”短路之前处理，否则一行 FAQ 会被整篇吞掉。
            if (QaChunkParser.Supports(request.FileName))
            {
                var qa = QaChunkParser.Chunk(text);
                if (qa.SkippedPairs > 0)
                {
                    if (logger is not null)
                    {
                        Log.QaSkippedPairs(logger, qa.SkippedPairs);
                    }
                    notes?.Add($"问答分块跳过 {qa.SkippedPairs} 行无效内容");
                }
                return Finalize(request, qa.Chunks);
            }

            // 仅对 txt/csv/md 生效；其他类型回落递归分块（沿用全局策略）。
            if (logger is not null)
            {
                Log.QaUnsupportedFile(logger, request.FileName ?? string.Empty);
            }
        }
        // B3 通用短路：全文不超过一个目标块时直接整篇成块，避免 1 段碎片（对所有预设与全局策略生效）。
        if (text.Length <= options.TargetChars)
        {
            return Finalize(request, [WholeDocumentChunk(text)]);
        }

        var parentChildEnabled = policy.ParentChild ?? ragOptions.Value.ParentChildEnabled;
        var strategy = Resolve(policy.Preset);
        // table 预设 + 库级行粒度：表格区域前置按数据行切片，表头进 PrefixText。
        // 仅在非父子模式下启用——父子会在区域内部再切一次，与行粒度叠加会破坏“一片 N 行”的语义。
        if (IsPreset(policy.Preset, AiKnowledgeChunkingPresets.Table)
            && policy.TableRowsPerChunk is > 0
            && !parentChildEnabled)
        {
            var tableChunks = TablePresetChunker.TryChunk(request.Sections, text,
                policy.TableRowsPerChunk.Value, options, strategy);
            if (tableChunks is not null)
            {
                return Finalize(request, tableChunks);
            }
        }

        var chunks = IsPreset(policy.Preset, AiKnowledgeChunkingPresets.Presentation)
                     || IsPreset(policy.Preset, AiKnowledgeChunkingPresets.Picture)
            ? PresentationChunker.Chunk(request.Sections, text, options, notes,
                ragOptions.Value.PageChunkSoftLimit, logger)
            : parentChildEnabled
                ? ParentChildChunker.Chunk(request.Sections, text, strategy, options,
                    request.KnowledgeId, request.DocumentId, ragOptions.Value.ParentChunkTargetChars)
                : strategy.ChunkSections(request.Sections, text, options);
        return Finalize(request, chunks);
    }

    /// <summary>整篇成块（one 预设与全文短路共用）：不再额外物化父行，避免父子模型下父块与子块重合重复正文。</summary>
    private static TextChunk WholeDocumentChunk(string text)
    {
        var trimmed = TextSpans.Trim(text, 0, text.Length);
        var body = text[trimmed.Start..trimmed.End];
        return new TextChunk
        {
            Text = body,
            PrefixText = string.Empty,
            ChunkIndex = 0,
            StartPosition = trimmed.Start,
            EndPosition = trimmed.End
        };
    }

    /// <summary>指定预设/策略是否需要调用方预计算句向量（父子模式下语义策略同样需要）。</summary>
    public bool RequiresSentenceEmbeddings(string? preset) => Resolve(preset).RequiresSentenceEmbeddings;

    /// <summary>
    /// 语义分块的句子拆分：超长无标点段落按目标字符上限硬切，避免单块超 embedding 上限。
    /// 句拆分上限必须与分块目标取同一生效值，否则会切出超限块。
    /// </summary>
    public IReadOnlyList<SentenceSpan> SplitSentences(string text, ChunkSizingOverride? sizing = null)
        => SemanticChunker.SplitSentences(text, BuildOptions(sizing).TargetChars);

    private IReadOnlyList<TextChunk> Finalize(ChunkRequest request, IReadOnlyList<TextChunk> source)
        => EnsureContract(request.Text,
            ChunkCoordinateFiller.Fill(request.Sections, request.Text,
                RegionSemanticApplier.Apply(request.Sections, request.Text, source)));

    private static bool IsPreset(string? preset, string expected)
        => string.Equals(preset, expected, StringComparison.OrdinalIgnoreCase);

    private IChunkingStrategy Resolve(string? preset)
    {
        return preset?.Trim().ToLowerInvariant() switch
        {
            AiKnowledgeChunkingPresets.Paper => new HierarchicalMergerChunkingStrategy(),
            AiKnowledgeChunkingPresets.Laws => new HierarchicalMergerChunkingStrategy(),
            AiKnowledgeChunkingPresets.Outline => new HierarchicalMergerChunkingStrategy(),
            AiKnowledgeChunkingPresets.Summary => new SemanticChunkingStrategy(logger),
            AiKnowledgeChunkingPresets.Enriched => new SemanticChunkingStrategy(logger),
            AiKnowledgeChunkingPresets.Table => new RecursiveChunkingStrategy(),
            AiKnowledgeChunkingPresets.Presentation => new RecursiveChunkingStrategy(),
            AiKnowledgeChunkingPresets.Picture => new RecursiveChunkingStrategy(),
            AiKnowledgeChunkingPresets.Email => new RecursiveChunkingStrategy(),
            AiKnowledgeChunkingPresets.One => new RecursiveChunkingStrategy(),
            AiKnowledgeChunkingPresets.Qa => new RecursiveChunkingStrategy(),
            AiKnowledgeChunkingPresets.Manual or AiKnowledgeChunkingPresets.Dsl => throw new DomainException(
                $"预设「{preset}」需绑定切块管线后启用"),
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
        var overlapTokens = rag.ChunkOverlapTokens;
        // B4：库级百分比优先于全局默认，再优先于固定重叠值；限定 0–50，落到这里必然 ≤ 目标一半。
        var effectivePercent = overlapPercent ?? rag.ChunkOverlappedPercent;
        if (effectivePercent is >= 0 and <= 50)
        {
            overlapChars = Math.Max(0, (int)Math.Round(targetChars * effectivePercent.Value / 100d));
            overlapTokens = Math.Max(0, (int)Math.Round(rag.ChunkTargetTokens * effectivePercent.Value / 100d));
        }
        return new ChunkingOptions
        {
            TargetChars = targetChars,
            OverlapChars = overlapChars,
            TargetTokens = rag.ChunkTargetTokens,
            OverlapTokens = overlapTokens,
            Delimiters = rag.ChunkDelimiters,
            OverlappedPercent = effectivePercent,
            ChildrenDelimiters = rag.ChunkChildrenDelimiters,
            TableContextSize = rag.TableContextSize,
            ImageContextSize = rag.ImageContextSize,
            TokenizerModel = rag.ChunkTokenizerModel,
            BreakpointPercentile = rag.SemanticBreakpointPercentile,
            CrossSectionBreak = rag.SemanticCrossSectionBreak
        };
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "qa 预设仅支持 txt/csv/md，已回落递归分块：{FileName}")]
        public static partial void QaUnsupportedFile(ILogger logger, string fileName);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "问答分块跳过 {Skipped} 行无效内容（空问答对或无法归属的坏行）")]
        public static partial void QaSkippedPairs(ILogger logger, int skipped);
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
    /// 按名称解析策略；未知或空值直接抛 DomainException——静默回退会让调试结果与实际索引不一致，比崩溃更坏。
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
