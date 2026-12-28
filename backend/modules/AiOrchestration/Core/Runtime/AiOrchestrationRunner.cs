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
using MudAdmin.Modules.AiOrchestration.Runtime.Lifecycle;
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
/// 作为单飞第一道闸，重复提交只会有一方 <c>Advanced=true</c>。运行生命周期（建运行/开跑 CAS/
/// 终态收口/兜底置失败）统一委托 <see cref="AiWorkflowRunLifecycle"/>。
/// </para>
/// </summary>
internal sealed partial class AiOrchestrationRunner(
    IOptions<AiOrchestrationOptions> options,
    AiWorkflowCompiler compiler,
    AiWorkflowRunner runner,
    IAiWorkflowRunStore runs,
    IAiWorkflowCheckpointStore checkpoints,
    TimeProvider clock,
    IAiOrchestrationRunContextProvider contexts,
    ILogger<AiOrchestrationRunner> logger,
    IOptions<AiReplayOptions> replayOptions,
    AiWorkflowRunLifecycle lifecycle) : IAiOrchestrationRunner
{
    /// <summary>回放载荷上限：由部署配置统一给出，未显式配置时取选项默认值。</summary>
    private int ReplayPayloadMaxBytes => replayOptions.Value.PayloadMaxBytes;

    /// <summary>流式与非流式入口共用的前置：总闸校验、AI 层装配、编译与建运行开跑。</summary>
    private async Task<PreparedExecution?> PrepareExecutionAsync(AiChatRequest request,
        AiOrchestrationPreparedRun? prepared, CancellationToken ct)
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
        var run = await lifecycle.CreateGraphRunAsync(prepared, compiled, ct).ConfigureAwait(false);
        return new PreparedExecution(prepared, compiled, run);
    }

    /// <inheritdoc />
    public async Task<AiOrchestrationDispatch?> TryDispatchStreamAsync(
        AiChatRequest request, AiOrchestrationPreparedRun? prepared = null, CancellationToken ct = default)
    {
        var execution = await PrepareExecutionAsync(request, prepared, ct).ConfigureAwait(false);
        if (execution is null)
        {
            return null;
        }

        var (ready, compiled, run) = execution;
        var runRequest = BuildRunRequest(run, ready);

        var channel = Channel.CreateUnbounded<AiChatStreamChunk>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = true,
        });
        var streamObserver = new AiOrchestrationStreamObserver(channel.Writer, ready.SessionId,
            ready.AgentId, ready.AgentVersionId, ready.ModelKey);
        // 事件收录装饰器与检查点/事件观察者同源：模型/工具调用边界追加细粒度事件
        var recorder = lifecycle.CreateRecorder(run.Id);
        var ports = AiEventRecordingPorts.Wrap(ready.Ports, recorder, ReplayPayloadMaxBytes);
        var observer = new AiRunObserverPipeline([recorder, streamObserver]);
        var shutdown = CancellationTokenSource.CreateLinkedTokenSource(ct);

        // 生产端在后台推进：流观察者只写通道（展示型吞异常），运行收敛与终态收口不依赖消费端在线
        _ = Task.Run(async () =>
        {
            try
            {
                var result = await runner.ExecuteAsync(compiled, runRequest, ports,
                    resume: null, seedCanvas: SeedCanvas(run, ready), observer: observer,
                    ct: shutdown.Token).ConfigureAwait(false);
                await lifecycle.FinalizeAsync(run, result, ready.Ports.Mask, streamObserver, shutdown.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
            {
                // 消费端断开/请求取消：不写检查点、不收尾终态，交回收扫描归位
            }
            catch (Exception exception)
            {
                Log.LogExecuteFailed(logger, exception, run.Id);
                var code = exception is AiReplayRecordMissingException
                    ? AiOrchestrationRunCodes.ReplayRecordMissing
                    : AiOrchestrationRunCodes.NodeFailed;
                await lifecycle.TryMarkFailedAsync(run, code, exception.Message).ConfigureAwait(false);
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
        var execution = await PrepareExecutionAsync(request, prepared, ct).ConfigureAwait(false);
        if (execution is null)
        {
            return null;
        }

        var (ready, compiled, run) = execution;
        var recorder = lifecycle.CreateRecorder(run.Id);
        var ports = AiEventRecordingPorts.Wrap(ready.Ports, recorder, ReplayPayloadMaxBytes);
        var result = await runner.ExecuteAsync(compiled, BuildRunRequest(run, ready), ports,
            resume: null, seedCanvas: SeedCanvas(run, ready), observer: recorder, ct: ct)
            .ConfigureAwait(false);
        var finishedAt = await lifecycle.FinalizeAsync(run, result, ready.Ports.Mask, null, ct)
            .ConfigureAwait(false);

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
            SessionId: run.SessionId ?? ready.SessionId,
            Content: output?.Content ?? string.Empty,
            Model: ready.ModelKey,
            ModelKey: output?.ModelKey ?? ready.ModelKey,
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
            AiCompiledWorkflowGuard.EnsureRunBound(compiled, run, checkpoint);
        }
        catch (AiChatException)
        {
            AiOrchestrationMetrics.OnCheckpointRecovered("rejected");
            throw;
        }

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        if (!await runs.TryResumeAsync(runId, nowUtc, lifecycle.Lease, ct).ConfigureAwait(false))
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
        var recorder = lifecycle.CreateRecorder(runId);
        var ports = AiEventRecordingPorts.Wrap(prepared.Ports, recorder, ReplayPayloadMaxBytes);
        var result = await runner.ExecuteAsync(compiled, runRequest, ports, resume: resume,
            observer: recorder, ct: ct).ConfigureAwait(false);
        await lifecycle.FinalizeAsync(run, result, prepared.Ports.Mask, null, ct).ConfigureAwait(false);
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

    private static AiPendingAction MapPendingAction(AiNodeSuspend suspend)
        => new(suspend.RunId, suspend.NodeType, suspend.ActionKind, suspend.Summary, suspend.ActionKind,
            RunId: suspend.RunId, NodeId: suspend.NodeId, FormSchemaJson: suspend.FormSchemaJson,
            RequiredFields: suspend.RequiredFields);

    /// <summary>前置产物：AI 层装配结果 + 编译图 + 已开跑的运行行。</summary>
    private sealed record PreparedExecution(AiOrchestrationPreparedRun Prepared, AiCompiledWorkflow Compiled,
        SysAiWorkflowRun Run);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error,
            Message = "编排运行执行异常（已兜底收口）：runId={RunId}")]
        public static partial void LogExecuteFailed(ILogger logger, Exception exception, long runId);
    }
}
