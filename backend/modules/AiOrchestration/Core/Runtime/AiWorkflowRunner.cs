using System.Text.Json;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components.Nodes;
using MudAdmin.Modules.AiOrchestration.Components.Nodes.Gates;
using MudAdmin.Modules.AiOrchestration.Dsl;

namespace MudAdmin.Modules.AiOrchestration.Runtime;

/// <summary>节点/运行级执行异常：<see cref="Code"/> 为收敛错误码（如 QUOTA_EXCEEDED）。</summary>
public sealed class AiWorkflowExecutionException(string code, string message) : Exception(message)
{
    /// <summary>收敛错误码。</summary>
    public string Code { get; } = code ?? throw new ArgumentNullException(nameof(code));
}

/// <summary>
/// DAG 调度器：以编译产物为唯一输入，按入边计数推进就绪队列；
/// fan_in 屏障等待全部上游、Condition 互斥选边、失败按 failFast 终止或负向剪枝；
/// 支持单节点快路径与多分支 Clone+受控合并；全程通过 <see cref="IAiRunObserver"/> 异步暴露事件。
/// <para>
/// 检查点语义：每个节点「完整成功」（含副作用提交）后立即写检查点，快照携带
/// dsl_hash/schema/compiler 三元组；人工挂起前先落检查点再回调 <see cref="IAiRunObserver.SuspendedAsync"/>，
/// 由编排层据此把运行置为 WaitingForUser 并释放租约。续跑从检查点画布恢复，被挂起节点注入
/// 用户载荷重跑一次（<see cref="AiWorkflowRunResume"/>），其余已完成/已跳过节点不重复执行。
/// </para>
/// </summary>
public sealed partial class AiWorkflowRunner
{
    private readonly AiOrchestrationOptions _options;
    private readonly TimeProvider _clock;
    private readonly Dictionary<string, IAiNodeHandler> _handlers;

    /// <summary>创建调度器：处理器按节点类型建立索引，重复注册直接失败。</summary>
    public AiWorkflowRunner(IOptions<AiOrchestrationOptions> options, IEnumerable<IAiNodeHandler> handlers,
        TimeProvider clock)
    {
        _options = (options ?? throw new ArgumentNullException(nameof(options))).Value;
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _handlers = BuildHandlerMap(handlers);
    }

    /// <summary>
    /// 执行一次运行（全新、续跑或回放种子），返回最终画布与收敛状态。
    /// <paramref name="resume"/> 非空时必须与最近检查点的三元组和节点 id 匹配，校验由编排层完成；
    /// <paramref name="seedCanvas"/> 为回放/fork 注入的冻结画布：其中已完成节点不重复执行，
    /// 调度从其就绪边界继续。两者互斥，<paramref name="resume"/> 优先。
    /// </summary>
    public async Task<AiWorkflowRunResult> ExecuteAsync(
        AiCompiledWorkflow workflow,
        AiWorkflowRunRequest request,
        AiNodePorts ports,
        AiWorkflowRunResume? resume = null,
        AiCanvasState? seedCanvas = null,
        IAiRunObserver? observer = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(ports);

        if (resume is not null && !workflow.NodesById.ContainsKey(resume.NodeId))
        {
            throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.ResumeNodeMissing,
                $"续跑节点不存在于当前编译图：{resume.NodeId}");
        }

        var startedAt = _clock.GetUtcNow();
        var run = new AiWorkflowRunContext(request.RunId, request.RunKey, request.Source, request.AgentId,
            request.AgentVersionId, request.SessionId, request.UserId, request.UserName, request.Query,
            request.Attachments, request.History, request.KnowledgeConfig, ports, _clock)
        {
            // 展示型观察者同时承担 SSE 增量转发；离线/自动运行 observer 为 null，不产生任何流式开销
            Observer = observer
        };

        // 延迟流式候选：顶层 Agent/LLM 节点，唯一直接下游均为 terminal Message。
        // 含写工具的 Agent 不参与（流式端口不回放提案语义），宏内子节点与无出边节点不参与。
        var lazyStreamNodes = ResolveLazyStreamNodes(workflow, observer);

        // 续跑/回放种子：以传入画布为唯一事实来源（含变量/输出/用量/完成与跳过集合）；否则新建画布。
        var canvas = resume?.Canvas.Clone() ?? seedCanvas?.Clone() ?? new AiCanvasState
        {
            RunId = request.RunId,
            RunKey = request.RunKey,
            Source = request.Source,
            AgentId = request.AgentId,
            AgentVersionId = request.AgentVersionId,
            SessionId = request.SessionId,
        };

