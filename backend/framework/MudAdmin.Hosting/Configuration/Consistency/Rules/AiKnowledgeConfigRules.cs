using Microsoft.Extensions.Configuration;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Hosting.Configuration.Consistency.Rules;

/// <summary>
/// AI 知识库核心配置：文档/分段/检索/批次/租约护栏与分块策略。
/// </summary>
internal sealed class AiKnowledgeConfigRules : IConfigConsistencyRule
{
    public IReadOnlyList<ConfigIssue> Evaluate(ConfigCheckContext context)
    {
        var issues = new List<ConfigIssue>();

        var rag = context.GetSection("Ai:Rag");
        var ragDefaults = new AiRagOptions();
        if (rag.GetValue("MaxDocumentBytes", ragDefaults.MaxDocumentBytes) <= 0
            || rag.GetValue("MaxDocumentChars", ragDefaults.MaxDocumentChars) <= 0
            || rag.GetValue("MaxPdfPages", ragDefaults.MaxPdfPages) <= 0
            || rag.GetValue("ChunkTargetChars", ragDefaults.ChunkTargetChars) <= 0
            || rag.GetValue("ChunkOverlapChars", ragDefaults.ChunkOverlapChars) < 0
            || rag.GetValue("RetrievalTimeoutSeconds", ragDefaults.RetrievalTimeoutSeconds) <= 0
            || rag.GetValue("IndexBatchSize", ragDefaults.IndexBatchSize) <= 0
            || rag.GetValue("IndexLeaseMinutes", ragDefaults.IndexLeaseMinutes) <= 0
            || rag.GetValue("MaxIndexAttempts", ragDefaults.MaxIndexAttempts) <= 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag 的文档、分段、检索、批次、租约与重试上限必须为正数（重叠允许为 0）"));
        }
        var chunkTargetChars = rag.GetValue("ChunkTargetChars", ragDefaults.ChunkTargetChars);
        var chunkOverlapChars = rag.GetValue("ChunkOverlapChars", ragDefaults.ChunkOverlapChars);
        if (chunkOverlapChars >= chunkTargetChars)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ChunkOverlapChars 必须小于 ChunkTargetChars"));
        }
        else if (chunkOverlapChars * 2 > chunkTargetChars)
        {
            // 前缀回填语义下块文本长度 ≈ 目标 + 重叠，超过一半会让块体积逼近翻倍并制造大量近重复分段。
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ChunkOverlapChars 不能超过 ChunkTargetChars 的一半（前缀回填语义下重叠过大会放大块体积）"));
        }

