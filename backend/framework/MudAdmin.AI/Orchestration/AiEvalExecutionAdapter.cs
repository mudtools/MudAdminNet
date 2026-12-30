using System.Text.Json;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.AI.Ports;

namespace MudAdmin.AI.Orchestration;

/// <summary>
/// 评测执行适配器：AI 层实现 <see cref="IAiEvalExecutionPort"/>，按评测集绑定的历史发布版本
/// 复现被测快照——解析发布快照、装配节点端口、以策略模型键覆写模型，并驱动模块调度器完成一次离线执行。
/// <para>
/// live 模式透传真实端口并覆写模型键；recorded 模式只按来源运行的 replay 事件载荷构造内存索引，
/// 经 <see cref="AiReplayPorts.WrapRecorded"/> 回放 Model/Agent/Tool 端口，真实端口传抛异常哨兵确保 0 触达，
/// 缺记录或记录已截断一律收敛为 REPLAY_RECORD_MISSING，绝不回落 live。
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
    ILogger<AiEvalExecutionAdapter> logger,
    IAiCitationBinder? citationBinder = null) : IAiEvalExecutionPort
{
    private const string ReplayMissingCode = AiReplayRecordMissingException.ErrorCodeValue;
    private const string ReplayOutputMismatchCode = "REPLAY_OUTPUT_MISMATCH";

    /// <inheritdoc />
    public async Task<AiEvalExecutionResult> ExecuteAsync(long agentId, long agentVersionId,
        AiEvalCaseInput input, AiEvalStrategy strategy, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(strategy);
        if (!AiEvalReplayModes.IsValid(strategy.ReplayMode))
        {
            return new AiEvalExecutionResult("Failed", null, "INVALID_REPLAY_MODE", 0, 0);
        }

        if (string.IsNullOrWhiteSpace(strategy.ModelKey))
        {
            throw new ArgumentException("评测策略必须指定模型键", nameof(strategy));
        }

        var recorded = string.Equals(strategy.ReplayMode, AiEvalReplayModes.Recorded, StringComparison.Ordinal);
        if (recorded && input.SourceRunId is not > 0)
        {
            return new AiEvalExecutionResult("Failed", null, ReplayMissingCode, 0, 0);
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

        var basePorts = AiNodePortsFactory.Build(workflow, modelInvoker, agentRunner, toolInvoker,
            retrievers, quota, mask, citationBinder);
        AiNodePorts ports;
        IReadOnlyList<AiExecutionEventRow> timeline = [];
        if (recorded)
        {
            timeline = await events.ListByRunAsync(input.SourceRunId!.Value, ct).ConfigureAwait(false);
            var records = BuildRecordedCalls(timeline);
            // 检索端口按契约透传（FR-15.6：与 Mask/CitationBinder/Quota 同属非外部副作用端口）
            var replayBase = new AiNodePorts(new UnreachableModelInvoker(), new UnreachableAgentRunner(),
                new UnreachableToolInvoker(), basePorts.Retrieval, new NoopReplayQuotaPort(),
                basePorts.Mask, basePorts.CitationBinder);
            ports = AiReplayPorts.WrapRecorded(replayBase, records);
        }
        else
        {
            ports = AiReplayPorts.WrapLive(basePorts, model.ModelKey);
        }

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

            if (recorded)
            {
                // FR-3.4：录制回放终答必须与源运行终答归一化一致，否则用例失败并记录 diff；
                // 终答提取复用 Contracts 纯函数（与轨迹建 case 共用同一口径）。
                var expected = AiReplayOutput.NormalizeForComparison(
                    AiReplayOutput.ExtractTerminalContent(timeline));
                var actual = AiReplayOutput.NormalizeForComparison(reply.Content);
                if (!string.Equals(actual, expected, StringComparison.Ordinal))
                {
                    Log.LogReplayOutputMismatch(logger, agentId, ForLog(expected), ForLog(actual));
                    return new AiEvalExecutionResult("Failed", reply.Content, ReplayOutputMismatchCode,
                        reply.InputTokens, reply.OutputTokens);
                }
            }

            return new AiEvalExecutionResult("Succeeded", reply.Content, null,
                reply.InputTokens, reply.OutputTokens);
        }
        catch (AiReplayRecordMissingException exception)
        {
            Log.LogReplayRecordMissing(logger, agentId, exception.Message);
            return new AiEvalExecutionResult("Failed", null, ReplayMissingCode, 0, 0);
        }
        catch (AiChatException exception) when (exception.ErrorCode == ReplayMissingCode)
        {
            Log.LogReplayRecordMissing(logger, agentId, exception.Message);
            return new AiEvalExecutionResult("Failed", null, ReplayMissingCode, 0, 0);
        }
        catch (AiChatException exception) when (exception.ErrorCode == AiChatErrorCodes.WaitingUser)
        {
            // 离线评测不弹人工确认：HITL 挂起按执行失败收敛
            Log.LogWaitingUserNotTerminal(logger, agentId);
            return new AiEvalExecutionResult("Failed", null, AiChatErrorCodes.WaitingUser, 0, 0);
        }
    }

    /// <summary>
    /// 从源运行事件时间线解析 model_call 与 tool_result 的 replay 载荷；
    /// 每组 (NodeId, Kind) 按事件 Seq 顺序赋递增 CallIndex（从 0 开始），缺 replay 载荷的事件不进入索引。
    /// </summary>
    private static List<AiReplayRecordedCall> BuildRecordedCalls(
        IReadOnlyList<AiExecutionEventRow> timeline)
    {
        var raw = new List<RecordedDraft>();
        foreach (var row in timeline.OrderBy(static item => item.Seq))
        {
            if (string.IsNullOrEmpty(row.NodeId) || string.IsNullOrWhiteSpace(row.PayloadJson))
            {
                continue;
            }

            try
            {
                using var document = JsonDocument.Parse(row.PayloadJson);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object
                    || !root.TryGetProperty("replay", out var replay)
                    || replay.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (row.EventType == AiExecutionEventTypes.ModelCall)
                {
                    var source = ReadString(replay, "source") ?? ReadString(root, "nodeType");
                    var kind = string.Equals(source, AiReplayCallKinds.Agent, StringComparison.Ordinal)
                        || string.Equals(source, AiNodeTypes.Agent, StringComparison.Ordinal)
                        ? AiReplayCallKinds.Agent
                        : AiReplayCallKinds.Model;
                    var hasContent = replay.TryGetProperty("responseContent", out var contentElement)
                        && contentElement.ValueKind == JsonValueKind.String;
                    var content = hasContent ? contentElement.GetString() ?? string.Empty : string.Empty;
                    raw.Add(new RecordedDraft(row.NodeId, kind, null, ReadString(replay, "modelKey"),
                        content, ReadString(replay, "errorCode"), ReadBool(replay, "truncated") || !hasContent));
                }
                else if (row.EventType == AiExecutionEventTypes.ToolResult)
                {
                    var toolName = ReadString(replay, "toolName") ?? ReadString(root, "toolName");
                    var hasContent = replay.TryGetProperty("content", out var contentElement)
                        && contentElement.ValueKind == JsonValueKind.String;
                    var content = hasContent ? contentElement.GetString() ?? string.Empty : string.Empty;
                    raw.Add(new RecordedDraft(row.NodeId, AiReplayCallKinds.Tool, toolName, null,
                        content, ReadString(replay, "errorCode"), ReadBool(replay, "truncated") || !hasContent));
                }
            }
            catch (JsonException)
            {
                // 单条脏载荷跳过，缺失组在回放消费时按 REPLAY_RECORD_MISSING 失败
            }
        }

        var counters = new Dictionary<(string NodeId, string Kind), int>();
        var records = new List<AiReplayRecordedCall>(raw.Count);
        foreach (var draft in raw)
        {
            var key = (draft.NodeId, draft.Kind);
            counters.TryGetValue(key, out var index);
            counters[key] = index + 1;
            records.Add(new AiReplayRecordedCall(draft.NodeId, draft.Kind, index, draft.ToolName,
                draft.ModelKey, draft.Content, draft.ErrorCode, draft.Truncated));
        }

        return records;
    }

    private static string? ReadString(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool ReadBool(JsonElement element, string property)
        => element.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.True;

    /// <summary>日志 diff 摘要：转义换行并截断，避免污染日志行。</summary>
    private static string ForLog(string value)
    {
        var single = value.Replace("\r", "\\r").Replace("\n", "\\n");
        return single.Length <= 200 ? single : single[..200] + $"(len={value.Length})";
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

    private sealed record RecordedDraft(string NodeId, string Kind, string? ToolName, string? ModelKey,
        string Content, string? ErrorCode, bool Truncated);

    private sealed class UnreachableModelInvoker : IAiNodeModelInvoker
    {
        public Task<AiNodeModelResult> InvokeAsync(AiNodeModelRequest request, CancellationToken ct = default)
            => throw new InvalidOperationException("recorded 回放禁止调用真实模型端口");

        public IAsyncEnumerable<AiNodeStreamFrame> OpenStreamAsync(AiNodeModelRequest request,
            CancellationToken ct = default)
            => throw new InvalidOperationException("recorded 回放禁止调用真实模型端口");
    }

    private sealed class UnreachableAgentRunner : IAiNodeAgentRunner
    {
        public Task<AiNodeAgentResult> RunAsync(AiNodeAgentRequest request, CancellationToken ct = default)
            => throw new InvalidOperationException("recorded 回放禁止调用真实智能体端口");

        public IAsyncEnumerable<AiNodeStreamFrame> RunStreamAsync(AiNodeAgentRequest request,
            CancellationToken ct = default)
            => throw new InvalidOperationException("recorded 回放禁止调用真实智能体端口");
    }

    private sealed class UnreachableToolInvoker : IAiToolInvoker
    {
        public Task<AiToolInvokeResult> InvokeAsync(AiToolInvokeRequest request, CancellationToken ct = default)
            => throw new InvalidOperationException("recorded 回放禁止调用真实工具端口");

        public Task<AiToolInvokeResult> ConfirmAsync(long proposalId, AiNodeCallContext nodeCall,
            CancellationToken ct = default)
            => throw new InvalidOperationException("recorded 回放禁止调用真实工具确认端口");
    }

    private sealed class NoopReplayQuotaPort : IAiNodeQuotaPort
    {
        public Task<AiNodeQuotaLease?> ReserveAsync(AiNodeQuotaRequest request, CancellationToken ct = default)
            => Task.FromResult<AiNodeQuotaLease?>(new AiNodeQuotaLease("replay-noop", request.ModelKey,
                request.EstimatedInputTokens));

        public Task ReleaseAsync(AiNodeQuotaLease lease, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task CommitAsync(AiNodeQuotaLease lease, int outputTokens, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<AiNodeQuotaSnapshot> SnapshotAsync(AiNodeCallContext context, CancellationToken ct = default)
            => Task.FromResult(new AiNodeQuotaSnapshot(0, 0, 0));
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "评测用例触发挂起等待人工处理：runId 未产出终态 agentId={AgentId}")]
        public static partial void LogWaitingUserNotTerminal(ILogger logger, long agentId);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "录制回放缺少匹配记录或记录已截断：agentId={AgentId}, detail={Detail}")]
        public static partial void LogReplayRecordMissing(ILogger logger, long agentId, string detail);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "录制回放终答与源运行终答不一致：agentId={AgentId}, expected={Expected}, actual={Actual}")]
        public static partial void LogReplayOutputMismatch(ILogger logger, long agentId,
            string expected, string actual);
    }
}
