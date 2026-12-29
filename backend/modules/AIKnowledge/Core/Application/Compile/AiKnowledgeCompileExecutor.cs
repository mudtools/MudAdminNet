using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Events;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Compile;

/// <summary>编译执行结果（供派发器日志与指标使用，不影响文档索引状态）。</summary>
public enum AiKnowledgeCompileOutcome
{
    /// <summary>本代产物已写入。</summary>
    Compiled,

    /// <summary>digest 命中，复用既有产物。</summary>
    Reused,

    /// <summary>编译被跳过（开关关闭 / 内容不足等降级态）。</summary>
    Skipped,

    /// <summary>已有编译进行中且未 force，本次未执行。</summary>
    Busy,

    /// <summary>编译失败（分类见 <see cref="AiKnowledgeCompileResult.ErrorCode"/>）。</summary>
    Failed
}

/// <summary>编译执行明细。</summary>
public sealed record AiKnowledgeCompileResult(
    AiKnowledgeCompileOutcome Outcome,
    string Status,
    string? ErrorCode = null,
    string? Message = null,
    AiKnowledgeCompileArtifactCounts? Counts = null);

/// <summary>
/// 编译编排：digest 计算与复用判定 → 结构树 → 页索引 → Wiki 摘要 → Claim → 图谱 → 本体 → 一次性落库。
/// 编译是索引的只读旁路：任何失败只落编译状态，不回滚、不阻断文档索引。
/// </summary>
public sealed partial class AiKnowledgeCompileExecutor(
    IAiKnowledgeCompileStore compileStore,
    IAiKnowledgeDocumentStore documentStore,
    IAiKnowledgeStore knowledgeStore,
    StructureTreeBuilder treeBuilder,
    PageIndexBuilder pageIndexBuilder,
    WikiSummarizer wikiSummarizer,
    AiKnowledgeClaimCompiler claimCompiler,
    AiKnowledgeGraphExtractor graphExtractor,
    IAiModelCatalog modelCatalog,
    IOptions<AiRagOptions> ragOptions,
    TimeProvider timeProvider,
    ILogger<AiKnowledgeCompileExecutor> logger)
{
    public async Task<AiKnowledgeCompileResult> CompileAsync(AiKnowledgeCompileRequest request,
        CancellationToken ct = default)
    {
        var startedAt = Stopwatch.GetTimestamp();
        var result = await CompileCoreAsync(request, ct).ConfigureAwait(false);
        AiKnowledgeMetrics.OnCompile(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds, ResultName(result.Outcome));
        return result;
    }

    private static string ResultName(AiKnowledgeCompileOutcome outcome) => outcome switch
    {
        AiKnowledgeCompileOutcome.Compiled => "compiled",
        AiKnowledgeCompileOutcome.Reused => "reused",
        AiKnowledgeCompileOutcome.Skipped => "skipped",
        AiKnowledgeCompileOutcome.Busy => "busy",
        _ => "failed"
    };

    private async Task<AiKnowledgeCompileResult> CompileCoreAsync(AiKnowledgeCompileRequest request,
        CancellationToken ct)
    {
        var startedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        var document = await documentStore.GetDocumentAsync(request.DocumentId, ct);
        if (document is null || document.KnowledgeId != request.KnowledgeId
            || document.Status != AiKnowledgeDocumentStatus.Ready)
        {
            Log.SkipNotReady(logger, request.KnowledgeId, request.DocumentId);
            return new AiKnowledgeCompileResult(AiKnowledgeCompileOutcome.Skipped, AiKnowledgeCompileStatus.Pending,
                Message: "文档不存在或尚未就绪");
        }

        var options = ragOptions.Value;
        // 总开关按库级有效值判定：关闭时入队即跳过，不调用任何模型也不写产物。
        var knowledge = await knowledgeStore.GetAsync(request.KnowledgeId, ct);
        if (!(knowledge?.CompileEnabled ?? options.Compile.Enabled))
        {
            await compileStore.SkipAsync(request.KnowledgeId, request.DocumentId,
                AiKnowledgeCompileErrorCodes.CompileDisabled, "知识编译未启用", ct);
            return new AiKnowledgeCompileResult(AiKnowledgeCompileOutcome.Skipped, AiKnowledgeCompileStatus.Skipped,
                Message: "知识编译未启用");
        }

        var chunks = await compileStore.LoadChunksAsync(request.DocumentId, ct);
        if (chunks.Count == 0)
        {
            await compileStore.FailAsync(request.KnowledgeId, request.DocumentId,
                AiKnowledgeCompileErrorCodes.ParseEmpty, "文档没有可编译的可见分段", startedAtUtc, ct);
            return new AiKnowledgeCompileResult(AiKnowledgeCompileOutcome.Failed, AiKnowledgeCompileStatus.Failed,
                AiKnowledgeCompileErrorCodes.ParseEmpty, "文档没有可编译的可见分段");
        }

        // 图谱/本体有效开关：库级显式覆盖优先，未设置时取全局默认；两者都进 digest，设置变更必然重编。
        var graphEnabled = knowledge?.GraphEnabled ?? options.Compile.GraphEnabled;
        var ontologyEnabled = knowledge?.OntologyEnabled ?? options.Compile.OntologyEnabled;
        var claimsEnabled = knowledge?.ClaimsEnabled ?? options.Compile.Claims.Enabled;

        // 摘要/Claim/图谱模型规格取自当前生效的默认聊天模型（与模型端口同源口径）：
        // 切换默认模型后旧 digest 必须失效，避免复用上一代模型的产物。
        var summarizerModel = await modelCatalog.GetDefaultAsync(AiModelTypes.Chat, ct).ConfigureAwait(false);
        var summarizerKey = summarizerModel?.ModelKey;
        var digest = AiKnowledgeCompileDigest.Compute(new AiKnowledgeCompileDigestInput(
            chunks, options.Compile.WikiSummaryEnabled, summarizerKey, graphEnabled, ontologyEnabled,
            claimsEnabled, options.Compile.GraphMerge.Enabled)
        {
            MaxEntitiesPerDoc = options.Compile.MaxEntitiesPerDoc,
            MaxRelationsPerDoc = options.Compile.MaxRelationsPerDoc,
            StructureMaxNodes = StructureTreeBuilder.DefaultMaxNodes,
            ParagraphWindowSize = PageIndexBuilder.DefaultParagraphWindowSize,
            WikiMaxSections = WikiSummarizer.MaxSections,
            WikiMaxContentChars = WikiSummarizer.MaxContentChars,
            MaxClaimsPerDoc = options.Compile.Claims.MaxClaimsPerDoc,
            ClaimPerChunk = options.Compile.Claims.PerChunk,
            ClaimBatchSize = options.Compile.Claims.BatchSize,
            ClaimEvidenceGate = options.Compile.Claims.EvidenceGate,
            MaxQuoteChars = options.Compile.Claims.MaxQuoteChars,
            GraphMergeCandidateThreshold = options.Compile.GraphMerge.CandidateThreshold,
            GraphMergeBatchWindowUsage = options.Compile.GraphMerge.BatchWindowUsage
        });

        var existing = await compileStore.LoadStateAsync(request.KnowledgeId, request.DocumentId, ct);
        if (!request.Force && existing?.Status == AiKnowledgeCompileStatus.Ready
            && string.Equals(existing.Digest, digest, StringComparison.OrdinalIgnoreCase))
        {
            Log.Reused(logger, request.KnowledgeId, request.DocumentId);
            return new AiKnowledgeCompileResult(AiKnowledgeCompileOutcome.Reused, AiKnowledgeCompileStatus.Ready,
                Counts: existing.GetArtifactCounts());
        }

        var begin = await compileStore.TryBeginAsync(request.KnowledgeId, request.DocumentId, digest,
            request.Force, startedAtUtc, ct);
        if (!begin.Accepted)
        {
            Log.Busy(logger, request.KnowledgeId, request.DocumentId, begin.Status);
            return new AiKnowledgeCompileResult(AiKnowledgeCompileOutcome.Busy, begin.Status,
                Message: "该文档已有编译进行中");
        }

        try
        {
            await compileStore.UpdateStageAsync(request.KnowledgeId, request.DocumentId,
                AiKnowledgeCompileState.StageTree, ct);
            // 结构树上界是节点数；实体抽取上限（MaxEntitiesPerDoc）属于图谱护栏，不再误用为树节点上界。
            var nodes = treeBuilder.Build(request.KnowledgeId, request.DocumentId, document.FileName, chunks,
                StructureTreeBuilder.DefaultMaxNodes);

            await compileStore.UpdateStageAsync(request.KnowledgeId, request.DocumentId,
                AiKnowledgeCompileState.StagePageIndex, ct);
            var pages = pageIndexBuilder.Build(request.KnowledgeId, request.DocumentId, chunks);

            await compileStore.UpdateStageAsync(request.KnowledgeId, request.DocumentId,
                AiKnowledgeCompileState.StageWiki, ct);
            var wiki = await wikiSummarizer.SummarizeAsync(request.KnowledgeId, request.DocumentId,
                document.OwnerId, document.FileName, nodes, chunks, options.Compile.WikiSummaryEnabled, ct);

            // Wiki 章节摘要回写结构树节点，navigate_tree 直接返回摘要，免二次查询。
            foreach (var row in wiki.Where(row => row.Scope == AiKnowledgeWiki.ScopeSection))
            {
                var node = nodes.FirstOrDefault(item => item.Id == row.RefId);
                if (node is not null && !string.IsNullOrWhiteSpace(row.Summary))
                {
                    node.Summary = row.Summary;
                }
            }

            if (claimsEnabled)
            {
                await compileStore.UpdateStageAsync(request.KnowledgeId, request.DocumentId,
                    AiKnowledgeCompileState.StageClaims, ct);
            }
            var claims = await claimCompiler.CompileAsync(request.KnowledgeId, request.DocumentId,
                document.OwnerId, chunks, claimsEnabled, options.Compile.Claims, ct);

            if (graphEnabled)
            {
                await compileStore.UpdateStageAsync(request.KnowledgeId, request.DocumentId,
                    AiKnowledgeCompileState.StageGraph, ct);
            }
            var graphExtraction = graphEnabled
                ? await graphExtractor.ExtractGraphAsync(request.KnowledgeId, request.DocumentId,
                    document.OwnerId, document.FileName, chunks, options.Compile.MaxEntitiesPerDoc,
                    options.Compile.MaxRelationsPerDoc, ct)
                : new AiKnowledgeGraphExtraction([], [], Skipped: false);

            if (ontologyEnabled)
            {
                await compileStore.UpdateStageAsync(request.KnowledgeId, request.DocumentId,
                    AiKnowledgeCompileState.StageOntology, ct);
            }
            var ontologyExtraction = ontologyEnabled
                ? await graphExtractor.ExtractOntologyAsync(request.KnowledgeId, request.DocumentId,
                    document.OwnerId, document.FileName, chunks, ct)
                : new AiKnowledgeOntologyExtraction([], Skipped: false);

            var artifacts = new AiKnowledgeGraphArtifacts(graphExtraction.Entities, graphExtraction.Relations,
                ontologyExtraction.Assertions, graphExtraction.Skipped, ontologyExtraction.Skipped);
            var counts = new AiKnowledgeCompileArtifactCounts(nodes.Count, pages.Count, wiki.Count,
                artifacts.Entities.Count, artifacts.Relations.Count, artifacts.Assertions.Count,
                artifacts.GraphSkipped, artifacts.OntologySkipped, claims.Count);
            await compileStore.CompleteAsync(request.KnowledgeId, request.DocumentId, digest, counts,
                nodes, pages, wiki, artifacts, timeProvider.GetUtcNow().UtcDateTime, claims, ct);
            return new AiKnowledgeCompileResult(AiKnowledgeCompileOutcome.Compiled, AiKnowledgeCompileStatus.Ready,
                Counts: counts);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 进程停机/派发器取消：不写失败，留给下一次派发收口。
            throw;
        }
        catch (Exception exception)
        {
            Log.Failed(logger, exception, request.KnowledgeId, request.DocumentId);
            await compileStore.FailAsync(request.KnowledgeId, request.DocumentId,
                AiKnowledgeCompileErrorCodes.Failed, exception.Message,
                timeProvider.GetUtcNow().UtcDateTime, ct);
            return new AiKnowledgeCompileResult(AiKnowledgeCompileOutcome.Failed, AiKnowledgeCompileStatus.Failed,
                AiKnowledgeCompileErrorCodes.Failed, exception.Message);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "知识编译跳过：文档不存在或尚未就绪，knowledgeId={KnowledgeId}, documentId={DocumentId}")]
        public static partial void SkipNotReady(ILogger logger, long knowledgeId, long documentId);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "知识编译 digest 命中，复用既有产物：knowledgeId={KnowledgeId}, documentId={DocumentId}")]
        public static partial void Reused(ILogger logger, long knowledgeId, long documentId);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "知识编译未抢占成功（已有编译进行中）：knowledgeId={KnowledgeId}, documentId={DocumentId}, status={Status}")]
        public static partial void Busy(ILogger logger, long knowledgeId, long documentId, string status);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识编译失败：knowledgeId={KnowledgeId}, documentId={DocumentId}")]
        public static partial void Failed(ILogger logger, Exception exception, long knowledgeId, long documentId);
    }
}
