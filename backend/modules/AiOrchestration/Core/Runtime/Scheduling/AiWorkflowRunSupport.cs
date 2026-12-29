using System.Text.Json;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components.Nodes;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Scheduling;

/// <summary>
/// 调度层共享支撑：画布合并、终态收敛、分支门取边、failFast 口径、预算判定与墙钟余量。
/// 这些语义原先散落在调度器的多个方法/局部函数里（含宏内第二份预算实现），此处收敛为唯一实现点。
/// </summary>
internal static class AiWorkflowRunSupport
{
    /// <summary>把分支画布受控合并回主画布；token/UsedNodes 只按输出对落账，不做增量累计。</summary>
    public static void MergeBranch(AiCanvasState target, AiCanvasState branch, bool includeVariables)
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
        // 否则检查点丢失迭代索引/已完成项，续跑会整图重跑并重复副作用。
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

    /// <summary>由画布事实与运行收口标记推导终态状态与错误码。</summary>
    public static (string Status, string? ErrorCode) ResolveFinalStatus(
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

    /// <summary>是否为「保留已完成输出、收敛 NeedsAttention」的预算类错误码。</summary>
    public static bool IsAttention(string code) => AiOrchestrationRunCodes.AttentionCodes.Contains(code);

    /// <summary>节点执行数据 → 画布输出。</summary>
    public static AiNodeOutput ToOutput(AiNodeExecutionData data)
        => new(data.Content, data.ModelKey, data.InputTokens, data.OutputTokens, data.Citations,
            data.PendingAction, data.ToolCalls, data.Terminal);

    public static AiCompiledEdge? FindEdge(IReadOnlyList<AiCompiledEdge> edges, string to)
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

    /// <summary>默认边：无条件（condition 为空）的首条出边。</summary>
    public static AiCompiledEdge? FindDefaultEdge(IReadOnlyList<AiCompiledEdge> edges)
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

    /// <summary>节点 failFast 缺省策略：未显式声明 false 即视为快速失败。</summary>
    public static bool FailFastOf(AiCompiledNode node)
        => node.Params is not { ValueKind: JsonValueKind.Object } value
           || !value.TryGetProperty("failFast", out var property)
           || property.ValueKind != JsonValueKind.False;

    /// <summary>
    /// 延迟流式候选节点：顶层 Agent/LLM，唯一直接下游均为 terminal Message；
    /// 含写工具的 Agent 排除（流式端口不携带提案语义，避免绕过挂起/审计），结构化输出 LLM 排除
    /// （契约要求收束后解析校验）。仅当存在展示型观察者（SSE）时才启用；离线评测/自动运行为 null。
    /// </summary>
    public static HashSet<string>? ResolveLazyStreamNodes(AiCompiledWorkflow workflow, IAiRunObserver? observer)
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

    /// <summary>运行级预算是否越限（节点数 / token / 墙钟，判序与错误码收敛口径一致）。</summary>
    public static bool BudgetExceeded(AiCanvasState canvas, AiWorkflowRunRequest request,
        TimeProvider clock, DateTimeOffset startedAt)
        => canvas.UsedNodes >= Math.Max(1, request.BudgetNodes)
           || (request.BudgetTokens > 0 && canvas.InputTokens + canvas.OutputTokens >= request.BudgetTokens)
           || (request.BudgetWallClockSeconds > 0
               && clock.GetUtcNow() - startedAt >= TimeSpan.FromSeconds(request.BudgetWallClockSeconds));

    /// <summary>越限错误码：调用方须先经 <see cref="BudgetExceeded"/> 判定命中。</summary>
    public static string BudgetStopCode(AiCanvasState canvas, AiWorkflowRunRequest request,
        TimeProvider clock, DateTimeOffset startedAt)
    {
        if (canvas.UsedNodes >= Math.Max(1, request.BudgetNodes))
        {
            return AiOrchestrationRunCodes.MaxNodesExceeded;
        }

        if (request.BudgetTokens > 0 && canvas.InputTokens + canvas.OutputTokens >= request.BudgetTokens)
        {
            return AiOrchestrationRunCodes.TokenBudgetExceeded;
        }

        return AiOrchestrationRunCodes.WallClockExceeded;
    }

    /// <summary>整场墙钟剩余秒数；未配置墙钟预算时为 null。</summary>
    public static double? RemainingWallClockSeconds(AiWorkflowRunRequest request, AiWorkflowRunContext run,
        TimeProvider clock)
    {
        if (request.BudgetWallClockSeconds <= 0)
        {
            return null;
        }

        var elapsed = (clock.GetUtcNow() - run.StartedAt).TotalSeconds;
        return request.BudgetWallClockSeconds - elapsed;
    }

    public static double RemainingWallClockMilliseconds(AiWorkflowRunRequest request, AiWorkflowRunContext run,
        TimeProvider clock)
        => (RemainingWallClockSeconds(request, run, clock) ?? double.MaxValue) * 1000d;

    /// <summary>墙钟耗尽的节点级收敛结果（FailFast=true，由上层终止整场运行）。</summary>
    public static InFlightOutcome WallClockOutcome(AiCompiledNode node, AiCanvasState branch, int cursor,
        AiWorkflowRunRequest request)
        => new(node, branch, cursor, null, AiOrchestrationRunCodes.WallClockExceeded,
            $"运行墙钟预算已耗尽（{request.BudgetWallClockSeconds} 秒），节点 {node.NodeId} 终止",
            FailFast: true, Suspend: null);

    public static JsonElement JsonNull()
    {
        using var document = JsonDocument.Parse("null");
        return document.RootElement.Clone();
    }

    public static JsonElement NumberElement(int value)
        => JsonSerializer.SerializeToElement(value, JsonDefaults.Web);
}
