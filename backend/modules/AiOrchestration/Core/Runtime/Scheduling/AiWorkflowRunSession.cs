using System.Text.Json;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components.Nodes.Gates;
using MudAdmin.Modules.AiOrchestration.Dsl;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Scheduling;

/// <summary>
/// 一次图运行的调度状态机：就绪队列推进、fan_in 屏障、Condition 互斥选边、失败收敛与检查点写入。
/// 全部运行态事实都是本对象的实例字段（调度器本身为 Scoped，不得持有运行态），
/// 主循环只保留「取批 → 执行 → 收敛」三段，细则下沉到私有方法与 <see cref="AiBranchRouter"/>。
/// </summary>
internal sealed class AiWorkflowRunSession
{
    private readonly AiCompiledWorkflow _workflow;
    private readonly AiWorkflowRunRequest _request;
    private readonly AiWorkflowRunContext _run;
    private readonly AiCanvasState _canvas;
    private readonly AiOrchestrationOptions _options;
    private readonly TimeProvider _clock;
    private readonly CancellationToken _ct;
    private readonly HashSet<string>? _lazyStreamNodes;
    private readonly Dictionary<string, int> _cursorOf;
    private readonly HashSet<string> _completed;
    private readonly HashSet<string> _skipped;
    private readonly Dictionary<string, int> _remaining;
    private readonly PriorityQueue<AiCompiledNode, int> _ready;
    private readonly HashSet<string> _scheduled;
    private readonly DateTimeOffset _startedAt;
    private readonly AiWorkflowRunResume? _resume;
    private readonly string? _resumeTargetNodeId;
    private readonly IAiWorkflowRunStore _runStore;

    private AiNodeSuspend? _pendingSuspend;
    private long _lastCheckpointId;
    private bool _terminated;
    private string? _budgetStopCode;
    private bool _cancelled;

    /// <summary>来源为外部叫停（DB 已 Cancelled）：区别于客户端断连，需要写 run_cancelled 事件。</summary>
    private bool _runCancelled;

    public AiWorkflowRunSession(AiCompiledWorkflow workflow, AiWorkflowRunRequest request, AiNodePorts ports,
        AiOrchestrationOptions options, TimeProvider clock, AiWorkflowRunResume? resume, AiCanvasState? seedCanvas,
        IAiRunObserver? observer, IAiWorkflowRunStore runs, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(ports);

        _workflow = workflow;
        _request = request;
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _ct = ct;
        _runStore = runs ?? throw new ArgumentNullException(nameof(runs));
        _startedAt = clock.GetUtcNow();
        _resume = resume;

        _run = new AiWorkflowRunContext(request.RunId, request.RunKey, request.Source, request.AgentId,
            request.AgentVersionId, request.SessionId, request.UserId, request.UserName, request.Query,
            request.Attachments, request.History, request.KnowledgeConfig, ports, clock)
        {
            // 展示型观察者同时承担 SSE 增量转发；离线/自动运行 observer 为 null，不产生任何流式开销
            Observer = observer,
            StartedAt = _startedAt
        };

        // 延迟流式候选：顶层 Agent/LLM 节点，唯一直接下游均为 terminal Message。
        _lazyStreamNodes = AiWorkflowRunSupport.ResolveLazyStreamNodes(workflow, observer);

        // 续跑/回放种子：以传入画布为唯一事实来源（含变量/输出/用量/完成与跳过集合）；否则新建画布。
        _canvas = resume?.Canvas.Clone() ?? seedCanvas?.Clone() ?? new AiCanvasState
        {
            RunId = request.RunId,
            RunKey = request.RunKey,
            Source = request.Source,
            AgentId = request.AgentId,
            AgentVersionId = request.AgentVersionId,
            SessionId = request.SessionId,
        };

        _canvas.Query = request.Query;
        _canvas.UserId = request.UserId;
        _canvas.UserName = request.UserName;
        _canvas.Attachments = request.Attachments;
        _canvas.ErrorCode = null;

        // 续跑目标可能是宏内子节点（宏节点是检查点载体）：先取出挂起明细指向的真实节点，再清除待办。
        // 明细本身留在运行上下文：被挂起节点恢复执行时要按提案主键幂等确认，此时画布已无待办可查。
        _resumeTargetNodeId = _canvas.PendingSuspend?.NodeId;
        _run.ResumeSuspend = _canvas.PendingSuspend;
        _canvas.PendingSuspend = null;

        // DSL 变量声明的初始值只在开跑前注入（续跑/回放画布已含运行期终值，禁止回退覆盖）。
        if (resume is null && seedCanvas is null && workflow.Dsl.Variables is { Count: > 0 })
        {
            foreach (var pair in workflow.Dsl.Variables)
            {
                if (pair.Value.Value is { } value)
                {
                    _canvas.SetVariable(pair.Key, AiCanvasState.JsonElementParse(value.GetRawText()));
                }
            }
        }

        _cursorOf = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < workflow.Nodes.Count; index++)
        {
            _cursorOf[workflow.Nodes[index].NodeId] = index;
        }

