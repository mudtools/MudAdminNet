using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Hosting.Configuration.Consistency.Rules;

/// <summary>
/// AI 知识库检索期参数：语义断点、token 窗口、重排、融合权重与查询增强护栏。
/// </summary>
internal sealed class AiKnowledgeRetrievalConfigRules : IConfigConsistencyRule
{
    public IReadOnlyList<ConfigIssue> Evaluate(ConfigCheckContext context)
    {
        var issues = new List<ConfigIssue>();

        var rag = context.GetSection("Ai:Rag");
        var ragDefaults = new AiRagOptions();

        var semanticPercentile = rag.GetValue("SemanticBreakpointPercentile", ragDefaults.SemanticBreakpointPercentile);
        if (semanticPercentile is < 0 or > 1)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:SemanticBreakpointPercentile 必须在 0~1 之间"));
        }
        var chunkTargetTokens = rag.GetValue("ChunkTargetTokens", ragDefaults.ChunkTargetTokens);
        var chunkOverlapTokens = rag.GetValue("ChunkOverlapTokens", ragDefaults.ChunkOverlapTokens);
        if (chunkTargetTokens <= 0 || chunkOverlapTokens < 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ChunkTargetTokens 必须为正数且 ChunkOverlapTokens 不能为负"));
        }
        else if (chunkOverlapTokens >= chunkTargetTokens)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ChunkTargetTokens 必须大于 ChunkOverlapTokens"));
        }
        else if (chunkOverlapTokens * 2 > chunkTargetTokens)
        {
            // token 窗口是真重叠（步长 = 窗口 - 重叠），过大不会像字符域那样膨胀块体积，但同样制造大量近重复窗口。
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ChunkOverlapTokens 不能超过 ChunkTargetTokens 的一半（重叠过大会制造大量近重复分段）"));
        }

        var rerankMaxCharsPerDocument = rag.GetValue("RerankMaxCharsPerDocument", ragDefaults.RerankMaxCharsPerDocument);
        var rerankMaxTotalChars = rag.GetValue("RerankMaxTotalChars", ragDefaults.RerankMaxTotalChars);
        if (rerankMaxCharsPerDocument <= 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:RerankMaxCharsPerDocument 必须为正数"));
        }
        if (rerankMaxTotalChars < rerankMaxCharsPerDocument)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:RerankMaxTotalChars 不得小于 RerankMaxCharsPerDocument"));
        }
        var redundancyThreshold = rag.GetValue("RedundancyThreshold", ragDefaults.RedundancyThreshold);
        if (redundancyThreshold is < 0 or > 1)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:RedundancyThreshold 必须在 0~1 之间"));
        }
        if (rag.GetValue("MaxContextTokens", ragDefaults.MaxContextTokens) < 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:MaxContextTokens 不能为负数（0 表示不限制）"));
        }
        var mmrLambda = rag.GetValue("MmrLambda", ragDefaults.MmrLambda);
        if (mmrLambda is < 0 or > 1)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:MmrLambda 必须在 0~1 之间"));
        }
        if (rag.GetValue("PgVectorHnswDimensionLimit", ragDefaults.PgVectorHnswDimensionLimit) <= 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:PgVectorHnswDimensionLimit 必须为正数"));
        }
        if (rag.GetValue("ParentChildEnabled", ragDefaults.ParentChildEnabled)
            && rag.GetValue("ParentChunkTargetChars", ragDefaults.ParentChunkTargetChars)
                <= rag.GetValue("ChunkTargetChars", ragDefaults.ChunkTargetChars))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ParentChunkTargetChars 必须大于 ChunkTargetChars（父块应大于子块）"));
        }
        var hybridSearchMode = rag.GetValue("HybridSearchMode", ragDefaults.HybridSearchMode);
        if (!new[]
            {
                AiRagOptions.HybridSearchModeAuto, AiRagOptions.HybridSearchModeLike,
                AiRagOptions.HybridSearchModeSqliteFts, AiRagOptions.HybridSearchModePostgresTrigram
            }
            .Contains(hybridSearchMode, StringComparer.OrdinalIgnoreCase))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:HybridSearchMode 仅支持 Auto、Like、SqliteFts、PostgresTrigram"));
        }
        var fusionMode = rag.GetValue("FusionMode", ragDefaults.FusionMode);
        if (!new[]
            {
                AiRagOptions.FusionModeWeightedSum, AiRagOptions.FusionModeRrf, AiRagOptions.FusionModeKnn
            }
            .Contains(fusionMode, StringComparer.OrdinalIgnoreCase))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:FusionMode 仅支持 WeightedSum、Rrf、Knn"));
        }
        if (rag.GetValue("VectorSimilarityWeight", ragDefaults.VectorSimilarityWeight) is < 0 or > 1)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:VectorSimilarityWeight 必须在 0~1 之间"));
        }
        // 文件名加权过大会让块向量偏离正文语义，上限 0.5。
        var fileNameEmbdWeight = rag.GetValue("FileNameEmbdWeight", ragDefaults.FileNameEmbdWeight);
        if (!double.IsFinite(fileNameEmbdWeight) || fileNameEmbdWeight is < 0 or > 0.5)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:FileNameEmbdWeight 必须在 0~0.5 之间（0 表示不加权）"));
        }
        // AI 知识库新增护栏（收窄口径）：越界值等于静默关闭能力
        if (rag.GetValue("QueryCondenseMaxHistoryTurns", ragDefaults.QueryCondenseMaxHistoryTurns) is < 1 or > 10)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:QueryCondenseMaxHistoryTurns 必须在 1~10 之间（多轮改写回看的历史轮次数）"));
        }
        if (rag.GetValue("QueryCondenseMaxOutputChars", ragDefaults.QueryCondenseMaxOutputChars) is < 16 or > 2000)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:QueryCondenseMaxOutputChars 必须在 16~2000 之间（改写结果过长会挤占检索预算）"));
        }
        if (rag.GetValue("QueryCondenseTimeoutSeconds", ragDefaults.QueryCondenseTimeoutSeconds) <= 0
            || rag.GetValue("QueryExpandTimeoutSeconds", ragDefaults.QueryExpandTimeoutSeconds) <= 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:QueryCondenseTimeoutSeconds 与 QueryExpandTimeoutSeconds 必须为正数"));
        }
        if (rag.GetValue("QueryExpandMaxVariants", ragDefaults.QueryExpandMaxVariants) is < 1 or > 10)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:QueryExpandMaxVariants 必须在 1~10 之间（每个变体都要额外走一次检索）"));
        }
        if (rag.GetValue("EmbeddingCacheTtlSeconds", ragDefaults.EmbeddingCacheTtlSeconds) <= 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:EmbeddingCacheTtlSeconds 必须为正数"));
        }
        if (rag.GetValue("VectorSyncMaxRetries", ragDefaults.VectorSyncMaxRetries) is < 0 or > 5)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:VectorSyncMaxRetries 必须在 0~5 之间（0 表示不重试）"));
        }
        if (rag.GetValue("VectorSyncRetryBaseMs", ragDefaults.VectorSyncRetryBaseMs) is < 1 or > 60000)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:VectorSyncRetryBaseMs 必须在 1~60000 之间（指数退避基数）"));
        }
        if (rag.GetValue("AutoKeywordsTopN", ragDefaults.AutoKeywordsTopN) is < 1 or > 20
            || rag.GetValue("AutoQuestionsTopN", ragDefaults.AutoQuestionsTopN) is < 1 or > 20)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:AutoKeywordsTopN 与 AutoQuestionsTopN 必须在 1~20 之间"));
        }
        var keywordChannelWeight = rag.GetValue("KeywordChannelWeight", ragDefaults.KeywordChannelWeight);
        if (!double.IsFinite(keywordChannelWeight) || keywordChannelWeight is < 0 or > 1)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:KeywordChannelWeight 必须在 0~1 之间"));
        }
        var retryThresholdFactor = rag.GetValue("EmptyRetryThresholdFactor",
            ragDefaults.EmptyRetryThresholdFactor);
        if (!double.IsFinite(retryThresholdFactor) || retryThresholdFactor is < 0 or > 1)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:EmptyRetryThresholdFactor 必须在 0~1 之间"));
        }
        if (rag.GetValue("EmptyRetryTopKFactor", ragDefaults.EmptyRetryTopKFactor) is < 1 or > 5)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:EmptyRetryTopKFactor 必须在 1~5 之间"));
        }
        var rankFeature = rag.GetSection("RankFeature");
        if (rankFeature.GetValue("TagWeight", ragDefaults.RankFeature.TagWeight) is < 0 or > 100
            || rankFeature.GetValue("FirstPageWeight", ragDefaults.RankFeature.FirstPageWeight) is < 0 or > 10
            || rankFeature.GetValue("HeadingWeight", ragDefaults.RankFeature.HeadingWeight) is < 0 or > 10
            || rankFeature.GetValue("QuestionBlockWeight", ragDefaults.RankFeature.QuestionBlockWeight) is < 0 or > 10)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:RankFeature 各权重必须在 0~100（TagWeight）或 0~10（块重要度）之间"));
        }
        if (rag.GetValue("MaxEnhanceBlocksPerDocument", ragDefaults.MaxEnhanceBlocksPerDocument) < 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:MaxEnhanceBlocksPerDocument 不能为负数（0 表示不做增强）"));
        }
        if (rag.GetValue("EnhanceConcurrency", ragDefaults.EnhanceConcurrency) is < 1 or > 16)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:EnhanceConcurrency 必须在 1~16 之间"));
        }
        if (rag.GetValue("EnhanceTimeoutSeconds", ragDefaults.EnhanceTimeoutSeconds) is < 1 or > 600)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:EnhanceTimeoutSeconds 必须在 1~600 之间"));
        }
        if (rag.GetValue("EnhancePerChunkTimeoutSeconds", ragDefaults.EnhancePerChunkTimeoutSeconds) is < 1 or > 120)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:EnhancePerChunkTimeoutSeconds 必须在 1~120 之间"));
        }
        if (rag.GetValue("EnhanceMaxCharsPerChunk", ragDefaults.EnhanceMaxCharsPerChunk) is < 200 or > 100_000)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:EnhanceMaxCharsPerChunk 必须在 200~100000 之间（单块送入增强提示词的字符上限）"));
        }

        AddRangeError(issues, rag.GetSection("Agentic").Get<AiRagAgenticOptions>()?.GetValidationError());
        AddRangeError(issues, rag.GetSection("Compile:Claims").Get<AiRagCompileClaimOptions>()?.GetValidationError());
        AddRangeError(issues, rag.GetSection("Compile:GraphMerge").Get<AiRagCompileGraphMergeOptions>()?.GetValidationError());
        AddRangeError(issues, rag.GetSection("Compile:Cache").Get<AiRagCompileCacheOptions>()?.GetValidationError());
        if (rag.GetValue("Judge:KeepTopN", ragDefaults.Judge.KeepTopN) is < 0 or > 50)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:Judge:KeepTopN 必须在 0~50 之间（0 表示全判）"));
        }
        AddRangeError(issues, rag.GetSection("Judge:Head").Get<AiRagJudgeHeadOptions>()?.GetValidationError());
        var claimThreshold = rag.GetValue("ClaimThreshold", ragDefaults.ClaimThreshold);
        if (!double.IsFinite(claimThreshold) || claimThreshold is < 0 or > 1)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ClaimThreshold 必须在 0~1 之间（句子无证据支持的判定线）"));
        }
        var claimThresholdFloor = rag.GetValue("ClaimThresholdFloor", ragDefaults.ClaimThresholdFloor);
        if (!double.IsFinite(claimThresholdFloor) || claimThresholdFloor is < 0 or > 1)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ClaimThresholdFloor 必须在 0~1 之间（阈值回落下限）"));
        }
        else if (claimThresholdFloor > claimThreshold)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ClaimThresholdFloor 不得大于 ClaimThreshold（否则删除比例护栏永远触发回退）"));
        }
        var claimMaxRemovalRatio = rag.GetValue("ClaimMaxRemovalRatio", ragDefaults.ClaimMaxRemovalRatio);
        if (!double.IsFinite(claimMaxRemovalRatio) || claimMaxRemovalRatio is < 0 or > 1)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ClaimMaxRemovalRatio 必须在 0~1 之间（超过该删除比例即整答案回退）"));
        }
        var claimRelaxFactor = rag.GetValue("ClaimThresholdRelaxFactor", ragDefaults.ClaimThresholdRelaxFactor);
        if (!double.IsFinite(claimRelaxFactor) || claimRelaxFactor is <= 0 or >= 1)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ClaimThresholdRelaxFactor 必须在 (0,1) 之间（越界会被视为不回落）"));
        }
        if (rag.GetValue("ClaimTimeoutSeconds", ragDefaults.ClaimTimeoutSeconds) is < 1 or > 120)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ClaimTimeoutSeconds 必须在 1~120 之间（单轮判定超时）"));
        }
        var claimFilterMode = rag.GetValue("ClaimFilterMode", ragDefaults.ClaimFilterMode);
        if (!string.Equals(claimFilterMode, AiRagOptions.ClaimFilterModeWarning, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(claimFilterMode, AiRagOptions.ClaimFilterModeStrict, StringComparison.OrdinalIgnoreCase))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ClaimFilterMode 仅支持 Warning、Strict（未知取值会被静默降级为 Warning）"));
        }
        var citationAudit = rag.GetSection("CitationAudit");
        AddRangeError(issues, citationAudit.Get<AiRagCitationAuditOptions>()?.GetValidationError());
        var navigate = rag.GetSection("Navigate");
        if (navigate.GetValue("MaxDepth", ragDefaults.Navigate.MaxDepth) is < 1 or > 3)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:Navigate:MaxDepth 必须在 1~3 之间（导航工具硬上限 3 层）"));
        }
        if (navigate.GetValue("MaxNodesPerCall", ragDefaults.Navigate.MaxNodesPerCall) is < 1 or > 500)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:Navigate:MaxNodesPerCall 必须在 1~500 之间（单次导航返回节点数护栏）"));
        }
        // 只读工具并发上限（写/执行/网络类共用单飞串行门）：越界值会被运行期静默回退，必须在启动期拒绝
        if (context.GetValue("Ai:Tools:MaxParallelReadOnly", 4) is < 1 or > 16)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Tools:MaxParallelReadOnly 必须在 1~16 之间"));
        }

        return issues;
    }

    private static void AddRangeError(List<ConfigIssue> issues, string? error)
    {
        if (error is not null)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error, error));
        }
    }
}