        canvas.Query = request.Query;
        canvas.UserId = request.UserId;
        canvas.UserName = request.UserName;
        canvas.Attachments = request.Attachments;
        canvas.ErrorCode = null;
        // 续跑目标可能是宏内子节点（宏节点是检查点载体）：先取出挂起明细指向的真实节点，再清除待办。
        // 明细本身留在运行上下文：被挂起节点恢复执行时要按提案主键幂等确认（FR-B.4），此时画布已无待办可查。
        var resumeTargetNodeId = canvas.PendingSuspend?.NodeId;
        run.ResumeSuspend = canvas.PendingSuspend;
        canvas.PendingSuspend = null;

        // DSL 变量声明的初始值只在开跑前注入（续跑/回放画布已含运行期终值，禁止回退覆盖）。
        if (resume is null && seedCanvas is null && workflow.Dsl.Variables is { Count: > 0 })
        {
            foreach (var pair in workflow.Dsl.Variables)
            {
                if (pair.Value.Value is { } value)
                {
                    canvas.SetVariable(pair.Key, AiCanvasState.JsonElementParse(value.GetRawText()));
                }
            }
        }

        var cursorOf = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < workflow.Nodes.Count; index++)
        {
            cursorOf[workflow.Nodes[index].NodeId] = index;
        }

        // 已完成 = 已有输出的节点 ∪ 检查点记录的完成集合；已跳过含失败节点自身与其被剪枝子树。
        var completed = new HashSet<string>(canvas.CompletedNodes, StringComparer.Ordinal);
        foreach (var nodeId in canvas.Outputs.Keys)
        {
            completed.Add(nodeId);
        }

        var skipped = new HashSet<string>(canvas.SkippedNodes, StringComparer.Ordinal);

        // 就绪计数只统计「未完成的入边」：续跑时被挂起节点的上游均已完成，计数归零后自然重跑一次。
        var remaining = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var node in workflow.Nodes)
        {
            // 宏子节点（parentId 非空）只由宏作用域调度，绝不参与顶层就绪计数与调度。
            if (node.ParentId is not null)
            {
                continue;
            }

            if (completed.Contains(node.NodeId) || skipped.Contains(node.NodeId))
            {
                continue;
            }

            var count = 0;
            if (workflow.Incoming.TryGetValue(node.NodeId, out var incoming))
            {
                foreach (var edge in incoming)
                {
                    if (!completed.Contains(edge.From))
                    {
                        count++;
                    }
                }
            }

            remaining[node.NodeId] = count;
        }

        var ready = new PriorityQueue<AiCompiledNode, int>();
        var scheduled = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in workflow.Nodes)
        {
            if (remaining.TryGetValue(node.NodeId, out var count) && count == 0)
            {
                EnqueueReady(node);
            }
        }

        AiNodeSuspend? pendingSuspend = null;
        long lastCheckpointId = 0;
        var terminated = false;
        var budgetStopCode = (string?)null;
        var cancelled = false;

        void EnqueueReady(AiCompiledNode node)
        {
            if (node.ParentId is not null
                || completed.Contains(node.NodeId) || skipped.Contains(node.NodeId) || !scheduled.Add(node.NodeId))
            {
                return;
            }

            ready.Enqueue(node, cursorOf[node.NodeId]);
        }

        void ResolvePositiveEdges(IReadOnlyList<AiCompiledEdge> edges)
        {
            foreach (var edge in edges)
            {
                if (!remaining.TryGetValue(edge.To, out var left))
                {
                    continue;
                }

                left -= 1;
                remaining[edge.To] = left;
                if (left != 0 || !workflow.NodesById.TryGetValue(edge.To, out var target))
                {
                    continue;
                }

                EnqueueReady(target);
            }
        }

        void SkipSubtree(string nodeId)
        {
            if (completed.Contains(nodeId) || !skipped.Add(nodeId))
            {
                return;
            }

            canvas.MarkSkipped(nodeId);
            if (!workflow.Outgoing.TryGetValue(nodeId, out var edges))
            {
                return;
            }

            foreach (var edge in edges)
            {
                SkipSubtree(edge.To);
            }
        }

        void ResolveNegative(AiCompiledNode node)
        {
            if (!workflow.Outgoing.TryGetValue(node.NodeId, out var edges))
            {
                return;
            }

            foreach (var edge in edges)
            {
                SkipSubtree(edge.To);
            }
        }

        async Task ApplyFailureAsync(InFlightOutcome outcome, string code, string message, bool failFast)
        {
            canvas.AddFailedNode(new AiFailedNode(outcome.Node.NodeId, code, message));
            canvas.MarkSkipped(outcome.Node.NodeId);
            skipped.Add(outcome.Node.NodeId);
            if (observer is not null)
            {
                await observer.NodeFailedAsync(outcome.Node, code, message, failFast, ct).ConfigureAwait(false);
            }

            if (failFast)
            {
                terminated = true;
            }

            ResolveNegative(outcome.Node);
        }

        async Task<long> WriteCheckpointAsync(AiCompiledNode node, int cursor)
        {
            if (observer is null)
            {
                return 0;
            }

            var checkpoint = new AiRunCheckpoint(run.RunId, node.NodeId, cursor, canvas, workflow.SemanticHash,
                workflow.Dsl.SchemaVersion, AiWorkflowDslCodec.CompilerVersion);
            return await observer.CheckpointWrittenAsync(checkpoint, ct).ConfigureAwait(false);
        }

        try
        {
            while (!terminated && pendingSuspend is null && !cancelled && ready.Count > 0)
            {
                if (canvas.UsedNodes >= Math.Max(1, request.BudgetNodes))
                {
                    budgetStopCode = AiOrchestrationRunCodes.MaxNodesExceeded;
                    break;
                }

                if (request.BudgetTokens > 0
                    && canvas.InputTokens + canvas.OutputTokens >= request.BudgetTokens)
                {
                    budgetStopCode = AiOrchestrationRunCodes.TokenBudgetExceeded;
                    break;
                }

                if (request.BudgetWallClockSeconds > 0
                    && _clock.GetUtcNow() - startedAt >= TimeSpan.FromSeconds(request.BudgetWallClockSeconds))
                {
                    // 尽力而为：只在批次收敛后越限，不强制中断在途模型调用（部分用量按已观测结算）
                    budgetStopCode = AiOrchestrationRunCodes.WallClockExceeded;
                    break;
                }

                var batch = new List<(AiCompiledNode Node, int Cursor)>();
                var width = Math.Max(1, _options.MaxConcurrentNodes);
                while (batch.Count < width && ready.TryDequeue(out var next, out var priority))
                {
                    scheduled.Remove(next.NodeId);
                    batch.Add((next, priority));
                }

                var outcomes = batch.Count == 1
                    ? [await RunBranchAsync(workflow, batch[0].Node, batch[0].Cursor, canvas, request, run,
                        resume, resumeTargetNodeId, observer, lazyStreamNodes, ct)]
                    : await RunBranchesAsync(workflow, batch, canvas, request, run, resume,
                        resumeTargetNodeId, observer, lazyStreamNodes, ct);

                foreach (var outcome in outcomes.OrderBy(static outcome => outcome.Cursor))
                {
                    if (cancelled || terminated || pendingSuspend is not null)
                    {
                        break;
                    }

                    if (outcome.Suspend is not null)
                    {
                        // 挂起：先受控合并本支变量/输出，再把挂起明细写进画布后落检查点，最后回调。
                        MergeBranch(canvas, outcome.Canvas, includeVariables: true);
                        pendingSuspend = outcome.Suspend;
                        // 挂起明细必须落进画布：检查点是续跑恢复待办的唯一来源，漏写将导致快照丢失
                        canvas.PendingSuspend = pendingSuspend;
                        lastCheckpointId = await WriteCheckpointAsync(outcome.Node, outcome.Cursor);
                        if (observer is not null)
                        {
                            var suspendCheckpoint = new AiRunCheckpoint(run.RunId, outcome.Node.NodeId,
                                outcome.Cursor, canvas, workflow.SemanticHash, workflow.Dsl.SchemaVersion,
                                AiWorkflowDslCodec.CompilerVersion, lastCheckpointId);
                            await observer.SuspendedAsync(pendingSuspend, suspendCheckpoint, ct).ConfigureAwait(false);
                        }

                        continue;
                    }

                    if (outcome.FailureCode == AiOrchestrationRunCodes.LoopMaxIterations)
                    {
                        // Loop 截断：按「已完成节点」保留变量/输出，仅登记截断原因并收敛 NeedsAttention（不抛错）。
                        MergeBranch(canvas, outcome.Canvas, includeVariables: true);
                        if (outcome.Data is not null)
                        {
                            canvas.SetOutput(outcome.Node.NodeId, ToOutput(outcome.Data));
                        }

                        await ApplyFailureAsync(outcome, outcome.FailureCode, outcome.FailureMessage!, failFast: false);
                        completed.Add(outcome.Node.NodeId);
                        continue;
                    }

                    if (outcome.FailureCode is not null)
                    {
                        MergeBranch(canvas, outcome.Canvas, includeVariables: false);
                        if (outcome.Data is not null)
                        {
                            canvas.SetOutput(outcome.Node.NodeId, ToOutput(outcome.Data));
                        }

                        await ApplyFailureAsync(outcome, outcome.FailureCode, outcome.FailureMessage!, outcome.FailFast);
                        completed.Add(outcome.Node.NodeId);
                        continue;
                    }

                    MergeBranch(canvas, outcome.Canvas, includeVariables: true);
                    completed.Add(outcome.Node.NodeId);
                    canvas.SetOutput(outcome.Node.NodeId, ToOutput(outcome.Data!));
                    canvas.MarkCompleted(outcome.Node.NodeId);
                    lastCheckpointId = await WriteCheckpointAsync(outcome.Node, outcome.Cursor);

                    if (outcome.Data is { Assignments: { Count: > 0 } assignments } && observer is not null)
                    {
                        await observer.VariablesAssignedAsync(outcome.Node, assignments, ct).ConfigureAwait(false);
                    }

                    if (AiGateConditions.IsGate(outcome.Node.Type))
                    {
                        await ApplyGateAsync(outcome);
                        continue;
                    }

                    if (workflow.Outgoing.TryGetValue(outcome.Node.NodeId, out var outgoing))
                    {
                        ResolvePositiveEdges(outgoing);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 消费端取消视为节点未完成：不写检查点、不收尾终态，运行保持 Running 交租约回收。
            cancelled = true;
        }

        var duration = _clock.GetUtcNow() - startedAt;
        var (status, errorCode) = ResolveFinalStatus(canvas, pendingSuspend, budgetStopCode, cancelled);
        canvas.ErrorCode = errorCode;

        if (errorCode is AiOrchestrationRunCodes.MaxNodesExceeded
            or AiOrchestrationRunCodes.TokenBudgetExceeded
            or AiOrchestrationRunCodes.WallClockExceeded
            or AiOrchestrationRunCodes.NoTerminalReached)
        {
            if (observer is not null)
            {
                await observer.FaultedAsync(errorCode,
                    errorCode == AiOrchestrationRunCodes.NoTerminalReached
                        ? "拓扑可达终态但调度未产出终态输出"
                        : $"运行因预算越限终止：{errorCode}", ct).ConfigureAwait(false);
            }
        }

        return new AiWorkflowRunResult(status, canvas, pendingSuspend, errorCode, duration, lastCheckpointId);

        async Task ApplyGateAsync(InFlightOutcome outcome)
        {
            if (!workflow.Outgoing.TryGetValue(outcome.Node.NodeId, out var outgoing))
            {
                return;
            }

            var matchedId = outcome.Data?.NextNodeId;
            if (!string.IsNullOrEmpty(matchedId))
            {
                var matched = FindEdge(outgoing, matchedId);
                if (matched is null)
                {
                    var message = $"分支门指向不存在的后继节点：{matchedId}";
                    canvas.AddFailedNode(new AiFailedNode(outcome.Node.NodeId,
                        AiOrchestrationRunCodes.ConditionNoMatch, message));
                    if (observer is not null)
                    {
                        await observer.NodeFailedAsync(outcome.Node, AiOrchestrationRunCodes.ConditionNoMatch,
                            message, true, ct).ConfigureAwait(false);
                    }

                    terminated = true;
                    return;
                }

                if (observer is not null)
                {
                    await observer.BranchMatchedAsync(outcome.Node, matched.To, matched.Condition, ct)
                        .ConfigureAwait(false);
                }

                ResolvePositiveEdges([matched]);
                return;
            }

            var defaultEdge = FindDefaultEdge(outgoing);
            if (defaultEdge is not null)
            {
                if (observer is not null)
                {
                    await observer.BranchMatchedAsync(outcome.Node, defaultEdge.To, null, ct).ConfigureAwait(false);
                }

                ResolvePositiveEdges([defaultEdge]);
                return;
            }

            // 零命中策略：显式 failOnNoMatch=false 只剪枝不失败；true 或未声明按节点 failFast 判定。
            var failOnNoMatch = AiNodeParams.BoolParam(outcome.Node, "failOnNoMatch");
            if (failOnNoMatch == false)
            {
                ResolveNegative(outcome.Node);
                return;
            }

            if (failOnNoMatch == true || FailFastOf(outcome.Node))
            {
                var message = "分支门全部未命中且不允许默认放行";
                canvas.AddFailedNode(new AiFailedNode(outcome.Node.NodeId,
                    AiOrchestrationRunCodes.ConditionNoMatch, message));
                if (observer is not null)
                {
                    await observer.NodeFailedAsync(outcome.Node, AiOrchestrationRunCodes.ConditionNoMatch,
                        message, true, ct).ConfigureAwait(false);
                }

                terminated = true;
                ResolveNegative(outcome.Node);
            }
            else
            {
                ResolveNegative(outcome.Node);
            }
        }
    }

    private async Task<InFlightOutcome> RunBranchAsync(
        AiCompiledWorkflow workflow,
        AiCompiledNode node,
        int cursor,
        AiCanvasState main,
        AiWorkflowRunRequest request,
        AiWorkflowRunContext run,
        AiWorkflowRunResume? resume,
        string? resumeTargetNodeId,
        IAiRunObserver? observer,
        HashSet<string>? lazyStreamNodes,
        CancellationToken ct,
        bool? suppressFailFast = null)
    {
        if (observer is not null)
        {
            await observer.NodeStartedAsync(node, ct).ConfigureAwait(false);
        }

        var branch = main.Clone();

        // 宏不进处理器表：由调度器直接执行子图（Loop/Parallel 提供迭代与并发语义）。
        if (AiMacroSupport.IsMacro(node.Type))
        {
            return await RunMacroAsync(workflow, node, cursor, branch, request, run,
                resume, resumeTargetNodeId, observer, ct).ConfigureAwait(false);
        }

        if (!_handlers.TryGetValue(node.Type, out var handler))
        {
            const string message = "未注册的节点处理器";
            if (observer is not null)
            {
                await observer.NodeFailedAsync(node, AiOrchestrationRunCodes.NodeHandlerMissing, message, true, ct)
                    .ConfigureAwait(false);
            }

            return new InFlightOutcome(node, branch, cursor, null,
                AiOrchestrationRunCodes.NodeHandlerMissing, message, FailFast: true, null);
        }

        var incoming = workflow.Incoming.TryGetValue(node.NodeId, out var inc) ? inc : [];
        var outgoing = workflow.Outgoing.TryGetValue(node.NodeId, out var outg) ? outg : [];

        // 续跑载荷只注入被挂起节点本身；其余节点即使同批调度也不得读到该载荷。
        JsonElement? resumePayload = resume is not null && resume.NodeId == node.NodeId ? resume.Payload : null;
        var context = new AiNodeExecutionContext(node, branch, run, incoming, outgoing, resumePayload,
            allowStreaming: lazyStreamNodes is not null && lazyStreamNodes.Contains(node.NodeId), workflow);

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (_options.NodeTimeoutSeconds > 0)
        {
            timeoutSource.CancelAfter(TimeSpan.FromSeconds(_options.NodeTimeoutSeconds));
        }

        try
        {
            var data = await handler.ExecuteAsync(context, timeoutSource.Token).ConfigureAwait(false);
            if (data.BudgetExceeded)
            {
                const string message = "模型预算已越限";
                if (observer is not null)
                {
                    await observer.NodeFailedAsync(node, AiChatErrorCodes.QuotaExceeded, message, true, ct)
                        .ConfigureAwait(false);
                }

                return new InFlightOutcome(node, branch, cursor, data,
                    AiChatErrorCodes.QuotaExceeded, message, FailFast: true, null);
            }

            if (observer is not null)
            {
                await observer.NodeFinishedAsync(node, data, cursor, ct).ConfigureAwait(false);
            }

            return new InFlightOutcome(node, branch, cursor, data, null, null,
                FailFast: true, data.Suspend);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            var message = $"节点执行超时（{_options.NodeTimeoutSeconds} 秒）";
            if (observer is not null)
            {
                await observer.NodeFailedAsync(node, AiOrchestrationRunCodes.NodeTimeout, message, FailFastOf(node), ct)
                    .ConfigureAwait(false);
            }

            return new InFlightOutcome(node, branch, cursor, null,
                AiOrchestrationRunCodes.NodeTimeout, message, FailFastOf(node) && suppressFailFast != true, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 外部取消（消费端断开）：原样上抛，由编排层按「取消不写终态」收口，不得转成节点失败
            throw;
        }
        catch (AiWorkflowExecutionException exception)
        {
            var failFast = (IsAttention(exception.Code) || FailFastOf(node)) && suppressFailFast != true;
            if (observer is not null)
            {
                await observer.NodeFailedAsync(node, exception.Code, exception.Message, failFast, ct)
                    .ConfigureAwait(false);
            }

            return new InFlightOutcome(node, branch, cursor, null,
                exception.Code, exception.Message, failFast, null);
        }
        catch (Exception exception)
        {
            if (observer is not null)
            {
                await observer.NodeFailedAsync(node, AiOrchestrationRunCodes.NodeFailed, exception.Message,
                    FailFastOf(node) && suppressFailFast != true, ct).ConfigureAwait(false);
            }

            return new InFlightOutcome(node, branch, cursor, null,
                AiOrchestrationRunCodes.NodeFailed, exception.Message, FailFastOf(node) && suppressFailFast != true,
                null);
        }
    }

    private async Task<List<InFlightOutcome>> RunBranchesAsync(
        AiCompiledWorkflow workflow,
        List<(AiCompiledNode Node, int Cursor)> batch,
        AiCanvasState main,
        AiWorkflowRunRequest request,
        AiWorkflowRunContext run,
        AiWorkflowRunResume? resume,
        string? resumeTargetNodeId,
        IAiRunObserver? observer,
        HashSet<string>? lazyStreamNodes,
        CancellationToken ct)
    {
        var tasks = batch.Select(item =>
            RunBranchAsync(workflow, item.Node, item.Cursor, main, request, run, resume,
                resumeTargetNodeId, observer, lazyStreamNodes, ct));
        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        return results.ToList();
    }

    private static void MergeBranch(AiCanvasState target, AiCanvasState branch, bool includeVariables)
    {
        // token/UsedNodes 只按输出对落账：处理器不直接写分支画布，唯一写入方是调度器（顶层节点与宏内子节点），
        // 因此分支计数器的增量必然伴随本支新增输出；再叠加增量口径会重复累计（顶层合并宏结果时尤甚）。
        foreach (var pair in branch.Outputs)
        {
            // 分支画布是主画布的克隆：继承项与主画布同一引用，只合并本支新增/变更的输出，
            // 否则 SetOutput 会对同一节点重复累计 UsedNodes（fan_out 合并时会放大）。
            if (target.Outputs.TryGetValue(pair.Key, out var existing) && ReferenceEquals(existing, pair.Value))
            {
                continue;
            }

            target.SetOutput(pair.Key, pair.Value);
        }

        if (includeVariables)
        {
            // branch.Variables 的键已是内部存储键（含命名空间前缀），直接落库式拷贝，禁止再次加前缀。
            foreach (var pair in branch.Variables)
            {
                target.AssignStoredVariable(pair.Key, pair.Value);
            }
        }

        // 宏进度写在分支画布上（宏以独立克隆运行），挂起合并时必须带回主画布：
        // 否则检查点丢失迭代索引/已完成项，续跑会整图重跑并重复副作用（FR-B.2）。
        foreach (var pair in branch.MacroProgress)
        {
            target.SetMacroProgress(pair.Key, AiCanvasState.JsonElementParse(pair.Value.GetRawText()));
        }

        foreach (var failed in branch.FailedNodes)
        {
            target.AddFailedNode(failed);
        }

        if (branch.FinalOutput is not null && target.FinalOutput is null)
        {
            target.FinalOutput = branch.FinalOutput;
        }
    }

    private static (string Status, string? ErrorCode) ResolveFinalStatus(
        AiCanvasState canvas,
        AiNodeSuspend? suspend,
        string? budgetStopCode,
        bool cancelled)
    {
        if (cancelled)
        {
            return (AiWorkflowRunStatuses.Cancelled, AiOrchestrationRunCodes.ExecutionCancelled);
        }

        if (suspend is not null)
        {
            return (AiWorkflowRunStatuses.WaitingForUser, null);
        }

        if (budgetStopCode is not null)
        {
            return (AiWorkflowRunStatuses.NeedsAttention, budgetStopCode);
        }

        if (canvas.FailedNodes.Count > 0)
        {
            var first = canvas.FailedNodes[0];
            return IsAttention(first.Code)
                ? (AiWorkflowRunStatuses.NeedsAttention, first.Code)
                : (AiWorkflowRunStatuses.Failed, first.Code);
        }

        if (canvas.FinalOutput is not null)
        {
            return (AiWorkflowRunStatuses.Succeeded, null);
        }

        return (AiWorkflowRunStatuses.Failed, AiOrchestrationRunCodes.NoTerminalReached);
    }

    internal static bool IsAttention(string code) => AiOrchestrationRunCodes.AttentionCodes.Contains(code);

    private static AiNodeOutput ToOutput(AiNodeExecutionData data)
        => new(data.Content, data.ModelKey, data.InputTokens, data.OutputTokens, data.Citations,
            data.PendingAction, data.ToolCalls, data.Terminal);

    private static AiCompiledEdge? FindEdge(IReadOnlyList<AiCompiledEdge> edges, string to)
    {
        foreach (var edge in edges)
        {
            if (string.Equals(edge.To, to, StringComparison.Ordinal))
            {
                return edge;
            }
        }

        return null;
    }

    private static AiCompiledEdge? FindDefaultEdge(IReadOnlyList<AiCompiledEdge> edges)
    {
        foreach (var edge in edges)
        {
            if (string.IsNullOrEmpty(edge.Condition))
            {
                return edge;
            }
        }

        return null;
    }

    /// <summary>
    /// 延迟流式候选节点：顶层 Agent/LLM，唯一直接下游均为 terminal Message；
    /// 含写工具的 Agent 排除（流式端口不携带提案语义，避免绕过挂起/审计），结构化输出 LLM 排除
    /// （契约要求收束后解析校验）。仅当存在展示型观察者（SSE）时才启用；离线评测/自动运行为 null。
    /// </summary>
    private static HashSet<string>? ResolveLazyStreamNodes(AiCompiledWorkflow workflow, IAiRunObserver? observer)
    {
        if (observer is not { AcceptsStreaming: true })
        {
            return null;
        }

        var lazy = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in workflow.Nodes)
        {
            if (node.ParentId is not null
                || (node.Type != AiNodeTypes.Agent && node.Type != AiNodeTypes.Llm))
            {
                continue;
            }

            if (node.Type == AiNodeTypes.Agent
                && AiNodeParams.BoolParam(node, "allowWriteTools") == true)
            {
                continue;
            }

            if (node.Type == AiNodeTypes.Llm
                && !string.IsNullOrWhiteSpace(AiNodeParams.ObjectJsonParam(node, "structuredOutput")))
            {
                continue;
            }

            if (!workflow.Outgoing.TryGetValue(node.NodeId, out var outgoing) || outgoing.Count == 0)
            {
                continue;
            }

            var onlyTerminalMessage = true;
            foreach (var edge in outgoing)
            {
                if (!workflow.NodesById.TryGetValue(edge.To, out var target)
                    || target.Type != AiNodeTypes.Message
                    || AiNodeParams.BoolParam(target, "terminal") != true)
                {
                    onlyTerminalMessage = false;
                    break;
                }
            }

            if (onlyTerminalMessage)
            {
                lazy.Add(node.NodeId);
            }
        }

        return lazy.Count > 0 ? lazy : null;
    }

    private static Dictionary<string, IAiNodeHandler> BuildHandlerMap(IEnumerable<IAiNodeHandler> handlers)
    {
        ArgumentNullException.ThrowIfNull(handlers);
        var map = new Dictionary<string, IAiNodeHandler>(StringComparer.Ordinal);
        foreach (var handler in handlers)
        {
            if (!map.TryAdd(handler.NodeType, handler))
            {
                throw new InvalidOperationException($"节点类型重复注册处理器：{handler.NodeType}");
            }
        }

        return map;
    }

    private readonly record struct InFlightOutcome(
        AiCompiledNode Node,
        AiCanvasState Canvas,
        int Cursor,
        AiNodeExecutionData? Data,
        string? FailureCode,
        string? FailureMessage,
        bool FailFast,
        AiNodeSuspend? Suspend);
}