        // 已完成 = 已有输出的节点 ∪ 检查点记录的完成集合；已跳过含失败节点自身与其被剪枝子树。
        _completed = new HashSet<string>(_canvas.CompletedNodes, StringComparer.Ordinal);
        foreach (var nodeId in _canvas.Outputs.Keys)
        {
            _completed.Add(nodeId);
        }

        _skipped = new HashSet<string>(_canvas.SkippedNodes, StringComparer.Ordinal);

        // 就绪计数只统计「未完成的入边」：续跑时被挂起节点的上游均已完成，计数归零后自然重跑一次。
        _remaining = new Dictionary<string, int>(StringComparer.Ordinal);
        _ready = new PriorityQueue<AiCompiledNode, int>();
        _scheduled = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in workflow.Nodes)
        {
            // 宏子节点（parentId 非空）只由宏作用域调度，绝不参与顶层就绪计数与调度。
            if (node.ParentId is not null)
            {
                continue;
            }

            if (_completed.Contains(node.NodeId) || _skipped.Contains(node.NodeId))
            {
                continue;
            }

            var count = 0;
            if (workflow.Incoming.TryGetValue(node.NodeId, out var incoming))
            {
                foreach (var edge in incoming)
                {
                    if (!_completed.Contains(edge.From))
                    {
                        count++;
                    }
                }
            }

            _remaining[node.NodeId] = count;
            if (count == 0)
            {
                EnqueueReady(node);
            }
        }
    }

    /// <summary>执行至收敛：返回最终画布与收敛状态。</summary>
    public async Task<AiWorkflowRunResult> RunAsync(IAiBranchRunner branches)
    {
        try
        {
            while (!_terminated && _pendingSuspend is null && !_cancelled && _ready.Count > 0)
            {
                // 节点批次边界检测外部叫停：DB 已被 CancelAiWorkflowRunCommand CAS 为 Cancelled 时
                // 立即停止推进（不执行本批节点），交由收尾按终态收敛。
                if (await DetectExternalCancellationAsync().ConfigureAwait(false))
                {
                    break;
                }

                if (AiWorkflowRunSupport.BudgetExceeded(_canvas, _request, _clock, _startedAt))
                {
                    _budgetStopCode = AiWorkflowRunSupport.BudgetStopCode(_canvas, _request, _clock, _startedAt);
                    break;
                }

                var outcomes = await RunBatchAsync(branches, DequeueBatch()).ConfigureAwait(false);
                foreach (var outcome in outcomes.OrderBy(static outcome => outcome.Cursor))
                {
                    if (_cancelled || _terminated || _pendingSuspend is not null)
                    {
                        break;
                    }

                    if (!await ApplyOutcomeAsync(branches, outcome).ConfigureAwait(false))
                    {
                        break;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (_ct.IsCancellationRequested)
        {
            // 消费端取消视为节点未完成：不写检查点、不收尾终态，运行保持 Running 交租约回收。
            _cancelled = true;
        }

        var duration = _clock.GetUtcNow() - _startedAt;
        var (status, errorCode) = AiWorkflowRunSupport.ResolveFinalStatus(
            _canvas, _pendingSuspend, _budgetStopCode, _cancelled);
        _canvas.ErrorCode = errorCode;

        if (errorCode is AiOrchestrationRunCodes.MaxNodesExceeded
            or AiOrchestrationRunCodes.TokenBudgetExceeded
            or AiOrchestrationRunCodes.WallClockExceeded
            or AiOrchestrationRunCodes.NoTerminalReached)
        {
            if (_run.Observer is not null)
            {
                await _run.Observer.FaultedAsync(errorCode,
                    errorCode == AiOrchestrationRunCodes.NoTerminalReached
                        ? "拓扑可达终态但调度未产出终态输出"
                        : $"运行因预算越限终止：{errorCode}", _ct).ConfigureAwait(false);
            }
        }

        // 外部叫停只在此处补写一次 run_cancelled（客户端断连不写，保持既有交租约回收语义）。
        if (_runCancelled && _run.Observer is not null)
        {
            await _run.Observer.RunCancelledAsync(AiOrchestrationRunCodes.ExecutionCancelled, _ct)
                .ConfigureAwait(false);
        }

        return new AiWorkflowRunResult(status, _canvas, _pendingSuspend, errorCode, duration, _lastCheckpointId);
    }

    /// <summary>
    /// 检测外部叫停：持久化状态已被 CAS 为 Cancelled 时置位取消来源并返回 true（停止推进）。
    /// 与客户端断连（<c>OperationCanceledException</c>）区分：后者只置 <see cref="_cancelled"/>，不写事件。
    /// </summary>
    private async Task<bool> DetectExternalCancellationAsync()
    {
        var persisted = await _runStore.GetAsync(_run.RunId, _ct).ConfigureAwait(false);
        if (persisted is not { Status: AiWorkflowRunStatuses.Cancelled })
        {
            return false;
        }

        _cancelled = true;
        _runCancelled = true;
        return true;
    }

    private List<BranchExecution> DequeueBatch()
    {
        var batch = new List<BranchExecution>();
        var width = Math.Max(1, _options.MaxConcurrentNodes);
        while (batch.Count < width && _ready.TryDequeue(out var next, out var priority))
        {
            _scheduled.Remove(next.NodeId);
            batch.Add(CreateExecution(next, priority));
        }

        return batch;
    }

    private BranchExecution CreateExecution(AiCompiledNode node, int cursor)
        => new(_workflow, _request, _run, _canvas, node, cursor,
            _lazyStreamNodes is not null && _lazyStreamNodes.Contains(node.NodeId),
            _run.Observer, _resume, _resumeTargetNodeId, _ct);

    private static async Task<List<InFlightOutcome>> RunBatchAsync(IAiBranchRunner branches,
        List<BranchExecution> batch)
    {
        if (batch.Count == 1)
        {
            return [await branches.RunAsync(batch[0]).ConfigureAwait(false)];
        }

        return (await Task.WhenAll(batch.Select(execution => branches.RunAsync(execution))).ConfigureAwait(false)).ToList();
    }

    /// <summary>收敛单条分支结果；返回 false 表示调度器已终止/挂起，调用方停止本轮后续收敛。</summary>
    private async Task<bool> ApplyOutcomeAsync(IAiBranchRunner branches, InFlightOutcome outcome)
    {
        if (outcome.Suspend is not null)
        {
            // 挂起：先受控合并本支变量/输出，再把挂起明细写进画布后落检查点，最后回调。
            AiWorkflowRunSupport.MergeBranch(_canvas, outcome.Canvas, includeVariables: true);
            _pendingSuspend = outcome.Suspend;
            // 挂起明细必须落进画布：检查点是续跑恢复待办的唯一来源，漏写将导致快照丢失
            _canvas.PendingSuspend = _pendingSuspend;
            _lastCheckpointId = await WriteCheckpointAsync(outcome.Node, outcome.Cursor).ConfigureAwait(false);
            if (_run.Observer is not null)
            {
                var suspendCheckpoint = new AiRunCheckpoint(_run.RunId, outcome.Node.NodeId, outcome.Cursor,
                    _canvas, _workflow.SemanticHash, _workflow.Dsl.SchemaVersion,
                    AiWorkflowDslCodec.CompilerVersion, _lastCheckpointId);
                await _run.Observer.SuspendedAsync(_pendingSuspend, suspendCheckpoint, _ct).ConfigureAwait(false);
            }

            return false;
        }

        if (outcome.FailureCode == AiOrchestrationRunCodes.LoopMaxIterations)
        {
            // Loop 截断：按「已完成节点」保留变量/输出，仅登记截断原因并收敛 NeedsAttention（不抛错）。
            AiWorkflowRunSupport.MergeBranch(_canvas, outcome.Canvas, includeVariables: true);
            if (outcome.Data is not null)
            {
                _canvas.SetOutput(outcome.Node.NodeId, AiWorkflowRunSupport.ToOutput(outcome.Data));
            }

            await ApplyFailureAsync(outcome, outcome.FailureCode, outcome.FailureMessage!, failFast: false)
                .ConfigureAwait(false);
            _completed.Add(outcome.Node.NodeId);
            return true;
        }

        if (outcome.FailureCode == AiOrchestrationRunCodes.WallClockExceeded)
        {
            _budgetStopCode = AiOrchestrationRunCodes.WallClockExceeded;
            _terminated = true;
            return false;
        }

        if (outcome.FailureCode is not null)
        {
            AiWorkflowRunSupport.MergeBranch(_canvas, outcome.Canvas, includeVariables: false);
            if (outcome.Data is not null)
            {
                _canvas.SetOutput(outcome.Node.NodeId, AiWorkflowRunSupport.ToOutput(outcome.Data));
            }

            await ApplyFailureAsync(outcome, outcome.FailureCode, outcome.FailureMessage!, outcome.FailFast)
                .ConfigureAwait(false);
            _completed.Add(outcome.Node.NodeId);
            return true;
        }

        AiWorkflowRunSupport.MergeBranch(_canvas, outcome.Canvas, includeVariables: true);
        _completed.Add(outcome.Node.NodeId);
        _canvas.SetOutput(outcome.Node.NodeId, AiWorkflowRunSupport.ToOutput(outcome.Data!));
        _canvas.MarkCompleted(outcome.Node.NodeId);
        _lastCheckpointId = await WriteCheckpointAsync(outcome.Node, outcome.Cursor).ConfigureAwait(false);

        if (outcome.Data is { Assignments: { Count: > 0 } assignments } && _run.Observer is not null)
        {
            await _run.Observer.VariablesAssignedAsync(outcome.Node, assignments, _ct).ConfigureAwait(false);
        }

        if (AiGateConditions.IsGate(outcome.Node.Type))
        {
            await ApplyGateAsync(outcome).ConfigureAwait(false);
            return true;
        }

        if (_workflow.Outgoing.TryGetValue(outcome.Node.NodeId, out var outgoing))
        {
            ResolvePositiveEdges(outgoing);
        }

        return true;
    }

    private void EnqueueReady(AiCompiledNode node)
    {
        if (node.ParentId is not null
            || _completed.Contains(node.NodeId) || _skipped.Contains(node.NodeId) || !_scheduled.Add(node.NodeId))
        {
            return;
        }

        _ready.Enqueue(node, _cursorOf[node.NodeId]);
    }

    private void ResolvePositiveEdges(IReadOnlyList<AiCompiledEdge> edges)
    {
        foreach (var edge in edges)
        {
            if (!_remaining.TryGetValue(edge.To, out var left))
            {
                continue;
            }

            left -= 1;
            _remaining[edge.To] = left;
            if (left != 0 || !_workflow.NodesById.TryGetValue(edge.To, out var target))
            {
                continue;
            }

            EnqueueReady(target);
        }
    }

    private void SkipSubtree(string nodeId)
    {
        if (_completed.Contains(nodeId) || !_skipped.Add(nodeId))
        {
            return;
        }

        _canvas.MarkSkipped(nodeId);
        if (!_workflow.Outgoing.TryGetValue(nodeId, out var edges))
        {
            return;
        }

        foreach (var edge in edges)
        {
            SkipSubtree(edge.To);
        }
    }

    private void ResolveNegative(AiCompiledNode node)
    {
        if (!_workflow.Outgoing.TryGetValue(node.NodeId, out var edges))
        {
            return;
        }

        foreach (var edge in edges)
        {
            SkipSubtree(edge.To);
        }
    }

    private async Task ApplyFailureAsync(InFlightOutcome outcome, string code, string message, bool failFast)
    {
        _canvas.AddFailedNode(new AiFailedNode(outcome.Node.NodeId, code, message));
        _canvas.MarkSkipped(outcome.Node.NodeId);
        _skipped.Add(outcome.Node.NodeId);
        if (_run.Observer is not null && !outcome.FailureNotified)
        {
            await _run.Observer.NodeFailedAsync(outcome.Node, code, message, failFast, _ct).ConfigureAwait(false);
        }

        if (failFast)
        {
            _terminated = true;
        }

        ResolveNegative(outcome.Node);
    }

    private async Task<long> WriteCheckpointAsync(AiCompiledNode node, int cursor)
    {
        if (_run.Observer is null)
        {
            return 0;
        }

        var checkpoint = new AiRunCheckpoint(_run.RunId, node.NodeId, cursor, _canvas, _workflow.SemanticHash,
            _workflow.Dsl.SchemaVersion, AiWorkflowDslCodec.CompilerVersion);
        return await _run.Observer.CheckpointWrittenAsync(checkpoint, _ct).ConfigureAwait(false);
    }

    private async Task ApplyGateAsync(InFlightOutcome outcome)
    {
        if (!_workflow.Outgoing.TryGetValue(outcome.Node.NodeId, out var outgoing))
        {
            return;
        }

        var route = AiBranchRouter.Resolve(outgoing, outcome.Node, outcome.Data?.NextNodeId);
        switch (route.Kind)
        {
            case AiGateRouteKind.Matched:
            case AiGateRouteKind.Default:
                if (_run.Observer is not null)
                {
                    await _run.Observer.BranchMatchedAsync(outcome.Node, route.Edge!.To, route.Edge.Condition, _ct)
                        .ConfigureAwait(false);
                }

                ResolvePositiveEdges([route.Edge!]);
                return;

            case AiGateRouteKind.MatchedMissing:
            {
                var matchedId = outcome.Data?.NextNodeId;
                var message = $"分支门指向不存在的后继节点：{matchedId}";
                _canvas.AddFailedNode(new AiFailedNode(outcome.Node.NodeId,
                    AiOrchestrationRunCodes.ConditionNoMatch, message));
                if (_run.Observer is not null)
                {
                    await _run.Observer.NodeFailedAsync(outcome.Node, AiOrchestrationRunCodes.ConditionNoMatch,
                        message, true, _ct).ConfigureAwait(false);
                }

                _terminated = true;
                return;
            }

            default:
                // 零命中策略：显式 failOnNoMatch=false 只剪枝不失败；true 或未声明按节点 failFast 判定。
                if (route.DeclaredFailOnNoMatch != false
                    && (route.DeclaredFailOnNoMatch == true || AiWorkflowRunSupport.FailFastOf(outcome.Node)))
                {
                    const string message = "分支门全部未命中且不允许默认放行";
                    _canvas.AddFailedNode(new AiFailedNode(outcome.Node.NodeId,
                        AiOrchestrationRunCodes.ConditionNoMatch, message));
                    if (_run.Observer is not null)
                    {
                        await _run.Observer.NodeFailedAsync(outcome.Node, AiOrchestrationRunCodes.ConditionNoMatch,
                            message, true, _ct).ConfigureAwait(false);
                    }

                    _terminated = true;
                }

                ResolveNegative(outcome.Node);
                return;
        }
    }
}
