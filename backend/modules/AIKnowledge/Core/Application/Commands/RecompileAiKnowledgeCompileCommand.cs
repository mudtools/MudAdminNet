using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Commands;

/// <summary>
/// 重编入队：管理端单篇/整库入口。只校验权限、库存在性与有效编译开关，
/// 接受后由数据库任务表异步消费；目标代次取文档当前已发布代次。
/// </summary>
public sealed record RecompileAiKnowledgeCompileCommand(long KnowledgeId, long? DocumentId, bool Force)
    : ICommand<AiKnowledgeCompileEnqueueResult>;

public sealed partial class RecompileAiKnowledgeCompileCommandHandler(
    IAiKnowledgeStore store,
    IAiKnowledgeDocumentStore documentStore,
    IAiKnowledgeCompileQueueStore compileStore,
    IAiKnowledgeAccessGuard accessGuard,
    IOptions<AiRagOptions> ragOptions,
    ILogger<RecompileAiKnowledgeCompileCommandHandler> logger)
    : ICommandHandler<RecompileAiKnowledgeCompileCommand, AiKnowledgeCompileEnqueueResult>
{
    /// <summary>入队状态：编译总开关关闭。</summary>
    private const string StatusDisabled = "disabled";

    /// <summary>入队状态：已接受。</summary>
    private const string StatusAccepted = "accepted";

    /// <summary>入队状态：文档尚未就绪。</summary>
    private const string StatusNotReady = "not_ready";

    public async ValueTask<AiKnowledgeCompileEnqueueResult> Handle(RecompileAiKnowledgeCompileCommand command,
        CancellationToken cancellationToken)
    {
        // 与上传/重跑同口径：编译写产物属于维护动作，按 EditBit 授权。
        await accessGuard.EnsureAsync(command.KnowledgeId, AiKnowledgeResourceAccess.EditBit, cancellationToken);
        var knowledge = await store.GetAsync(command.KnowledgeId, cancellationToken)
                     ?? throw new ServiceException("知识库不存在");
        var compileEnabled = knowledge.CompileEnabled ?? ragOptions.Value.Compile.Enabled;
        if (!compileEnabled)
        {
            Log.Disabled(logger, command.KnowledgeId);
            return new AiKnowledgeCompileEnqueueResult(false, 0, 0, StatusDisabled, "知识编译未启用");
        }

        if (command.DocumentId is null)
        {
            var targets = await compileStore.ListReadyTargetsAsync(command.KnowledgeId, cancellationToken);
            if (targets.Count == 0)
            {
                return new AiKnowledgeCompileEnqueueResult(true, 0, 0, StatusAccepted, "没有就绪文档需要编译");
            }

            var outcome = await compileStore.RequestManyAsync(targets
                .Select(target => new CompileEnqueueIntent(command.KnowledgeId, target.DocumentId,
                    target.IndexGeneration, command.Force, AiKnowledgeCompileState.ManualPriority,
                    CompileEnqueueIntent.SourceManual))
                .ToList(), cancellationToken);
            Log.EnqueuedLibrary(logger, command.KnowledgeId, outcome.AcceptedCount, outcome.CoalescedCount);
            return Accepted(targets.Count, outcome,
                $"已投递 {targets.Count} 篇就绪文档的编译请求");
        }

        var document = await documentStore.GetDocumentAsync(command.DocumentId.Value, cancellationToken);
        if (document is null || document.KnowledgeId != command.KnowledgeId)
        {
            throw new ServiceException("知识文档不存在或不属于该知识库");
        }
        // 单篇重编面向"已就绪文档的补跑"：文档仍在索引/失败时入队只会在执行侧再被跳过，提前明确拒绝更诚实。
        if (document.Status != AiKnowledgeDocumentStatus.Ready)
        {
            return new AiKnowledgeCompileEnqueueResult(false, 0, 0, StatusNotReady, "文档尚未就绪，请等待索引完成后再重编");
        }
        var single = await compileStore.RequestAsync(new CompileEnqueueIntent(command.KnowledgeId, document.Id,
            document.IndexGeneration, command.Force, AiKnowledgeCompileState.ManualPriority,
            CompileEnqueueIntent.SourceManual), cancellationToken);
        Log.EnqueuedDocument(logger, command.KnowledgeId, document.Id, single.AcceptedCount, single.CoalescedCount);
        return Accepted(1, single, "已投递该文档的编译请求");
    }

    private static AiKnowledgeCompileEnqueueResult Accepted(int requested,
        AiKnowledgeCompileEnqueueOutcome outcome, string message)
        => new(true, outcome.AcceptedCount, outcome.CoalescedCount, StatusAccepted, message);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "重编请求被拒绝：知识编译未启用，knowledgeId={KnowledgeId}")]
        public static partial void Disabled(ILogger logger, long knowledgeId);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "整库重编已入队：knowledgeId={KnowledgeId}, accepted={AcceptedCount}, coalesced={CoalescedCount}")]
        public static partial void EnqueuedLibrary(ILogger logger, long knowledgeId, int acceptedCount,
            int coalescedCount);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "单篇重编已入队：knowledgeId={KnowledgeId}, documentId={DocumentId}, accepted={AcceptedCount}, coalesced={CoalescedCount}")]
        public static partial void EnqueuedDocument(ILogger logger, long knowledgeId, long documentId,
            int acceptedCount, int coalescedCount);
    }
}