        //：软上限必须小于硬上限，否则告警永远不会触发，等于静默关闭能力。
        var maxDocumentChars = rag.GetValue("MaxDocumentChars", ragDefaults.MaxDocumentChars);
        var oneChunkSoftLimit = rag.GetValue("OneChunkSoftLimit", ragDefaults.OneChunkSoftLimit);
        var pageChunkSoftLimit = rag.GetValue("PageChunkSoftLimit", ragDefaults.PageChunkSoftLimit);
        if (oneChunkSoftLimit is < 0 || oneChunkSoftLimit >= maxDocumentChars)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                $"Ai:Rag:OneChunkSoftLimit（{oneChunkSoftLimit}）应小于 MaxDocumentChars（{maxDocumentChars}），" +
                "否则超大块软告警不会生效"));
        }
        if (pageChunkSoftLimit < 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "Ai:Rag:PageChunkSoftLimit 不能为负数（0 表示不告警）"));
        }

        //：候选规模上限必须显式校验。历史上这两处配置被 Math.Clamp(..., 1, 100) 静默截断，
        // 运维把值写成 200 不报错、不告警、不生效——“配置写了等于没写”比缺失更难查。
        // 超限直接拒绝启动；确需更大容量时抬 Ai:Rag:MaxRetrievalCandidates 并做容量评估。
        var maxRetrievalCandidates = rag.GetValue("MaxRetrievalCandidates", ragDefaults.MaxRetrievalCandidates);
        var hybridSearchCandidateLimit = rag.GetValue("HybridSearchCandidateLimit",
            ragDefaults.HybridSearchCandidateLimit);
        var rerankCandidateLimit = rag.GetValue("RerankCandidateLimit", ragDefaults.RerankCandidateLimit);
        if (maxRetrievalCandidates < 1)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:MaxRetrievalCandidates 必须为正数"));
        }
        if (hybridSearchCandidateLimit < 1 || rerankCandidateLimit < 1)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:HybridSearchCandidateLimit 与 Ai:Rag:RerankCandidateLimit 必须为正数"));
        }
        else if (maxRetrievalCandidates >= 1
                 && (hybridSearchCandidateLimit > maxRetrievalCandidates
                     || rerankCandidateLimit > maxRetrievalCandidates))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                $"Ai:Rag 的检索候选上限（当前 {Math.Max(hybridSearchCandidateLimit, rerankCandidateLimit)}）超出系统上限 " +
                $"{maxRetrievalCandidates}，请调小 HybridSearchCandidateLimit / RerankCandidateLimit " +
                "或联系管理员评估后提高 Ai:Rag:MaxRetrievalCandidates"));
        }

        // 粗排池必须至少覆盖精排候选上限，否则向量召回会先于精排候选截断导致召回率下降。
        var coarseTopK = rag.GetValue("CoarseTopK", ragDefaults.CoarseTopK);
        if (coarseTopK is < 64 or > 2000)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:CoarseTopK 必须在 64~2000 之间（粗排池过小会稀释召回，过大则拖慢检索）"));
        }
        else if (maxRetrievalCandidates >= 1 && coarseTopK < maxRetrievalCandidates)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                $"Ai:Rag:CoarseTopK（{coarseTopK}）不得小于 MaxRetrievalCandidates（{maxRetrievalCandidates}），" +
                "粗排池必须先于精排候选截断"));
        }

        // 向量适配器的单次返回上限必须覆盖粗排池，否则粗排池会被适配器静默截断（写了等于没写）。
        var vectorDefaults = new AiVectorStoreOptions();
        var maxSearchResults = context.GetValueOrNull<int>("Ai:VectorStore:MaxSearchResults")
            ?? vectorDefaults.MaxSearchResults;
        if (maxSearchResults is < 1 or > AiVectorStoreOptions.MaxSearchResultsDefault)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                $"Ai:VectorStore:MaxSearchResults（{maxSearchResults}）必须在 1~{AiVectorStoreOptions.MaxSearchResultsDefault} 之间"));
        }
        else if (coarseTopK is >= 1 && maxSearchResults < coarseTopK)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                $"Ai:VectorStore:MaxSearchResults（{maxSearchResults}）不得小于 Ai:Rag:CoarseTopK（{coarseTopK}），" +
                "否则粗排池会被向量适配器截断"));
        }

        // 关键词通道检索词上限与 LIKE 回退超时：配错会静默改变召回面，或让慢查询拖垮整轮检索。
        var hybridTermLimit = rag.GetValue("HybridSearchTermLimit", ragDefaults.HybridSearchTermLimit);
        if (hybridTermLimit is < 1 or > 32)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:HybridSearchTermLimit 必须在 1~32 之间（全文索引单次查询使用的检索词上限）"));
        }
        var likeFallbackTimeout = rag.GetValue("HybridSearchLikeFallbackTimeoutSeconds",
            ragDefaults.HybridSearchLikeFallbackTimeoutSeconds);
        if (likeFallbackTimeout is < 0 or > 60)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:HybridSearchLikeFallbackTimeoutSeconds 必须在 0~60 之间（0 表示不限时长）"));
        }

        // 内置向量库规模告警阈值：负数语义不明，写 0 表示刻意关闭（不告警）。
        var builtInScaleWarningChunks = rag.GetValue("BuiltInVectorScaleWarningChunks",
            ragDefaults.BuiltInVectorScaleWarningChunks);
        if (builtInScaleWarningChunks < 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:BuiltInVectorScaleWarningChunks 不能为负数（0 表示关闭规模告警）"));
        }

        // F：区域语义描述预算。抽取器对超预算的区域一律跳过，配成负数或过大值都不会报错，
        // 只会让“开了开关却永远没有描述 / 成本失控”继续静默——与同类问题，启动期拦住。
        // 注意 0 的语义按 AiRagOptions 口径：区域数为 0 = 不做区域描述；时长为 0 = 不限时长，均属合法。
        var regionDescribeMaxCount = rag.GetValue("RegionDescribeMaxCount", ragDefaults.RegionDescribeMaxCount);
        var regionDescribeBudgetSeconds = rag.GetValue("RegionDescribeBudgetSeconds",
            ragDefaults.RegionDescribeBudgetSeconds);
        if (regionDescribeMaxCount is < 0 or > 200)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:RegionDescribeMaxCount 必须在 0~200 之间（0 表示不做区域描述，负数非法）"));
        }
        if (regionDescribeBudgetSeconds is < 0 or > 600)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:RegionDescribeBudgetSeconds 必须在 0~600 之间（0 表示不限时长，负数非法）"));
        }
        if (rag.GetValue("RegionDescriptionEnabled", ragDefaults.RegionDescriptionEnabled)
            && regionDescribeMaxCount == 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "Ai:Rag:RegionDescriptionEnabled=true 但 RegionDescribeMaxCount=0：不会产生任何区域语义描述，" +
                "纯图形/空表区域只剩版面标签占位，确认这是刻意配置"));
        }

        //：嵌入批量与嵌入预算决定单篇文档的模型调用量；批量写 0 会被静默钳制，预算写负数语义不明。
        if (rag.GetValue("EmbeddingBatchSize", ragDefaults.EmbeddingBatchSize) <= 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:EmbeddingBatchSize 必须为正数（单次 embedding 请求的最大输入条数）"));
        }
        if (rag.GetValue("EmbedBudgetBlocksPerDocument", ragDefaults.EmbedBudgetBlocksPerDocument) < 0
            || rag.GetValue("EmbedBudgetTotalSeconds", ragDefaults.EmbedBudgetTotalSeconds) < 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:EmbedBudgetBlocksPerDocument 与 EmbedBudgetTotalSeconds 不能为负数（0 表示不限制该维度预算）"));
        }

        // 分块参数模型。分隔符表决定切块边界、百分比/上下文字符数决定成本，配错会静默改变索引结果。
        if (context.GetValueOrNull<int>("Ai:Rag:ChunkOverlappedPercent") is < 0 or > 50)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ChunkOverlappedPercent 必须是 0~50 的整数（null 表示沿用固定重叠值）"));
        }
        var tableContextSize = rag.GetValue("TableContextSize", ragDefaults.TableContextSize);
        var imageContextSize = rag.GetValue("ImageContextSize", ragDefaults.ImageContextSize);
        if (tableContextSize < 0 || imageContextSize < 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:TableContextSize 与 ImageContextSize 不能为负数（0 表示不携带上下文）"));
        }
        foreach (var section in new[] { "ChunkDelimiters", "ChunkChildrenDelimiters" })
        {
            // 只拒绝“空字符串”：换行、空格这类纯空白是合法分隔符（默认表首位就是 "\n\n"）。
            var delimiters = rag.GetSection(section).GetChildren()
                .Select(child => child.Value ?? string.Empty).ToArray();
            if (delimiters.Any(string.IsNullOrEmpty))
            {
                issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                    $"Ai:Rag:{section} 不能包含空项；留空数组或不配置表示使用默认分隔符表"));
            }
        }

        var chunkingStrategy = rag.GetValue("ChunkingStrategy", ragDefaults.ChunkingStrategy);
        if (!new[] { AiRagOptions.ChunkingStrategyRecursive, AiRagOptions.ChunkingStrategyTokenAware,
                    AiRagOptions.ChunkingStrategyHierarchical, AiRagOptions.ChunkingStrategySemantic }
                .Contains(chunkingStrategy, StringComparer.OrdinalIgnoreCase))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ChunkingStrategy 仅支持 Recursive、TokenAware、Hierarchical、Semantic"));
        }

        // 解析档决定索引链路与 digest：未知档会静默回落本地，但配置面必须显式可诊断。
        var parseProfile = rag.GetValue("ParseProfile", ragDefaults.ParseProfile);
        if (parseProfile is null || parseProfile.Length > 16)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ParseProfile 必须是长度不超过 16 的非空字符串"));
        }
        else if (!string.Equals(parseProfile, "local", StringComparison.OrdinalIgnoreCase)
                 && !string.Equals(parseProfile, "mineru", StringComparison.OrdinalIgnoreCase)
                 && !string.Equals(parseProfile, "docling", StringComparison.OrdinalIgnoreCase))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ParseProfile 仅支持 local、mineru、docling"));
        }

        var externalParser = rag.GetSection("ExternalParser");
        var externalTimeout = externalParser.GetValue("TimeoutSeconds",
            ragDefaults.ExternalParser.TimeoutSeconds);
        if (externalTimeout <= 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ExternalParser:TimeoutSeconds 必须为正数（超时按外部档失败回落本地引擎）"));
        }
        foreach (var urlKey in new[] { "MinerUUrl", "DoclingUrl" })
        {
            var url = externalParser.GetValue(urlKey, "");
            if (!string.IsNullOrWhiteSpace(url)
                && (!Uri.TryCreate(url, UriKind.Absolute, out var parsed)
                    || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps)
                    || !string.IsNullOrEmpty(parsed.UserInfo)
                    || !string.IsNullOrEmpty(parsed.Query)))
            {
                issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                    $"Ai:Rag:ExternalParser:{urlKey} 必须是不含账户信息与查询串的 http/https 绝对地址"));
            }
        }

        // 编译派发与退避数值：写错会直接改变领取并发、租约回收与重试节奏，启动期拦住。
        var compile = rag.GetSection("Compile").Get<AiRagCompileOptions>() ?? new AiRagCompileOptions();
        if (compile.GetValidationError() is { } compileError)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error, compileError));
        }

        return issues;
    }
}
