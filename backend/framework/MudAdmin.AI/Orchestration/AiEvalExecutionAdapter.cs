using System.Text.Json;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.AI.Orchestration;

/// <summary>
/// 评测执行适配器：AI 层实现 <see cref="IAiEvalExecutionPort"/>，按评测集绑定的历史发布版本
/// 复现被测快照——解析发布快照、装配节点端口、以策略模型键覆写模型，并驱动模块调度器完成一次离线执行。
/// <para>
/// 冻结语义：<see cref="AiEvalStrategy.FreezeTools"/> 为 true 时，工具结果按来源轨迹的
/// <c>node_finished</c> 正文注入；未命中的工具调用一律返回占位内容（跳过真实执行），绝不产生对外副作用。
/// </para>
/// <para>本类型不引用任何模块程序集：图 DSL、端口与运行入口全部经 Api.Contracts 契约交互。</para>
/// </summary>
internal sealed partial class AiEvalExecutionAdapter(
    IAiAgentRuntimeReader agentRuntimeReader,
    IAiModelRegistry modelRegistry,
    IAiNodeModelInvoker modelInvoker,
    IAiNodeAgentRunner agentRunner,
    IAiToolInvoker toolInvoker,
    IEnumerable<IKnowledgeRetriever> retrievers,
    IAiNodeQuotaPort quota,
    IAiNodeContentMaskPort mask,
    IExecutionEventStore events,
    IAiOrchestrationRunner runner,
    ICurrentUser currentUser,
    ILogger<AiEvalExecutionAdapter> logger) : IAiEvalExecutionPort
{
    /// <inheritdoc />
    public async Task<AiEvalExecutionResult> ExecuteAsync(long agentId, long agentVersionId,
        AiEvalCaseInput input, AiEvalStrategy strategy, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(strategy);
        if (string.IsNullOrWhiteSpace(strategy.ModelKey))
        {
            throw new ArgumentException("评测策略必须指定模型键", nameof(strategy));
        }

        var agent = await agentRuntimeReader.GetPublishedVersionAsync(agentVersionId, ct).ConfigureAwait(false)
            ?? throw new AiChatException(AiChatErrorCodes.AgentUnavailable,
                $"评测绑定的发布版本不存在或已被覆盖：agentVersionId={agentVersionId}");
        if (!string.Equals(AiOrchestrationModes.Normalize(agent.Config.OrchestrationMode),
                AiOrchestrationModes.Graph, StringComparison.Ordinal))
        {
            throw new AiChatException(AiChatErrorCodes.AgentUnavailable,
                "评测对象不是 graph 编排模式，无法按图执行");
        }

        var workflow = agent.Config.Workflow
            ?? throw new AiChatException(AiChatErrorCodes.AgentUnavailable,
                "评测对象的发布快照未冻结工作流，请重新发布后再发起评测");

        // 策略模型必须先可用（未启用/已删除直接失败，不留到节点内降级）
        var model = await modelRegistry.ResolveAsync(strategy.ModelKey, ct).ConfigureAwait(false);

        IReadOnlyDictionary<string, string>? frozenTools = null;
        if (strategy.FreezeTools && input.SourceRunId is > 0)
        {
            frozenTools = await BuildFrozenToolResultsAsync(workflow, input.SourceRunId.Value, ct)
                .ConfigureAwait(false);
        }

        var ports = AiReplayPorts.Wrap(
            AiNodePortsFactory.Build(workflow, modelInvoker, agentRunner, toolInvoker, retrievers, quota, mask),
            model.ModelKey,
            frozenTools,
            offlineTools: strategy.FreezeTools);
        var prepared = new AiOrchestrationPreparedRun(
            agent.AgentId,
            agent.AgentVersionId,
            Guid.NewGuid().ToString("N"),
            workflow,
            model.ModelKey,
            History: [],
            Attachments: null,
            agent.Config.Knowledge,
            ports,
            input.Query,
            currentUser.UserId ?? 0,
            currentUser.LoginUser?.Username,
            AiWorkflowRunSources.Automation,
            ToVariables(input.Variables));

        var request = new AiChatRequest(null, [new AiChatMessage("user", input.Query)]);
        try
        {
            var reply = await runner.TryDispatchAsync(request, prepared, ct).ConfigureAwait(false);
            if (reply is null || string.IsNullOrEmpty(reply.Content))
            {
                return new AiEvalExecutionResult("Failed", null, reply is null ? "NOT_DISPATCHED" : "EMPTY_OUTPUT",
                    reply?.InputTokens ?? 0, reply?.OutputTokens ?? 0);
            }

            return new AiEvalExecutionResult("Succeeded", reply.Content, null,
                reply.InputTokens, reply.OutputTokens);
        }
        catch (AiChatException exception) when (exception.ErrorCode == AiChatErrorCodes.WaitingUser)
        {
            // 离线评测不弹人工确认：HITL 挂起按执行失败收敛（写动作已被冻结/模拟，正常不应触发）
            Log.LogWaitingUserNotTerminal(logger, agentId);
            return new AiEvalExecutionResult("Failed", null, AiChatErrorCodes.WaitingUser, 0, 0);
        }
    }

    /// <summary>
    /// 由来源轨迹重建「工具节点 id → 输出正文」冻结表：只取 Tool 节点的 <c>node_finished</c>，
    /// 事件表不收录工具调用正文，禁止用摘要拼接。
    /// </summary>
    private async Task<IReadOnlyDictionary<string, string>> BuildFrozenToolResultsAsync(AiWorkflowDsl workflow,
        long sourceRunId, CancellationToken ct)
    {
        var toolNodeIds = workflow.Nodes
            .Where(static node => string.Equals(node.Type, AiNodeTypes.Tool, StringComparison.Ordinal))
            .Select(static node => node.NodeId)
            .ToHashSet(StringComparer.Ordinal);
        if (toolNodeIds.Count == 0)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        var timeline = await events.ListByRunAsync(sourceRunId, ct).ConfigureAwait(false);
        var results = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in timeline
                     .Where(static row => row.EventType == AiExecutionEventTypes.NodeFinished
                                          && !string.IsNullOrEmpty(row.NodeId))
                     .OrderBy(static row => row.Seq))
        {
            if (!toolNodeIds.Contains(row.NodeId!))
            {
                continue;
            }

            try
            {
                using var document = JsonDocument.Parse(row.PayloadJson);
                if (document.RootElement.TryGetProperty("content", out var contentElement)
                    && contentElement.ValueKind == JsonValueKind.String)
                {
                    results[row.NodeId!] = contentElement.GetString() ?? string.Empty;
                }
            }
            catch (JsonException)
            {
                // 单条脏载荷不影响其余冻结项；缺失的工具由 offlineTools 占位跳过
            }
        }

        return results;
    }

    /// <summary>评测输入变量 → 画布种子：空对象返回 null（交由 DSL 默认值注入）。</summary>
    private static Dictionary<string, JsonElement>? ToVariables(JsonElement variables)
    {
        if (variables.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var pairs = variables.EnumerateObject().ToArray();
        if (pairs.Length == 0)
        {
            return null;
        }

        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var pair in pairs)
        {
            result[pair.Name] = pair.Value.Clone();
        }

        return result;
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "评测用例触发挂起等待人工处理：runId 未产出终态 agentId={AgentId}")]
        public static partial void LogWaitingUserNotTerminal(ILogger logger, long agentId);
    }
}
