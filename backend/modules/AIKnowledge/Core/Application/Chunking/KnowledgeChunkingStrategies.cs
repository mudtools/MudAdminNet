using Microsoft.Extensions.Logging;

using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 策略解析、已知取值判定与分块调参装配：门面与配置校验共用同一事实源，避免两处口径漂移。
/// </summary>
public static class KnowledgeChunkingStrategies
{
    public const string Recursive = AiRagOptions.ChunkingStrategyRecursive;
    public const string TokenAware = AiRagOptions.ChunkingStrategyTokenAware;
    public const string Hierarchical = AiRagOptions.ChunkingStrategyHierarchical;
    public const string Semantic = AiRagOptions.ChunkingStrategySemantic;

    /// <summary>
    /// 按名称解析策略；未匹配到显式策略名时回落全局配置策略；仍无法解析则抛 DomainException——
    /// 静默回退会让调试结果与实际索引不一致，比崩溃更坏。
    /// </summary>
    public static IChunkingStrategy Resolve(string? name, AiRagOptions? rag = null, ILogger? logger = null)
    {
        if (TryResolve(name, logger, out var matched))
        {
            return matched;
        }

        if (rag is not null && TryResolve(rag.ChunkingStrategy, logger, out var fallback))
        {
            return fallback;
        }

        throw new DomainException($"未知的分块策略：{name}");
    }

    /// <summary>
    /// 按切块预设解析策略：结构化预设（论文/法规/大纲走层级合并，摘要/富化走语义）映射到具体算法，
    /// 其余预设沿用递归策略；manual/dsl 必须由管线驱动，单独出现直接抛错。
    /// </summary>
    public static IChunkingStrategy ResolvePreset(string? preset, AiRagOptions rag, ILogger? logger = null)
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
            _ => Resolve(rag.ChunkingStrategy, rag, logger)
        };
    }

    /// <summary>是否为受支持的策略名。</summary>
    public static bool IsKnown(string? name)
        => string.Equals(name, Recursive, StringComparison.OrdinalIgnoreCase)
           || string.Equals(name, TokenAware, StringComparison.OrdinalIgnoreCase)
           || string.Equals(name, Hierarchical, StringComparison.OrdinalIgnoreCase)
           || string.Equals(name, Semantic, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 生效分块调参：目标字符/重叠字符、重叠百分比与全局默认合并成同一份选项，
    /// 保证切块、句拆分与写入侧取值域一致。
    /// </summary>
    public static ChunkingOptions BuildOptions(AiRagOptions rag, ChunkSizingOverride? sizing = null,
        int? overlapPercent = null)
    {
        // 与写入侧共用同一套取值域/配对规则，避免"接口放行、索引期才炸"。
        var (targetChars, overlapChars) = AiKnowledgeChunkSizing.Resolve(sizing?.TargetChars, sizing?.OverlapChars,
            rag.ChunkTargetChars, rag.ChunkOverlapChars);
        var overlapTokens = rag.ChunkOverlapTokens;
        // 库级百分比优先于全局默认，再优先于固定重叠值；限定 0–50，落到这里必然 ≤ 目标一半。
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

    private static bool TryResolve(string? name, ILogger? logger, out IChunkingStrategy strategy)
    {
        if (string.Equals(name, TokenAware, StringComparison.OrdinalIgnoreCase))
        {
            strategy = new TokenAwareChunkingStrategy();
            return true;
        }

        if (string.Equals(name, Hierarchical, StringComparison.OrdinalIgnoreCase))
        {
            strategy = new HierarchicalMergerChunkingStrategy();
            return true;
        }

        if (string.Equals(name, Semantic, StringComparison.OrdinalIgnoreCase))
        {
            strategy = new SemanticChunkingStrategy(logger);
            return true;
        }

        if (string.Equals(name, Recursive, StringComparison.OrdinalIgnoreCase))
        {
            strategy = new RecursiveChunkingStrategy();
            return true;
        }

        strategy = null!;
        return false;
    }
}
