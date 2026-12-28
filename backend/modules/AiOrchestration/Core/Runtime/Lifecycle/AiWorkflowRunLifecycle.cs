using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Dsl;
using MudAdmin.Modules.AiOrchestration.Persistence;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Lifecycle;

/// <summary>
/// 编排运行生命周期单一实现点：建运行行 + 开跑 CAS、终态收口、异常兜底置失败与录制器创建。
/// 交互运行入口与检查点分叉服务共用同一套口径，消除「同一职责两处各写一遍」导致的漂移。
/// </summary>
public sealed partial class AiWorkflowRunLifecycle(
    IAiWorkflowRunStore runs,
    IIdGenerator idGenerator,
    TimeProvider clock,
    IOptions<AiOrchestrationOptions> options,
    IAiWorkflowRunRecorderFactory recorderFactory,
    ILogger<AiWorkflowRunLifecycle> logger)
{
    private readonly IAiWorkflowRunStore _runs = runs ?? throw new ArgumentNullException(nameof(runs));
    private readonly IIdGenerator _idGenerator = idGenerator ?? throw new ArgumentNullException(nameof(idGenerator));
    private readonly IAiWorkflowRunRecorderFactory _recorderFactory = recorderFactory
        ?? throw new ArgumentNullException(nameof(recorderFactory));

    /// <summary>单次执行租约（秒）：与检查点续租同口径。</summary>
    public TimeSpan Lease => TimeSpan.FromSeconds(
        options.Value.LeaseSeconds > 0 ? options.Value.LeaseSeconds : 120);

    /// <summary>创建录制器：绑定 runId，构造口径统一由工厂承接。</summary>
    public AiWorkflowRunRecorder CreateRecorder(long runId) => _recorderFactory.Create(runId);

    /// <summary>创建并开跑交互运行记录：全新 runId/runKey，Pending → Running CAS。</summary>
    public async Task<SysAiWorkflowRun> CreateGraphRunAsync(AiOrchestrationPreparedRun prepared,
        AiCompiledWorkflow compiled, CancellationToken ct)
    {
        var runId = _idGenerator.NextId();
        var run = new SysAiWorkflowRun
        {
            Id = runId,
            RunKey = runId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Source = prepared.Source,
            SessionId = prepared.SessionId,
            AgentId = prepared.AgentId,
            AgentVersionId = prepared.AgentVersionId,
            OrchestrationMode = AiOrchestrationModes.Graph,
            WorkflowDslHash = compiled.SemanticHash,
            WorkflowSchemaVersion = compiled.Dsl.SchemaVersion,
            CompilerVersion = AiWorkflowDslCodec.CompilerVersion,
            BudgetNodes = options.Value.MaxNodesPerRun,
            BudgetTokens = options.Value.MaxTokensPerRun,
            Status = AiWorkflowRunStatuses.Pending,
        };
        await _runs.CreateAsync(run, ct).ConfigureAwait(false);
        if (!await _runs.TryStartAsync(runId, clock.GetUtcNow().UtcDateTime, Lease, ct).ConfigureAwait(false))
        {
            throw new AiChatException(AiChatErrorCodes.AgentUnavailable, "graph 运行启动冲突，请重试");
        }

        // 重试率分母：只统计真正取得执行权的发起（Pending → Running），未开跑不计。
        AiOrchestrationMetrics.OnRunStarted();
        return run;
    }

    /// <summary>创建并开跑分叉运行记录：预算继承源运行，来源标记 ForkedFromCheckpointId/ResumeFromRunId。</summary>
    public async Task<SysAiWorkflowRun> CreateForkedRunAsync(SysAiWorkflowRun sourceRun,
        SysAiWorkflowCheckpoint checkpoint, AiCompiledWorkflow compiled, string runKey, CancellationToken ct)
    {
        var newRunId = _idGenerator.NextId();
        var newRun = new SysAiWorkflowRun
        {
            Id = newRunId,
            RunKey = runKey,
            Source = AiWorkflowRunSources.Automation,
            SessionId = null,
            AgentId = sourceRun.AgentId,
            AgentVersionId = sourceRun.AgentVersionId,
            OrchestrationMode = sourceRun.OrchestrationMode,
            WorkflowDslHash = compiled.SemanticHash,
            WorkflowSchemaVersion = compiled.Dsl.SchemaVersion,
            CompilerVersion = AiWorkflowDslCodec.CompilerVersion,
            Status = AiWorkflowRunStatuses.Pending,
            ForkedFromCheckpointId = checkpoint.Id,
            ResumeFromRunId = sourceRun.Id,
            BudgetNodes = sourceRun.BudgetNodes,
            BudgetTokens = sourceRun.BudgetTokens,
            UsedNodes = 0,
        };

        await _runs.CreateAsync(newRun, ct).ConfigureAwait(false);
        if (!await _runs.TryStartAsync(newRunId, clock.GetUtcNow().UtcDateTime, Lease, ct).ConfigureAwait(false))
        {
            throw new AiCheckpointForkException(AiCheckpointForkException.StartConflict,
                "分叉运行启动冲突，请稍后重试");
        }

        return newRun;
    }

    /// <summary>是否应收口终态：挂起已由 recorder 置 WaitingForUser，取消不写终态。</summary>
    public static bool ShouldComplete(AiWorkflowRunResult result)
        => result.Suspend is null && result.Status != AiWorkflowRunStatuses.Cancelled;

    /// <summary>终态收口：统一写回状态/错误码/用量/失败节点，返回 CAS 结果。</summary>
    public async Task<bool> CompleteAsync(SysAiWorkflowRun run, AiWorkflowRunResult result, CancellationToken ct)
    {
        var failedJson = result.Canvas.FailedNodes.Count == 0
            ? null
            : JsonSerializer.Serialize(result.Canvas.FailedNodes, JsonDefaults.Storage);
        return await _runs.CompleteAsync(run.Id, result.Status, result.ErrorCode, null,
            result.Canvas.UsedNodes, result.Canvas.InputTokens + result.Canvas.OutputTokens, failedJson,
            clock.GetUtcNow().UtcDateTime, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 终态收口（交互路径）：脱敏终答后写库，再下发终答/引用与 done 元信息帧。返回服务端完成时刻。
    /// </summary>
    internal async Task<DateTime> FinalizeAsync(SysAiWorkflowRun run, AiWorkflowRunResult result,
        IAiNodeContentMaskPort mask, AiOrchestrationStreamObserver? streamObserver, CancellationToken ct)
    {
        var finishedAt = clock.GetUtcNow().UtcDateTime;
        var inputTokens = result.Canvas.InputTokens;
        var outputTokens = result.Canvas.OutputTokens;
        var content = result.Canvas.FinalOutput?.Content;
        if (!string.IsNullOrEmpty(content))
        {
            content = await mask.MaskAsync(content, ct).ConfigureAwait(false);
        }

        if (ShouldComplete(result) && !await CompleteAsync(run, result, ct).ConfigureAwait(false))
        {
            Log.LogCompleteConflict(logger, run.Id, result.Status);
        }

        if (streamObserver is not null)
        {
            await streamObserver.WriteFinalAsync(content ?? string.Empty, result.Canvas.FinalOutput?.Citations,
                inputTokens, outputTokens, result.Duration, finishedAt, ct).ConfigureAwait(false);
        }

        return finishedAt;
    }

    /// <summary>生产端异常后的兜底收口：尽力置 Failed，失败仅告警（不改变已发生的副作用）。</summary>
    public async Task TryMarkFailedAsync(SysAiWorkflowRun run, string code, string message)
    {
        try
        {
            if (message.Length > SysAiWorkflowRun.ErrorMessageMaxLength)
            {
                message = message[..SysAiWorkflowRun.ErrorMessageMaxLength];
            }

            await _runs.CompleteAsync(run.Id, AiWorkflowRunStatuses.Failed, code, message, run.UsedNodes,
                run.UsedTokens, null, clock.GetUtcNow().UtcDateTime, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception fallback)
        {
            Log.LogCompleteFallbackFailed(logger, fallback, run.Id);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "编排运行终态收口 CAS 失败（已被回收或收口）：runId={RunId} status={Status}")]
        public static partial void LogCompleteConflict(ILogger logger, long runId, string status);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "编排运行异常兜底收口失败：runId={RunId}")]
        public static partial void LogCompleteFallbackFailed(ILogger logger, Exception exception, long runId);
    }
}
