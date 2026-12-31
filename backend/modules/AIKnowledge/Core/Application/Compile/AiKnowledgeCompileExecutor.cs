using System.Diagnostics;

using Mediator;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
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
    Failed,

    /// <summary>执行期间目标代次已被刷新或租约被接管，本轮不再写产物。</summary>
    Superseded,

    /// <summary>文档正在重索引，任务退回 pending 短暂延迟后按新代次执行。</summary>
    Deferred
}

/// <summary>编译执行明细。</summary>
public sealed record AiKnowledgeCompileResult(
    AiKnowledgeCompileOutcome Outcome,
    string Status,
    string? ErrorCode = null,
    string? Message = null,
    AiKnowledgeCompileArtifactCounts? Counts = null);

/// <summary>
/// 编译编排：按租约上下文读取指定索引代次输入 → digest 复用判定 → 结构树 → 页索引 → Wiki 摘要 →
/// Claim → 图谱 → 本体 → 事务命令收口。编译是索引的只读旁路：任何失败只落编译状态，不回滚、不阻断文档索引。
/// </summary>
public sealed partial class AiKnowledgeCompileExecutor(
    IAiKnowledgeCompileStore compileStore,
    IAiKnowledgeCompileQueueStore queueStore,
    IAiKnowledgeDocumentStore documentStore,
    IAiKnowledgeStore knowledgeStore,
    StructureTreeBuilder treeBuilder,
    PageIndexBuilder pageIndexBuilder,
    WikiSummarizer wikiSummarizer,
    AiKnowledgeClaimCompiler claimCompiler,
    AiKnowledgeGraphExtractor graphExtractor,
    IAiModelCatalog modelCatalog,
    IMediator mediator,
    IOptions<AiRagOptions> ragOptions,
    TimeProvider timeProvider,
    ILogger<AiKnowledgeCompileExecutor> logger)
{
    /// <summary>文档处于 Processing 时短暂延迟重试的时间（秒），避免与在途重索引争抢旧分段。</summary>
    private const int DeferredRetrySeconds = 15;

    /// <summary>退避封顶（秒），与 PRD“建议常量不超过 30 分钟”一致。</summary>
    private const double MaxRetryDelaySeconds = 1_800;

    public async Task<AiKnowledgeCompileResult> CompileAsync(AiKnowledgeCompileClaim claim,
        CancellationToken ct = default)
    {
        var startedAt = Stopwatch.GetTimestamp();
        var result = await CompileCoreAsync(claim, ct).ConfigureAwait(false);
        AiKnowledgeMetrics.OnCompile(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds, ResultName(result.Outcome));
        return result;
    }

    private static string ResultName(AiKnowledgeCompileOutcome outcome) => outcome switch
    {
        AiKnowledgeCompileOutcome.Compiled => "compiled",
        AiKnowledgeCompileOutcome.Reused => "reused",
        AiKnowledgeCompileOutcome.Skipped => "skipped",
        AiKnowledgeCompileOutcome.Busy => "busy",
        AiKnowledgeCompileOutcome.Superseded => "superseded",
        AiKnowledgeCompileOutcome.Deferred => "deferred",
        _ => "failed"
    };

    private async Task<AiKnowledgeCompileResult> CompileCoreAsync(AiKnowledgeCompileClaim claim,
        CancellationToken ct)
    {
        var options = ragOptions.Value;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        try
        {
            // 先校验开关：关闭时不调用任何模型，直接以令牌 fencing 跳过并释放租约。
            var knowledge = await knowledgeStore.GetAsync(claim.KnowledgeId, ct).ConfigureAwait(false);
            if (!(knowledge?.CompileEnabled ?? options.Compile.Enabled))
            {
                await mediator.Send(new SkipAiKnowledgeCompileCommand(claim.KnowledgeId, claim.DocumentId,
                    claim.RunToken, AiKnowledgeCompileErrorCodes.CompileDisabled, "知识编译未启用"), ct);
                Log.Skipped(logger, claim.KnowledgeId, claim.DocumentId,
                    AiKnowledgeCompileErrorCodes.CompileDisabled);
                return new AiKnowledgeCompileResult(AiKnowledgeCompileOutcome.Skipped,
                    AiKnowledgeCompileStatus.Skipped, Message: "知识编译未启用");
            }

            var document = await documentStore.GetDocumentAsync(claim.DocumentId, ct).ConfigureAwait(false);
            if (document is null || document.KnowledgeId != claim.KnowledgeId)
            {
                return await SkipNotOwnedAsync(claim, ct).ConfigureAwait(false);
            }

            if (document.IndexGeneration > claim.TargetIndexGeneration)
            {
                // 排队/执行前又发生重索引：绝不浪费 LLM 费用编译旧代次，直接刷新目标等下一轮领取。
                await compileStore.SupersedeTargetAsync(claim.KnowledgeId, claim.DocumentId, claim.RunToken,
                    document.IndexGeneration, now, ct);
                Log.Superseded(logger, claim.KnowledgeId, claim.DocumentId, document.IndexGeneration);
                return new AiKnowledgeCompileResult(AiKnowledgeCompileOutcome.Superseded,
                    AiKnowledgeCompileStatus.Pending, Message: $"目标代次已刷新至 {document.IndexGeneration}");
            }

            if (document.Status == AiKnowledgeDocumentStatus.Processing)
            {
                // 正在重索引：退回 pending 短暂延迟，保留尝试计数与既有产物事实。
                await compileStore.DeferPendingAsync(claim.KnowledgeId, claim.DocumentId, claim.RunToken,
                    now.AddSeconds(DeferredRetrySeconds), ct);
                Log.Deferred(logger, claim.KnowledgeId, claim.DocumentId, DeferredRetrySeconds);
                return new AiKnowledgeCompileResult(AiKnowledgeCompileOutcome.Deferred,
                    AiKnowledgeCompileStatus.Pending, Message: "文档正在重索引，稍后重试");
            }

            if (document.Status != AiKnowledgeDocumentStatus.Ready
                || document.IndexGeneration != claim.TargetIndexGeneration)
            {
                return await SkipNotReadyAsync(claim, document.Status, ct).ConfigureAwait(false);
            }

            var chunks = await compileStore.LoadChunksAsync(claim.DocumentId, claim.TargetIndexGeneration, ct)
                .ConfigureAwait(false);
            if (chunks.Count == 0)
            {
                await FailNoRetryAsync(claim, AiKnowledgeCompileErrorCodes.ParseEmpty,
                    "文档没有可编译的可见分段", now, ct).ConfigureAwait(false);
                return new AiKnowledgeCompileResult(AiKnowledgeCompileOutcome.Failed,
                    AiKnowledgeCompileStatus.Failed, AiKnowledgeCompileErrorCodes.ParseEmpty,
                    "文档没有可编译的可见分段");
            }

            // 图谱/本体有效开关：库级显式覆盖优先，未设置时取全局默认；两者都进 digest，设置变更必然重编。
            var graphEnabled = knowledge?.GraphEnabled ?? options.Compile.GraphEnabled;
            var ontologyEnabled = knowledge?.OntologyEnabled ?? options.Compile.OntologyEnabled;
            var claimsEnabled = knowledge?.ClaimsEnabled ?? options.Compile.Claims.Enabled;

            // 摘要/Claim/图谱模型规格取自当前生效的默认聊天模型：切换默认模型后旧 digest 必须失效。
            var summarizerModel = await modelCatalog.GetDefaultAsync(AiModelTypes.Chat, ct).ConfigureAwait(false);
            var digest = AiKnowledgeCompileDigest.Compute(new AiKnowledgeCompileDigestInput(
                chunks, claim.TargetIndexGeneration, options.Compile.WikiSummaryEnabled,
                summarizerModel?.ModelKey, graphEnabled, ontologyEnabled, claimsEnabled,
                options.Compile.GraphMerge.Enabled)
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

            var existing = await compileStore.LoadStateAsync(claim.KnowledgeId, claim.DocumentId, ct)
                .ConfigureAwait(false);
            // 复用只看产物事实（digest、序号、代次），与当前调度状态无关：
            // 重新入队后即使行处于 pending，只要本代产物已存在且 digest 一致就无需重跑 LLM。
            if (!claim.RunningForce && existing is not null
                && string.Equals(existing.ArtifactDigest, digest, StringComparison.OrdinalIgnoreCase)
                && existing.CompletedSeq > 0
                && existing.ArtifactIndexGeneration == claim.TargetIndexGeneration)
            {
                await mediator.Send(new CompleteReuseAiKnowledgeCompileCommand(claim.KnowledgeId, claim.DocumentId,
                    claim.RunToken, claim.StartedRunSeq, digest, claim.TargetIndexGeneration,
                    existing.GetArtifactCounts(), now), ct);
                Log.Reused(logger, claim.KnowledgeId, claim.DocumentId);
                return new AiKnowledgeCompileResult(AiKnowledgeCompileOutcome.Reused, AiKnowledgeCompileStatus.Ready,
                    Counts: existing.GetArtifactCounts());
            }

            await StageAsync(claim, AiKnowledgeCompileState.StageTree, ct).ConfigureAwait(false);
            // 结构树上界是节点数；实体抽取上限属于图谱护栏，不再误用为树节点上界。
            var nodes = treeBuilder.Build(claim.KnowledgeId, claim.DocumentId, document.FileName, chunks,
                StructureTreeBuilder.DefaultMaxNodes);

            await StageAsync(claim, AiKnowledgeCompileState.StagePageIndex, ct).ConfigureAwait(false);
            var pages = pageIndexBuilder.Build(claim.KnowledgeId, claim.DocumentId, chunks);

            await StageAsync(claim, AiKnowledgeCompileState.StageWiki, ct).ConfigureAwait(false);
            var wiki = await wikiSummarizer.SummarizeAsync(claim.KnowledgeId, claim.DocumentId,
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
                await StageAsync(claim, AiKnowledgeCompileState.StageClaims, ct).ConfigureAwait(false);
            }
            var claims = await claimCompiler.CompileAsync(claim.KnowledgeId, claim.DocumentId,
                document.OwnerId, chunks, claimsEnabled, options.Compile.Claims, ct);

            if (graphEnabled)
            {
                await StageAsync(claim, AiKnowledgeCompileState.StageGraph, ct).ConfigureAwait(false);
            }
            var graphExtraction = graphEnabled
                ? await graphExtractor.ExtractGraphAsync(claim.KnowledgeId, claim.DocumentId,
                    document.OwnerId, document.FileName, chunks, options.Compile.MaxEntitiesPerDoc,
                    options.Compile.MaxRelationsPerDoc, ct)
                : new AiKnowledgeGraphExtraction([], [], Skipped: false);

            if (ontologyEnabled)
            {
                await StageAsync(claim, AiKnowledgeCompileState.StageOntology, ct).ConfigureAwait(false);
            }
            var ontologyExtraction = ontologyEnabled
                ? await graphExtractor.ExtractOntologyAsync(claim.KnowledgeId, claim.DocumentId,
                    document.OwnerId, document.FileName, chunks, ct)
                : new AiKnowledgeOntologyExtraction([], Skipped: false);

            var artifacts = new AiKnowledgeGraphArtifacts(graphExtraction.Entities, graphExtraction.Relations,
                ontologyExtraction.Assertions, graphExtraction.Skipped, ontologyExtraction.Skipped);
            var counts = new AiKnowledgeCompileArtifactCounts(nodes.Count, pages.Count, wiki.Count,
                artifacts.Entities.Count, artifacts.Relations.Count, artifacts.Assertions.Count,
                artifacts.GraphSkipped, artifacts.OntologySkipped, claims.Count);
            var finishedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
            await mediator.Send(new CompleteAiKnowledgeCompileCommand(claim.KnowledgeId, claim.DocumentId,
                claim.RunToken, claim.StartedRunSeq, digest, claim.TargetIndexGeneration, counts,
                nodes, pages, wiki, artifacts, finishedAtUtc, claims), ct);
            return new AiKnowledgeCompileResult(AiKnowledgeCompileOutcome.Compiled, AiKnowledgeCompileStatus.Ready,
                Counts: counts);
        }
        catch (ConcurrencyConflictException)
        {
            // 令牌已被其它实例消费（停机回收/重复入队合并后的更强意图）：不写任何产物。
            Log.Superseded(logger, claim.KnowledgeId, claim.DocumentId, claim.TargetIndexGeneration);
            return new AiKnowledgeCompileResult(AiKnowledgeCompileOutcome.Superseded,
                AiKnowledgeCompileStatus.Pending, Message: "租约已失效或被接管");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 停机或心跳主动取消：用无取消令牌尽力释放租约（令牌不符会被 CAS 拒绝），再恢复取消语义。
            await ReleaseLeaseSafeAsync(claim, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        catch (OperationCanceledException)
        {
            // 心跳发现租约被接管而主动取消：同样释放（令牌不符会被 CAS 拒绝）。
            await ReleaseLeaseSafeAsync(claim, CancellationToken.None).ConfigureAwait(false);
            Log.LostLease(logger, claim.KnowledgeId, claim.DocumentId);
            return new AiKnowledgeCompileResult(AiKnowledgeCompileOutcome.Superseded,
                AiKnowledgeCompileStatus.Pending, Message: "编译租约已失效");
        }
        catch (Exception exception)
        {
            Log.Failed(logger, exception, claim.KnowledgeId, claim.DocumentId);
            var errorCode = Classify(exception);
            var retryable = IsRetryable(exception);
            var retryDelay = TimeSpan.FromSeconds(Math.Min(
                options.Compile.BaseRetryDelaySeconds * Math.Pow(2, Math.Max(0, claim.AttemptCount - 1)),
                MaxRetryDelaySeconds));
            try
            {
                await mediator.Send(new FailAiKnowledgeCompileCommand(claim.KnowledgeId, claim.DocumentId,
                    claim.RunToken, errorCode, exception.Message, retryable, options.Compile.MaxAttempts,
                    retryDelay, now), ct);
            }
            catch (ConcurrencyConflictException)
            {
                Log.Superseded(logger, claim.KnowledgeId, claim.DocumentId, claim.TargetIndexGeneration);
                return new AiKnowledgeCompileResult(AiKnowledgeCompileOutcome.Superseded,
                    AiKnowledgeCompileStatus.Pending, Message: "租约已失效或被接管");
            }
            catch (OperationCanceledException)
            {
                await ReleaseLeaseSafeAsync(claim, CancellationToken.None).ConfigureAwait(false);
                throw;
            }
            return new AiKnowledgeCompileResult(AiKnowledgeCompileOutcome.Failed, AiKnowledgeCompileStatus.Failed,
                errorCode, exception.Message);
        }
    }

    private async Task<AiKnowledgeCompileResult> SkipNotOwnedAsync(AiKnowledgeCompileClaim claim,
        CancellationToken ct)
    {
        await SkipSafeAsync(claim, AiKnowledgeCompileErrorCodes.DocumentNotReady,
            "文档不存在或不属于该知识库", ct).ConfigureAwait(false);
        return new AiKnowledgeCompileResult(AiKnowledgeCompileOutcome.Skipped, AiKnowledgeCompileStatus.Skipped,
            Message: "文档不存在或不属于该知识库");
    }

    private async Task<AiKnowledgeCompileResult> SkipNotReadyAsync(AiKnowledgeCompileClaim claim,
        string documentStatus, CancellationToken ct)
    {
        await SkipSafeAsync(claim, AiKnowledgeCompileErrorCodes.DocumentNotReady,
            $"文档当前状态为 {documentStatus}，不可编译", ct).ConfigureAwait(false);
        return new AiKnowledgeCompileResult(AiKnowledgeCompileOutcome.Skipped, AiKnowledgeCompileStatus.Skipped,
            Message: "文档尚未就绪");
    }

    private async Task FailNoRetryAsync(AiKnowledgeCompileClaim claim, string errorCode, string message,
        DateTime finishedAtUtc, CancellationToken ct)
    {
        await mediator.Send(new FailAiKnowledgeCompileCommand(claim.KnowledgeId, claim.DocumentId,
            claim.RunToken, errorCode, message, Retryable: false, ragOptions.Value.Compile.MaxAttempts,
            TimeSpan.Zero, finishedAtUtc), ct);
    }

    private async Task SkipSafeAsync(AiKnowledgeCompileClaim claim, string errorCode, string reason,
        CancellationToken ct)
    {
        try
        {
            await mediator.Send(new SkipAiKnowledgeCompileCommand(claim.KnowledgeId, claim.DocumentId,
                claim.RunToken, errorCode, reason), ct);
        }
        catch (ConcurrencyConflictException)
        {
            Log.Superseded(logger, claim.KnowledgeId, claim.DocumentId, claim.TargetIndexGeneration);
        }
    }

    private async Task StageAsync(AiKnowledgeCompileClaim claim, string stage, CancellationToken ct)
    {
        if (!await compileStore.UpdateStageAsync(claim.KnowledgeId, claim.DocumentId, claim.RunToken, stage, ct)
            .ConfigureAwait(false))
        {
            throw new OperationCanceledException("知识编译租约已失效");
        }
    }

    private async Task ReleaseLeaseSafeAsync(AiKnowledgeCompileClaim claim, CancellationToken ct)
    {
        try
        {
            await queueStore.ReleaseLeaseAsync(claim.KnowledgeId, claim.DocumentId, claim.RunToken,
                timeProvider.GetUtcNow().UtcDateTime, ct);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Log.ReleaseFailed(logger, exception, claim.KnowledgeId, claim.DocumentId);
        }
    }

    private static string Classify(Exception exception) => exception switch
    {
        TimeoutException or HttpRequestException => AiKnowledgeCompileErrorCodes.ModelUnavailable,
        _ => AiKnowledgeCompileErrorCodes.Failed
    };

    private static bool IsRetryable(Exception exception) => exception switch
    {
        ArgumentException or ArgumentNullException or FormatException or InvalidOperationException => false,
        _ => true
    };

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "知识编译跳过：knowledgeId={KnowledgeId}, documentId={DocumentId}, errorCode={ErrorCode}")]
        public static partial void Skipped(ILogger logger, long knowledgeId, long documentId, string errorCode);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "知识编译 digest 命中，复用既有产物：knowledgeId={KnowledgeId}, documentId={DocumentId}")]
        public static partial void Reused(ILogger logger, long knowledgeId, long documentId);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "知识编译目标代次已刷新：knowledgeId={KnowledgeId}, documentId={DocumentId}, generation={IndexGeneration}")]
        public static partial void Superseded(ILogger logger, long knowledgeId, long documentId, int indexGeneration);

        [LoggerMessage(Level = LogLevel.Debug,
            Message = "知识编译短暂延迟重试：knowledgeId={KnowledgeId}, documentId={DocumentId}, delaySeconds={DelaySeconds}")]
        public static partial void Deferred(ILogger logger, long knowledgeId, long documentId, int delaySeconds);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识编译失败：knowledgeId={KnowledgeId}, documentId={DocumentId}")]
        public static partial void Failed(ILogger logger, Exception exception, long knowledgeId, long documentId);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "知识编译执行中失去租约，后续抽取已中止：knowledgeId={KnowledgeId}, documentId={DocumentId}")]
        public static partial void LostLease(ILogger logger, long knowledgeId, long documentId);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识编译停机释放租约失败：knowledgeId={KnowledgeId}, documentId={DocumentId}")]
        public static partial void ReleaseFailed(ILogger logger, Exception exception, long knowledgeId, long documentId);
    }
}
