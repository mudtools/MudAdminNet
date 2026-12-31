using MudAdmin.Modules.AiKnowledge.Application.Chunking.Pipeline;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 生效切块策略的唯一快照：由库级设置、全局选项与绑定管线快照一次性解析，
/// 切块门控、句向量需求、增强开关、父子目标校验与索引摘要都只读本实例。
/// </summary>
public sealed record EffectiveChunkingSpec(
    string Source,
    long? PipelineVersionId,
    string? PipelineHash,
    string Strategy,
    string? ChunkingPreset,
    string SizingUnit,
    int TargetChars,
    int OverlapChars,
    int TargetTokens,
    int OverlapTokens,
    int? ChunkOverlapPercent,
    IReadOnlyList<string>? Delimiters,
    IReadOnlyList<string>? ChildrenDelimiters,
    int TableContextSize,
    int ImageContextSize,
    int? TableRowsPerChunk,
    bool ParentChildEnabled,
    int ParentTargetChars,
    bool AutoKeywords,
    bool AutoQuestions,
    bool AutoSummary,
    string? ManualBoundariesHash,
    string? TokenizerAssetId,
    string? ChunkTokenizerModel,
    double SemanticBreakpointPercentile,
    bool SemanticCrossSectionBreak)
{
    public const string SourceManual = "manual";
    public const string SourcePipelineDsl = "pipeline_dsl";
    public const string SourcePipelineTemplate = "pipeline_template";
    public const string SourceLibrary = "library";

    public const string UnitChars = "char";
    public const string UnitTokens = "token";

    /// <summary>语义类策略需要预计算句向量；由策略解析结果一次算好，禁止各处重复判定。</summary>
    public bool RequiresSentenceEmbeddings { get; init; }

    /// <summary>
    /// 解析唯一生效切块参数：优先级为人工边界 &gt; DSL 管线 &gt; 模板管线 &gt; 库级 &gt; 全局默认。
    /// 管线绑定时库级切块字段不再参与取值，避免「改无关参数全库重建」与「改了却复用旧块」两类相反错误。
    /// </summary>
    public static EffectiveChunkingSpec Resolve(AiKnowledgeBase knowledge, AiRagOptions rag,
        AiKnowledgeChunkPipelineExecution? pipeline = null, string? manualBoundariesHash = null,
        string? tokenizerAssetId = null)
    {
        var preset = knowledge.ChunkingPreset;
        ChunkSizingOverride? sizing = new(knowledge.ChunkTargetChars, knowledge.ChunkOverlapChars);
        var overlapPercent = knowledge.ChunkOverlapPercent;
        var parentChild = knowledge.ParentChild ?? rag.ParentChildEnabled;
        var tableRowsPerChunk = knowledge.TableRowsPerChunk;
        var source = SourceLibrary;

        if (preset is not null && string.Equals(preset, AiKnowledgeChunkingPresets.Manual,
                StringComparison.OrdinalIgnoreCase))
        {
            source = SourceManual;
            parentChild = false;
        }

        if (pipeline?.TemplatePolicy is { } template)
        {
            // 管线是唯一事实源：快照未声明的字段回落全局默认，库级覆盖不再继承。
            source = SourcePipelineTemplate;
            preset = template.Preset;
            sizing = template.Sizing;
            overlapPercent = template.OverlapPercent;
            parentChild = template.ParentChild ?? rag.ParentChildEnabled;
            tableRowsPerChunk = template.TableRowsPerChunk;
        }
        else if (pipeline?.Dsl is { Operators.Count: > 0 } dsl)
        {
            source = SourcePipelineDsl;
            var first = dsl.Operators[0];
            preset = first is QaParseOperator ? AiKnowledgeChunkingPresets.Qa : null;
            parentChild = dsl.Operators.Any(op => op is ParentChildOperator);
            tableRowsPerChunk = first is TableRowsPerChunkOperator table ? table.Rows : null;
            if (first is SplitOperator { Mode: "length", Size: > 0 } length)
            {
                sizing = new ChunkSizingOverride(length.Size, null);
            }
            else
            {
                sizing = null;
            }
        }

        var (targetChars, overlapChars, targetTokens, overlapTokens, effectivePercent) =
            ResolveSizing(rag, sizing, overlapPercent);
        var strategy = ResolveStrategy(preset, rag, pipeline);
        var sizingUnit = string.Equals(strategy, AiRagOptions.ChunkingStrategyTokenAware,
            StringComparison.Ordinal)
            ? UnitTokens
            : UnitChars;
        var presetIsQa = string.Equals(preset, AiKnowledgeChunkingPresets.Qa, StringComparison.OrdinalIgnoreCase);
        // 管线来源不继承库级增强开关（快照未定义增强参数）；其余来源按「库级覆盖 ?? 全局默认」解析。
        var autoQuestions = presetIsQa
            ? false
            : source is SourcePipelineDsl or SourcePipelineTemplate
                ? rag.AutoQuestions
                : knowledge.AutoQuestions ?? rag.AutoQuestions;
        var requiresSentenceEmbeddings = string.Equals(strategy, AiRagOptions.ChunkingStrategySemantic,
            StringComparison.Ordinal);

        var spec = new EffectiveChunkingSpec(
            source,
            pipeline?.PipelineVersionId,
            pipeline?.Hash,
            strategy,
            preset,
            sizingUnit,
            targetChars,
            overlapChars,
            targetTokens,
            overlapTokens,
            effectivePercent,
            NormalizeList(rag.ChunkDelimiters),
            NormalizeList(rag.ChunkChildrenDelimiters),
            rag.TableContextSize,
            rag.ImageContextSize,
            tableRowsPerChunk,
            parentChild,
            rag.ParentChunkTargetChars,
            rag.AutoKeywords,
            autoQuestions,
            rag.AutoSummary,
            NormalizeManualHash(manualBoundariesHash),
            tokenizerAssetId,
            rag.ChunkTokenizerModel,
            rag.SemanticBreakpointPercentile,
            rag.SemanticCrossSectionBreak)
        {
            RequiresSentenceEmbeddings = requiresSentenceEmbeddings
        };
        spec.EnsureParentTargetCoversChildren();
        return spec;
    }

    /// <summary>
    /// 构造切块执行策略：预设、尺寸、父子与表格行直接取自快照，执行期不再重复推导生效值。
    /// </summary>
    public ChunkPolicy ToChunkPolicy(AiKnowledgeDocument document,
        AiKnowledgeChunkPipelineExecution? pipeline)
    {
        var preset = ChunkingPreset;
        var manualBoundaries = string.Equals(preset, AiKnowledgeChunkingPresets.Manual,
                StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(document.ManualBoundariesJson)
            ? AiKnowledgeManualChunkBoundaries.Parse(document.ManualBoundariesJson!)
            : null;
        return new ChunkPolicy(preset, new ChunkSizingOverride(TargetChars, OverlapChars),
            OverlapPercent: null, ParentChildEnabled, TableRowsPerChunk, pipeline, manualBoundaries);
    }

    private static (int TargetChars, int OverlapChars, int TargetTokens, int OverlapTokens, int? Percent)
        ResolveSizing(AiRagOptions rag, ChunkSizingOverride? sizing, int? overlapPercent)
    {
        var (targetChars, overlapChars) = AiKnowledgeChunkSizing.Resolve(sizing?.TargetChars,
            sizing?.OverlapChars, rag.ChunkTargetChars, rag.ChunkOverlapChars);
        var effectivePercent = overlapPercent ?? rag.ChunkOverlappedPercent;
        var targetTokens = rag.ChunkTargetTokens;
        var overlapTokens = rag.ChunkOverlapTokens;
        if (effectivePercent is >= 0 and <= 50)
        {
            overlapChars = Math.Max(0, (int)Math.Round(targetChars * effectivePercent.Value / 100d));
            overlapTokens = Math.Max(0, (int)Math.Round(rag.ChunkTargetTokens * effectivePercent.Value / 100d));
        }

        return (targetChars, overlapChars, targetTokens, overlapTokens, effectivePercent);
    }

    private static string ResolveStrategy(string? preset, AiRagOptions rag,
        AiKnowledgeChunkPipelineExecution? pipeline)
    {
        if (pipeline?.Dsl is { Operators.Count: > 0 } dsl)
        {
            return dsl.Operators[0] switch
            {
                SplitOperator split => string.Equals(split.Mode, "sentence", StringComparison.Ordinal)
                    ? AiRagOptions.ChunkingStrategySemantic
                    : AiRagOptions.ChunkingStrategyRecursive,
                TitleHierarchyOperator => AiRagOptions.ChunkingStrategyHierarchical,
                _ => AiRagOptions.ChunkingStrategyRecursive
            };
        }

        if (string.IsNullOrWhiteSpace(preset))
        {
            return rag.ChunkingStrategy;
        }

        return preset.Trim().ToLowerInvariant() switch
        {
            AiKnowledgeChunkingPresets.Paper or AiKnowledgeChunkingPresets.Laws
                or AiKnowledgeChunkingPresets.Outline => AiRagOptions.ChunkingStrategyHierarchical,
            AiKnowledgeChunkingPresets.Summary or AiKnowledgeChunkingPresets.Enriched =>
                AiRagOptions.ChunkingStrategySemantic,
            _ => AiRagOptions.ChunkingStrategyRecursive
        };
    }

    /// <summary>
    /// 父子硬约束：父目标不得小于子块目标。token 模式无法在切块前精确换算字符，
    /// 按「1 token 至少 2 字符」保守取的下界校验，避免父块比子块还小导致父子模型自相矛盾。
    /// </summary>
    private void EnsureParentTargetCoversChildren()
    {
        if (!ParentChildEnabled || ParentTargetChars <= 0)
        {
            return;
        }

        var childFloor = SizingUnit == UnitTokens
            ? Math.Max(TargetChars, TargetTokens * 2)
            : TargetChars;
        if (ParentTargetChars < childFloor)
        {
            throw new DomainException(
                $"父子分块的父目标字符数必须不小于子块目标（当前父目标 {ParentTargetChars}，" +
                $"子块目标下界 {childFloor}，单位 {SizingUnit}）");
        }
    }

    private static string[]? NormalizeList(IReadOnlyList<string>? values)
    {
        if (values is null)
        {
            return null;
        }

        var normalized = values.Where(value => !string.IsNullOrEmpty(value)).ToArray();
        return normalized.Length == 0 ? null : normalized;
    }

    private static string? NormalizeManualHash(string? hash)
        => string.IsNullOrWhiteSpace(hash) ? IndexDigest.NoProofreadHash : hash;
}
