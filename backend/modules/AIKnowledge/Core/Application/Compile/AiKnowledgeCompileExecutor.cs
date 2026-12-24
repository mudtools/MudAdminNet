using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Events;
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
/// 编译编排：digest 计算与复用判定 → 结构树 → 页索引 → Wiki 摘要 → 一次性落库。
/// 编译是索引的只读旁路：任何失败只落编译状态，不回滚、不阻断文档索引。
/// </summary>
public sealed partial class AiKnowledgeCompileExecutor(
    IAiKnowledgeCompileStore compileStore,
    IAiKnowledgeDocumentStore documentStore,
    StructureTreeBuilder treeBuilder,
    PageIndexBuilder pageIndexBuilder,
    WikiSummarizer wikiSummarizer,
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
        if (!options.Compile.Enabled)
        {
            await compileStore.SkipAsync(request.KnowledgeId, request.DocumentId, "compile_disabled", ct);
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

        var summarizerKey = "ai";
        var digest = AiKnowledgeCompileDigest.Compute(chunks, options.Compile.WikiSummaryEnabled, summarizerKey);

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
            var nodes = treeBuilder.Build(request.KnowledgeId, request.DocumentId, document.FileName, chunks,
                options.Compile.MaxEntitiesPerDoc);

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

            var counts = new AiKnowledgeCompileArtifactCounts(nodes.Count, pages.Count, wiki.Count);
            await compileStore.CompleteAsync(request.KnowledgeId, request.DocumentId, digest, counts,
                nodes, pages, wiki, timeProvider.GetUtcNow().UtcDateTime, ct);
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
