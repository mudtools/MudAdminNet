using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Runtime.Lifecycle;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiOrchestration.Runtime;

/// <summary>分叉校验失败：携带稳定错误码，由控制器收敛为业务失败响应（不抛未处理 500）。</summary>
public sealed class AiCheckpointForkException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;

    public const string RunNotFound = "FORK_RUN_NOT_FOUND";
    public const string CheckpointNotFound = "FORK_CHECKPOINT_NOT_FOUND";
    public const string Forbidden = "FORK_FORBIDDEN";
    public const string TripleMismatch = "FORK_CHECKPOINT_TRIPLE_MISMATCH";
    public const string NodeMissing = "FORK_CHECKPOINT_NODE_MISSING";
    public const string CheckpointSuspended = "FORK_CHECKPOINT_SUSPENDED";
    public const string VariableInvalid = "FORK_VARIABLE_INVALID";
    public const string OutputInvalid = "FORK_OUTPUT_INVALID";
    public const string RunKeyConflict = "FORK_RUN_KEY_CONFLICT";
    public const string StartConflict = "FORK_START_CONFLICT";
    public const string ContextUnavailable = "FORK_CONTEXT_UNAVAILABLE";
}

/// <summary>已完成同步校验与种子画布构建的分叉任务，交由后台独立作用域执行。</summary>
public sealed record AiForkPreparation(
    AiReplayForkResult Result,
    SysAiWorkflowRun Run,
    AiCanvasState SeedCanvas,
    AiCompiledWorkflow Compiled,
    AiOrchestrationRunBinding Binding);

