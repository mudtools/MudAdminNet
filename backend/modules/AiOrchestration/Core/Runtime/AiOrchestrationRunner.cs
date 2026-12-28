using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;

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

namespace MudAdmin.Modules.AiOrchestration.Runtime;

/// <summary>
/// 编排运行入口：graph 分流的模块侧实现，只依赖 Contracts 端口，不反向引用 <c>MudAdmin.AI</c>。
/// <para>
/// 职责边界：AI 层负责「装配」（发布快照解析、历史/附件装载、节点端口构造），本类型只负责
/// 「执行」——编译、建运行行、开跑 CAS、调度器执行、终态收口与挂起恢复。检查点/事件持久化由
/// <see cref="AiWorkflowRunRecorder"/> 承担，SSE 展示帧由 <see cref="AiOrchestrationStreamObserver"/> 承担，
/// 两者经 <see cref="AiRunObserverPipeline"/> 组合（持久化型在前，禁止把展示型放在前面）。
/// </para>
/// <para>
/// 幂等与并发：交互流按本轮生成全新 <c>runId/runKey</c>；续跑以 <c>WaitingForUser → Running</c> 的 CAS
/// 作为单飞第一道闸，重复提交只会有一方 <c>Advanced=true</c>。
/// </para>
/// </summary>
internal sealed partial class AiOrchestrationRunner(
    IOptions<AiOrchestrationOptions> options,
    AiWorkflowCompiler compiler,
    AiWorkflowRunner runner,
    IAiWorkflowRunStore runs,
    IAiWorkflowCheckpointStore checkpoints,
    IExecutionEventStore events,
    IIdGenerator idGenerator,
    TimeProvider clock,
    IAiOrchestrationRunContextProvider contexts,
    ILoggerFactory loggerFactory,
    ILogger<AiOrchestrationRunner> logger,
    IOptions<AiReplayOptions>? replayOptions = null) : IAiOrchestrationRunner
{
    /// <summary>单次执行租约（秒）：与检查点续租同口径。</summary>
    private TimeSpan Lease => TimeSpan.FromSeconds(
        options.Value.LeaseSeconds > 0 ? options.Value.LeaseSeconds : 120);

    private int ReplayPayloadMaxBytes => replayOptions?.Value.PayloadMaxBytes ?? 65536;

    /// <inheritdoc />
    public async Task<AiOrchestrationDispatch?> TryDispatchStreamAsync(
        AiChatRequest request, AiOrchestrationPreparedRun? prepared = null, CancellationToken ct = default)
    {
        if (!options.Value.Enabled)
        {
            // 总闸关闭时仍要识别 graph 智能体并显式报错，避免静默回落到 config 造成「配置不生效」错觉
            prepared ??= await contexts.PrepareAsync(request, ct).ConfigureAwait(false);
            if (prepared is null)
            {
                return null;
            }

            throw new AiChatException(AiChatErrorCodes.AgentUnavailable,
                "编排引擎总闸已关闭（Ai:Orchestration:Enabled=false），该编排图智能体暂不可用，请联系管理员开启或改用默认配置");
        }

        prepared ??= await contexts.PrepareAsync(request, ct).ConfigureAwait(false);
        if (prepared is null)
        {
            return null;
        }

        var compiled = CompileOrThrow(prepared.Workflow);
        var run = await CreateRunAsync(prepared, compiled, ct).ConfigureAwait(false);
        var runRequest = BuildRunRequest(run, prepared);

        var channel = Channel.CreateUnbounded<AiChatStreamChunk>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = true,
        });
        var streamObserver = new AiOrchestrationStreamObserver(channel.Writer, prepared.SessionId,
            prepared.AgentId, prepared.AgentVersionId, prepared.ModelKey);
        // 事件收录装饰器与检查点/事件观察者同源：模型/工具调用边界追加细粒度事件
        var recorder = CreateRecorder(run.Id);
        var ports = AiEventRecordingPorts.Wrap(prepared.Ports, recorder, ReplayPayloadMaxBytes);
        var observer = new AiRunObserverPipeline([recorder, streamObserver]);
        var shutdown = CancellationTokenSource.CreateLinkedTokenSource(ct);

        // 生产端在后台推进：流观察者只写通道（展示型吞异常），运行收敛与终态收口不依赖消费端在线
        _ = Task.Run(async () =>
        {
            try
            {
                var result = await runner.ExecuteAsync(compiled, runRequest, ports,
                    resume: null, seedCanvas: SeedCanvas(run, prepared), observer: observer,
                    ct: shutdown.Token).ConfigureAwait(false);
                await FinalizeAsync(run, result, prepared.Ports.Mask, streamObserver, shutdown.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
            {
                // 消费端断开/请求取消：不写检查点、不收尾终态，交回收扫描归位
            }
            catch (Exception exception)
            {
                Log.LogExecuteFailed(logger, exception, run.Id);
                await TryCompleteFailedAsync(run, exception).ConfigureAwait(false);
            }
            finally
            {
                channel.Writer.TryComplete();
                shutdown.Dispose();
            }
        }, CancellationToken.None);

        return new AiOrchestrationDispatch(ReadAsync(channel.Reader, shutdown, ct));
    }

    /// <inheritdoc />
    public async Task<AiChatReply?> TryDispatchAsync(
        AiChatRequest request, AiOrchestrationPreparedRun? prepared = null, CancellationToken ct = default)
    {
        if (!options.Value.Enabled)
        {
            prepared ??= await contexts.PrepareAsync(request, ct).ConfigureAwait(false);
            if (prepared is null)
            {
                return null;
            }

            throw new AiChatException(AiChatErrorCodes.AgentUnavailable,
                "编排引擎总闸已关闭（Ai:Orchestration:Enabled=false），该编排图智能体暂不可用，请联系管理员开启或改用默认配置");
        }

        prepared ??= await contexts.PrepareAsync(request, ct).ConfigureAwait(false);
        if (prepared is null)
        {
            return null;
        }

        var compiled = CompileOrThrow(prepared.Workflow);
        var run = await CreateRunAsync(prepared, compiled, ct).ConfigureAwait(false);
        var recorder = CreateRecorder(run.Id);
        var ports = AiEventRecordingPorts.Wrap(prepared.Ports, recorder, ReplayPayloadMaxBytes);
        var result = await runner.ExecuteAsync(compiled, BuildRunRequest(run, prepared), ports,
            resume: null, seedCanvas: SeedCanvas(run, prepared), observer: recorder, ct: ct)
            .ConfigureAwait(false);
        var finishedAt = await FinalizeAsync(run, result, prepared.Ports.Mask, null, ct).ConfigureAwait(false);

        if (result.Suspend is not null)
        {
            // 非流式路径没有 waiting_user 相位可用：以错误码向调用方表达待办
            throw new AiChatException(AiChatErrorCodes.WaitingUser,
                $"graph 运行已挂起等待人工处理（runId={run.Id}，节点 {result.Suspend.NodeId}）");
        }

        if (string.Equals(result.ErrorCode, AiOrchestrationRunCodes.ReplayRecordMissing, StringComparison.Ordinal))
        {
            throw new AiChatException(AiOrchestrationRunCodes.ReplayRecordMissing,
                $"录制回放缺少匹配记录或记录已截断（runId={run.Id}）");
        }

        var output = result.Canvas.FinalOutput;
        return new AiChatReply(
            SessionId: run.SessionId ?? prepared.SessionId,
            Content: output?.Content ?? string.Empty,
            Model: prepared.ModelKey,
            ModelKey: output?.ModelKey ?? prepared.ModelKey,
            Citations: output?.Citations,
            InputTokens: result.Canvas.InputTokens,
            OutputTokens: result.Canvas.OutputTokens,
            CompletedAt: finishedAt,
            DurationMs: (int)result.Duration.TotalMilliseconds);
    }

    /// <inheritdoc />
    public async Task<AiOrchestrationPendingSnapshot?> GetPendingSnapshotAsync(long runId,
        CancellationToken ct = default)
    {
        var run = await runs.GetAsync(runId, ct).ConfigureAwait(false);
        if (run is null || run.Status != AiWorkflowRunStatuses.WaitingForUser)
        {
            return null;
        }

        var checkpoint = await checkpoints.GetLatestAsync(runId, ct).ConfigureAwait(false);
        if (checkpoint is null)
        {
            return null;
        }

        var suspend = AiCanvasState.Restore(checkpoint.StateJson).PendingSuspend;
        if (suspend is null)
        {
            return null;
        }

        return new AiOrchestrationPendingSnapshot(run.Id, run.RunKey, suspend.NodeId, suspend.NodeType,
            suspend.ActionKind, suspend.FormSchemaJson, MapPendingAction(suspend), suspend.RequiredFields);
    }

    /// <inheritdoc />
    public async Task<AiOrchestrationResumeResult> ResumeAsync(long runId, AiOrchestrationResumeRequest request,
        CancellationToken ct = default)
    {
        var run = await runs.GetAsync(runId, ct).ConfigureAwait(false)
            ?? throw new AiChatException(AiChatErrorCodes.WorkflowRunNotFound, $"编排运行不存在：{runId}");
        if (!string.Equals(run.RunKey, request.RunKey, StringComparison.Ordinal))
        {
            throw new AiChatException(AiChatErrorCodes.WorkflowResumeRejected, "恢复幂等键与运行记录不一致");
        }

        var checkpoint = await checkpoints.GetLatestAsync(runId, ct).ConfigureAwait(false);
        if (checkpoint is null)
        {
            AiOrchestrationMetrics.OnCheckpointRecovered("rejected");
            throw new AiChatException(AiChatErrorCodes.WorkflowResumeRejected, "缺少可恢复的检查点");
        }

        // AI 层按运行绑定重建端口/历史/知识配置；DSL 三元组校验仍由本层执行
        var canvas = AiCanvasState.Restore(checkpoint.StateJson);
        var binding = new AiOrchestrationRunBinding(run.AgentId, run.AgentVersionId, run.SessionId,
            canvas.UserId, canvas.UserName, canvas.Query, canvas.Attachments, run.Source);
        var prepared = await contexts.PrepareResumeAsync(binding, ct).ConfigureAwait(false);

        AiCompiledWorkflow compiled;
        try
        {
            compiled = CompileOrThrow(prepared.Workflow);
            EnsureTripleMatched(compiled, run, checkpoint);
        }
        catch (AiChatException)
        {
            AiOrchestrationMetrics.OnCheckpointRecovered("rejected");
            throw;
        }

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        if (!await runs.TryResumeAsync(runId, nowUtc, Lease, ct).ConfigureAwait(false))
        {
            // CAS 未获取执行权：并发重复提交或已被回收，返回当前状态而不抛错
            AiOrchestrationMetrics.OnCheckpointRecovered("conflict");
            var current = await runs.GetAsync(runId, ct).ConfigureAwait(false);
            return new AiOrchestrationResumeResult(false, runId, current?.Status ?? run.Status);
        }

        // 恢复成功即一次「中断后重试」落地：审批时延以挂起边界检查点的创建时刻为起点。
        AiOrchestrationMetrics.OnCheckpointRecovered("restored");
        if (checkpoint.CreateTime is { } createdAt)
        {
            AiOrchestrationMetrics.OnApprovalWait((nowUtc - createdAt).TotalMilliseconds,
                canvas.PendingSuspend?.ActionKind);
        }

        var resume = new AiWorkflowRunResume(checkpoint.NodeId, request.Payload, canvas);
        var runRequest = BuildRunRequest(run, prepared);
        var recorder = CreateRecorder(runId);
        var ports = AiEventRecordingPorts.Wrap(prepared.Ports, recorder, ReplayPayloadMaxBytes);
        var result = await runner.ExecuteAsync(compiled, runRequest, ports, resume: resume,
            observer: recorder, ct: ct).ConfigureAwait(false);
        await FinalizeAsync(run, result, prepared.Ports.Mask, null, ct).ConfigureAwait(false);
        return new AiOrchestrationResumeResult(true, runId, result.Status, result.ErrorCode);
    }

    /// <summary>
    /// 消费端枚举：提前退出（前端断开/请求取消）时联动取消生产端，避免继续产生无人消费的已服务输出。
    /// </summary>
    private static async IAsyncEnumerable<AiChatStreamChunk> ReadAsync(
        ChannelReader<AiChatStreamChunk> reader,
        CancellationTokenSource shutdown,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        try
        {
            await foreach (var chunk in reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                yield return chunk;
            }
        }
        finally
        {
            // 生产端收敛时会释放联动 CTS；正常完成时本端可能晚于该释放动作，取消失败按已释放忽略
            try
            {
                await shutdown.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
                // 生产端已完成并释放：无需再联动取消
            }
        }
    }

    /// <summary>编译为可执行图；失败统一转为对话链路口径的 <see cref="AiChatException"/>。</summary>
    private AiCompiledWorkflow CompileOrThrow(AiWorkflowDsl workflow)
    {
        try
        {
            return compiler.BuildExecutable(workflow);
        }
        catch (AiWorkflowCompileException exception)
        {
            var detail = string.Join("；", exception.Issues
                .Select(static issue => $"{issue.NodeId}.{issue.Field}: {issue.Code} {issue.Message}"));
            throw new AiChatException(AiChatErrorCodes.AgentUnavailable, $"graph 编译失败：{detail}");
        }
    }

    /// <summary>创建并开跑运行记录：全新 runId/runKey，Pending → Running CAS。</summary>
    private async Task<SysAiWorkflowRun> CreateRunAsync(AiOrchestrationPreparedRun prepared,
        AiCompiledWorkflow compiled, CancellationToken ct)
    {
        var runId = idGenerator.NextId();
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
        await runs.CreateAsync(run, ct).ConfigureAwait(false);
        if (!await runs.TryStartAsync(runId, clock.GetUtcNow().UtcDateTime, Lease, ct).ConfigureAwait(false))
        {
            throw new AiChatException(AiChatErrorCodes.AgentUnavailable, "graph 运行启动冲突，请重试");
        }

        // 重试率分母：只统计真正取得执行权的发起（Pending → Running），未开跑不计。
        AiOrchestrationMetrics.OnRunStarted();
        return run;
    }

    private AiWorkflowRunRequest BuildRunRequest(SysAiWorkflowRun run, AiOrchestrationPreparedRun prepared)
        => new(run.Id, run.RunKey, run.Source, run.AgentId, run.AgentVersionId, run.SessionId,
            prepared.UserId, prepared.UserName, prepared.Query, prepared.Attachments, prepared.History,
            prepared.KnowledgeConfig, run.BudgetNodes, run.BudgetTokens,
            options.Value.MaxWallClockSeconds);

    /// <summary>
    /// 评测种子画布：<see cref="AiOrchestrationPreparedRun.Variables"/> 非空时以其为初始全局变量
    /// （调度器据此跳过 DSL 默认值注入，复现被测输入）；交互链路恒为空，行为与既有路径完全一致。
    /// </summary>
    private static AiCanvasState? SeedCanvas(SysAiWorkflowRun run, AiOrchestrationPreparedRun prepared)
    {
        if (prepared.Variables is not { Count: > 0 })
        {
            return null;
        }

        var canvas = new AiCanvasState
        {
            RunId = run.Id,
            RunKey = run.RunKey,
            Source = run.Source,
            AgentId = run.AgentId,
            AgentVersionId = run.AgentVersionId,
            SessionId = run.SessionId,
        };
        foreach (var pair in prepared.Variables)
        {
            canvas.SetVariable(pair.Key, pair.Value);
        }

        return canvas;
    }

    /// <summary>
    /// 终态收口：取消不写终态；挂起已由 recorder 置 WaitingForUser；其余终态统一落库。
    /// 随后（流式路径）下发终答/引用与 done 元信息帧。返回服务端完成时刻。
    /// </summary>
    private async Task<DateTime> FinalizeAsync(SysAiWorkflowRun run, AiWorkflowRunResult result,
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

        if (result.Suspend is null && result.Status != AiWorkflowRunStatuses.Cancelled)
        {
            var failedJson = result.Canvas.FailedNodes.Count == 0
                ? null
                : JsonSerializer.Serialize(result.Canvas.FailedNodes, JsonDefaults.Storage);
            var completed = await runs.CompleteAsync(run.Id, result.Status, result.ErrorCode, null,
                result.Canvas.UsedNodes, inputTokens + outputTokens, failedJson, finishedAt, ct).ConfigureAwait(false);
            if (!completed)
            {
                Log.LogCompleteConflict(logger, run.Id, result.Status);
            }
        }

        if (streamObserver is not null)
        {
            await streamObserver.WriteFinalAsync(content ?? string.Empty, result.Canvas.FinalOutput?.Citations,
                inputTokens, outputTokens, result.Duration, finishedAt, ct).ConfigureAwait(false);
        }

        return finishedAt;
    }

    /// <summary>生产端异常后的兜底收口：尽力置 Failed，失败仅告警（不改变已发生的副作用）。</summary>
    private async Task TryCompleteFailedAsync(SysAiWorkflowRun run, Exception exception)
    {
        try
        {
            var message = exception.Message;
            if (message.Length > SysAiWorkflowRun.ErrorMessageMaxLength)
            {
                message = message[..SysAiWorkflowRun.ErrorMessageMaxLength];
            }

            var code = exception is AiReplayRecordMissingException
                ? AiOrchestrationRunCodes.ReplayRecordMissing
                : AiOrchestrationRunCodes.NodeFailed;
            await runs.CompleteAsync(run.Id, AiWorkflowRunStatuses.Failed, code,
                message, run.UsedNodes, run.UsedTokens, null, clock.GetUtcNow().UtcDateTime, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception fallback)
        {
            Log.LogCompleteFallbackFailed(logger, fallback, run.Id);
        }
    }

    private AiWorkflowRunRecorder CreateRecorder(long runId)
        => new(checkpoints, runs, events, clock, loggerFactory.CreateLogger<AiWorkflowRunRecorder>(), runId,
            options.Value.LeaseSeconds);

    /// <summary>
    /// 三元组校验：当前快照与运行绑定、检查点三者必须一致，任何漂移都拒绝续跑，
    /// 避免用旧检查点在新图上重放产生错误副作用。
    /// </summary>
    private static void EnsureTripleMatched(AiCompiledWorkflow compiled, SysAiWorkflowRun run,
        SysAiWorkflowCheckpoint checkpoint)
    {
        var matches = string.Equals(compiled.SemanticHash, run.WorkflowDslHash, StringComparison.Ordinal)
            && compiled.Dsl.SchemaVersion == run.WorkflowSchemaVersion
            && string.Equals(AiWorkflowDslCodec.CompilerVersion, run.CompilerVersion, StringComparison.Ordinal)
            && string.Equals(checkpoint.DslHash, run.WorkflowDslHash, StringComparison.Ordinal)
            && checkpoint.WorkflowSchemaVersion == run.WorkflowSchemaVersion
            && string.Equals(checkpoint.CompilerVersion, run.CompilerVersion, StringComparison.Ordinal);
        if (!matches)
        {
            throw new AiChatException(AiChatErrorCodes.WorkflowResumeRejected,
                "DSL 语义哈希/schema 版本/编译器版本与运行绑定快照不一致，拒绝续跑");
        }
    }

    private static AiPendingAction MapPendingAction(AiNodeSuspend suspend)
        => new(suspend.RunId, suspend.NodeType, suspend.ActionKind, suspend.Summary, suspend.ActionKind,
            RunId: suspend.RunId, NodeId: suspend.NodeId, FormSchemaJson: suspend.FormSchemaJson,
            RequiredFields: suspend.RequiredFields);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error,
            Message = "编排运行执行异常（已兜底收口）：runId={RunId}")]
        public static partial void LogExecuteFailed(ILogger logger, Exception exception, long runId);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "编排运行终态收口 CAS 失败（已被回收或收口）：runId={RunId} status={Status}")]
        public static partial void LogCompleteConflict(ILogger logger, long runId, string status);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "编排运行异常兜底收口失败：runId={RunId}")]
        public static partial void LogCompleteFallbackFailed(ILogger logger, Exception exception, long runId);
    }
}