/// <summary>
/// 检查点摘要查询与受控分叉：原检查点与原运行只读不可变，
/// 新运行以种子画布从就绪边界续跑；归属校验原画布 <c>UserId</c>（或管理员），挂起与三元组漂移拒绝。
/// 运行行的创建/开跑 CAS、终态收口与兜底置失败统一委托 <see cref="AiWorkflowRunLifecycle"/>。
/// </summary>
public sealed partial class AiCheckpointForkService(
    IAiWorkflowRunStore runs,
    IAiWorkflowCheckpointStore checkpoints,
    IExecutionEventStore events,
    AiWorkflowCompiler compiler,
    AiWorkflowRunner runner,
    ICurrentUser currentUser,
    IAiOrchestrationRunContextProvider contexts,
    IOptions<AiOrchestrationOptions> options,
    IOptions<AiReplayOptions> replayOptions,
    ILogger<AiCheckpointForkService> logger,
    AiWorkflowRunLifecycle lifecycle)
{
    private const string SuspendedStatus = "suspended";
    private const string CompletedStatus = "completed";
    private const string VariablePrefix = "variables:";

    /// <summary>列出运行的检查点摘要（绝不返回 StateJson 或完整画布正文）。</summary>
    public async Task<IReadOnlyList<AiCheckpointSummaryVo>> ListCheckpointsAsync(long runId,
        CancellationToken ct = default)
    {
        if (await runs.GetAsync(runId, ct).ConfigureAwait(false) is null)
        {
            throw new AiCheckpointForkException(AiCheckpointForkException.RunNotFound,
                $"编排运行不存在：{runId}");
        }

        var rows = await checkpoints.ListByRunAsync(runId, ct).ConfigureAwait(false);
        if (rows.Count == 0)
        {
            return [];
        }

        var canvases = new List<AiCanvasState?>(rows.Count);
        AiCanvasState? ownerCanvas = null;
        foreach (var row in rows)
        {
            var canvas = TryRestore(row.StateJson);
            canvases.Add(canvas);
            ownerCanvas ??= canvas;
        }

        EnsureAccess(ownerCanvas?.UserId ?? 0);

        var result = new List<AiCheckpointSummaryVo>(rows.Count);
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            var canvas = canvases[index];
            result.Add(new AiCheckpointSummaryVo(
                row.Id,
                row.RunId,
                string.IsNullOrEmpty(row.NodeId) ? null : row.NodeId,
                row.Cursor,
                row.CreateTime,
                canvas?.UsedNodes ?? row.Cursor,
                canvas?.PendingSuspend is not null ? SuspendedStatus : CompletedStatus));
        }

        return result;
    }

    /// <summary>校验并落库新分叉运行（Pending→Running），写入首条 node_forked 审计事件。</summary>
    public async Task<AiForkPreparation> PrepareForkAsync(AiReplayForkRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var run = await runs.GetAsync(request.RunId, ct).ConfigureAwait(false)
            ?? throw new AiCheckpointForkException(AiCheckpointForkException.RunNotFound,
                $"编排运行不存在：{request.RunId}");

        var rows = await checkpoints.ListByRunAsync(run.Id, ct).ConfigureAwait(false);
        var checkpoint = rows.FirstOrDefault(row => row.Id == request.CheckpointId)
            ?? throw new AiCheckpointForkException(AiCheckpointForkException.CheckpointNotFound,
                $"检查点 {request.CheckpointId} 不存在或不属于运行 {request.RunId}");

        AiCanvasState canvas;
        try
        {
            canvas = AiCanvasState.Restore(checkpoint.StateJson);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException)
        {
            throw new AiCheckpointForkException(AiCheckpointForkException.CheckpointNotFound,
                "检查点画布快照损坏，无法分叉");
        }

        EnsureAccess(canvas.UserId);

        if (canvas.PendingSuspend is not null)
        {
            throw new AiCheckpointForkException(AiCheckpointForkException.CheckpointSuspended,
                "挂起中的检查点不支持分叉，请选择未挂起的已完成检查点");
        }

        var binding = new AiOrchestrationRunBinding(run.AgentId, run.AgentVersionId, run.SessionId,
            canvas.UserId, canvas.UserName, canvas.Query, canvas.Attachments, run.Source);
        var prepared = await contexts.PrepareResumeAsync(binding, ct).ConfigureAwait(false);
        var compiled = CompileCurrent(prepared.Workflow);
        AiCompiledWorkflowGuard.EnsureCheckpointBound(checkpoint, compiled);
        EnsureNodeExists(checkpoint, compiled);
        EnsureOverridesAllowed(request, canvas, compiled);

        var runKey = await ResolveRunKeyAsync(request.RunKey, ct).ConfigureAwait(false);
        var newRun = await lifecycle.CreateForkedRunAsync(run, checkpoint, compiled, runKey, ct)
            .ConfigureAwait(false);
        var seed = BuildSeedCanvas(canvas, newRun, request);
        var auditPayload = JsonSerializer.Serialize(new
        {
            checkpointId = checkpoint.Id,
            sourceRunId = run.Id,
            nodeId = checkpoint.NodeId,
            cursor = checkpoint.Cursor,
            nodeOutputs = request.NodeOutputs?.Keys.ToArray() ?? []
        }, JsonDefaults.Storage);
        await events.AppendAsync(new AiExecutionEventWrite(newRun.Id, AiExecutionEventTypes.NodeForked,
            checkpoint.NodeId, null, auditPayload), ct).ConfigureAwait(false);

        return new AiForkPreparation(new AiReplayForkResult(newRun.Id, runKey), newRun, seed, compiled, binding);
    }

    /// <summary>后台独立作用域推进分叉运行并 CAS 收口；任何异常兜底置 Failed，绝不遗留永久 Running。</summary>
    public async Task RunPreparedForkAsync(AiForkPreparation preparation, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(preparation);
        var run = preparation.Run;
        try
        {
            var prepared = await contexts.PrepareResumeAsync(preparation.Binding, ct).ConfigureAwait(false);
            var compiled = compiler.BuildExecutable(prepared.Workflow);
            if (!string.Equals(compiled.SemanticHash, preparation.Compiled.SemanticHash, StringComparison.Ordinal))
            {
                await lifecycle.TryMarkFailedAsync(run, AiChatErrorCodes.WorkflowResumeRejected,
                    "分叉执行前图版本已变化，拒绝续跑").ConfigureAwait(false);
                return;
            }

            var recorder = lifecycle.CreateRecorder(run.Id);
            var ports = AiEventRecordingPorts.Wrap(prepared.Ports, recorder, replayOptions.Value.PayloadMaxBytes);
            var seed = preparation.SeedCanvas.Clone();
            seed.RunId = run.Id;
            seed.RunKey = run.RunKey;
            seed.Source = run.Source;
            seed.SessionId = null;
            seed.PendingSuspend = null;

            var request = new AiWorkflowRunRequest(run.Id, run.RunKey, run.Source, run.AgentId,
                run.AgentVersionId, null, seed.UserId, seed.UserName, seed.Query, seed.Attachments,
                prepared.History, prepared.KnowledgeConfig, run.BudgetNodes, run.BudgetTokens,
                options.Value.MaxWallClockSeconds);
            var result = await runner.ExecuteAsync(compiled, request, ports, resume: null,
                seedCanvas: seed, observer: recorder, ct: ct).ConfigureAwait(false);

            if (AiWorkflowRunLifecycle.ShouldComplete(result))
            {
                await lifecycle.CompleteAsync(run, result, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await lifecycle.TryMarkFailedAsync(run, AiOrchestrationRunCodes.ExecutionCancelled,
                "分叉运行被取消").ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Log.LogForkExecuteFailed(logger, exception, run.Id);
            var code = exception is AiReplayRecordMissingException
                ? AiOrchestrationRunCodes.ReplayRecordMissing
                : AiOrchestrationRunCodes.NodeFailed;
            await lifecycle.TryMarkFailedAsync(run, code, exception.Message).ConfigureAwait(false);
        }
    }

    private void EnsureAccess(long ownerUserId)
    {
        if (currentUser.IsAdmin)
        {
            return;
        }

        if (currentUser.UserId is not > 0 || currentUser.UserId.Value != ownerUserId)
        {
            throw new AiCheckpointForkException(AiCheckpointForkException.Forbidden, "无权访问或分叉该运行");
        }
    }

    private AiCompiledWorkflow CompileCurrent(AiWorkflowDsl workflow)
    {
        try
        {
            return compiler.BuildExecutable(workflow);
        }
        catch (AiWorkflowCompileException exception)
        {
            throw new AiCheckpointForkException(AiCheckpointForkException.TripleMismatch,
                $"当前发布图编译失败，拒绝分叉：{exception.Message}");
        }
    }

    private static void EnsureNodeExists(SysAiWorkflowCheckpoint checkpoint, AiCompiledWorkflow compiled)
    {
        if (string.IsNullOrWhiteSpace(checkpoint.NodeId) || !compiled.NodesById.ContainsKey(checkpoint.NodeId))
        {
            throw new AiCheckpointForkException(AiCheckpointForkException.NodeMissing,
                $"检查点节点不存在于当前编译图：{checkpoint.NodeId}");
        }
    }

    private static void EnsureOverridesAllowed(AiReplayForkRequest request, AiCanvasState canvas,
        AiCompiledWorkflow compiled)
    {
        if (request.Variables is { Count: > 0 })
        {
            var declared = compiled.Dsl.Variables?.Keys.ToHashSet(StringComparer.Ordinal)
                ?? new HashSet<string>(StringComparer.Ordinal);
            foreach (var key in request.Variables.Keys)
            {
                var name = StripPrefix(key);
                var known = declared.Contains(name)
                    || canvas.Variables.ContainsKey(key)
                    || canvas.Variables.ContainsKey(VariablePrefix + name);
                if (!known)
                {
                    throw new AiCheckpointForkException(AiCheckpointForkException.VariableInvalid,
                        $"变量未在 DSL 声明且不存在于原画布：{key}");
                }
            }
        }

        if (request.NodeOutputs is { Count: > 0 })
        {
            var allowed = new HashSet<string>(canvas.CompletedNodes, StringComparer.Ordinal);
            foreach (var nodeId in canvas.Outputs.Keys)
            {
                allowed.Add(nodeId);
            }

            foreach (var nodeId in request.NodeOutputs.Keys)
            {
                if (!allowed.Contains(nodeId) || !compiled.NodesById.ContainsKey(nodeId))
                {
                    throw new AiCheckpointForkException(AiCheckpointForkException.OutputInvalid,
                        $"仅允许覆盖检查点已完成或已有输出且当前图存在的节点：{nodeId}");
                }
            }
        }
    }

    private async Task<string> ResolveRunKeyAsync(string? requested, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(requested))
        {
            var trimmed = requested.Trim();
            if (trimmed.Length > SysAiWorkflowRun.RunKeyMaxLength)
            {
                throw new AiCheckpointForkException(AiCheckpointForkException.RunKeyConflict,
                    $"runKey 长度不能超过 {SysAiWorkflowRun.RunKeyMaxLength}");
            }

            if (await runs.GetByRunKeyAsync(trimmed, ct).ConfigureAwait(false) is not null)
            {
                throw new AiCheckpointForkException(AiCheckpointForkException.RunKeyConflict,
                    $"runKey 已存在：{trimmed}");
            }

            return trimmed;
        }

        return Guid.NewGuid().ToString("N");
    }

    private static AiCanvasState BuildSeedCanvas(AiCanvasState source, SysAiWorkflowRun newRun,
        AiReplayForkRequest request)
    {
        var seed = source.Clone();
        seed.RunId = newRun.Id;
        seed.RunKey = newRun.RunKey;
        seed.Source = AiWorkflowRunSources.Automation;
        seed.SessionId = null;
        seed.PendingSuspend = null;
        seed.ErrorCode = null;

        if (request.Variables is { Count: > 0 })
        {
            foreach (var pair in request.Variables)
            {
                seed.SetVariable(StripPrefix(pair.Key), pair.Value.Clone());
            }
        }

        if (request.NodeOutputs is { Count: > 0 })
        {
            foreach (var pair in request.NodeOutputs)
            {
                seed.Outputs.TryGetValue(pair.Key, out var existing);
                var content = pair.Value?.Content ?? existing?.Content ?? string.Empty;
                seed.OverrideOutput(pair.Key, (existing ?? new AiNodeOutput(string.Empty)) with
                {
                    Content = content
                });
            }
        }

        return seed;
    }

    private static string StripPrefix(string key)
        => key.StartsWith(VariablePrefix, StringComparison.Ordinal)
            ? key[VariablePrefix.Length..]
            : key;

    private static AiCanvasState? TryRestore(string stateJson)
    {
        try
        {
            return AiCanvasState.Restore(stateJson);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException)
        {
            return null;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error,
            Message = "分叉运行后台执行异常（已兜底收口）：runId={RunId}")]
        public static partial void LogForkExecuteFailed(ILogger logger, Exception exception, long runId);
    }
}
