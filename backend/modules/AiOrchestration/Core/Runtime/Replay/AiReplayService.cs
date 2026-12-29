using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Compile;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Replay;

/// <summary>
/// 回放服务：按运行 ID 读取事件时间线、重建冻结画布、对比两次运行的节点输出与路由。
/// 只读事件表，不触发任何执行副作用；重放执行由调用方以冻结画布为种子驱动调度器。
/// </summary>
public sealed class AiReplayService(IExecutionEventStore events, IAiReplayStateBuilder stateBuilder)
{
    private readonly IExecutionEventStore _events = events ?? throw new ArgumentNullException(nameof(events));
    private readonly IAiReplayStateBuilder _stateBuilder = stateBuilder ?? throw new ArgumentNullException(nameof(stateBuilder));

    /// <summary>读取一次运行的全部执行事件（按 seq 升序）。</summary>
    public async Task<IReadOnlyList<AiExecutionEventRow>> GetTimelineAsync(long runId,
        CancellationToken ct = default)
        => await _events.ListByRunAsync(runId, ct).ConfigureAwait(false);

    /// <summary>
    /// 重建截至 <paramref name="throughSeq"/>（含，0 表示空画布）的冻结画布。
    /// </summary>
    public async Task<AiCanvasState> BuildFrozenAsync(AiCompiledWorkflow workflow, long runId,
        long throughSeq = 0, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        var timeline = await GetTimelineAsync(runId, ct).ConfigureAwait(false);
        return _stateBuilder.BuildFrozen(workflow, timeline, throughSeq);
    }

    /// <summary>
    /// 对比两次运行的节点级行为：输出正文、分支命中路由、工具调用序列与节点错误码。
    /// 仅统计两边都出现过的节点；单侧缺失记为该侧无输出。
    /// </summary>
    public async Task<AiReplayDiffReport> DiffAsync(long leftRunId, long rightRunId,
        CancellationToken ct = default)
    {
        var left = await SnapshotAsync(leftRunId, ct).ConfigureAwait(false);
        var right = await SnapshotAsync(rightRunId, ct).ConfigureAwait(false);

        var differences = new List<AiReplayNodeDiff>();
        foreach (var nodeId in left.Keys.Union(right.Keys, StringComparer.Ordinal).OrderBy(static id => id,
                     StringComparer.Ordinal))
        {
            left.TryGetValue(nodeId, out var leftNode);
            right.TryGetValue(nodeId, out var rightNode);

            var contentChanged = leftNode.Content != rightNode.Content;
            var routeChanged = leftNode.NextNodeId != rightNode.NextNodeId;
            var toolSequenceDiff = leftNode.ToolSequence.Count > 0 || rightNode.ToolSequence.Count > 0
                ? !leftNode.ToolSequence.SequenceEqual(rightNode.ToolSequence, StringComparer.Ordinal)
                : (bool?)null;
            if (!contentChanged && !routeChanged && toolSequenceDiff != true
                && leftNode.ErrorCode == rightNode.ErrorCode)
            {
                continue;
            }

            differences.Add(new AiReplayNodeDiff(nodeId, leftNode.Content, rightNode.Content,
                leftNode.NextNodeId, rightNode.NextNodeId, contentChanged, routeChanged,
                toolSequenceDiff, leftNode.ErrorCode, rightNode.ErrorCode));
        }

        var equalNodes = left.Keys.Union(right.Keys, StringComparer.Ordinal).Count() - differences.Count;

        // 回放通过率：无正文/路由/工具序列/错误码漂移记 same，否则记 changed。
        AiOrchestrationMetrics.OnReplayDiff(differences.Count == 0);
        return new AiReplayDiffReport(leftRunId, rightRunId, equalNodes, differences);
    }

    /// <summary>节点级快照：用于 diff 的最小事实（输出正文 + 命中后继 + 工具名序列 + 错误码）。</summary>
    private readonly record struct AiReplayNodeSnapshot(string? Content, string? NextNodeId,
        IReadOnlyList<string> ToolSequence, string? ErrorCode);

    private async Task<Dictionary<string, AiReplayNodeSnapshot>> SnapshotAsync(long runId,
        CancellationToken ct)
    {
        var rows = (await _events.ListByRunAsync(runId, ct).ConfigureAwait(false))
            .OrderBy(static row => row.Seq)
            .ToList();
        var snapshot = new Dictionary<string, AiReplayNodeSnapshot>(StringComparer.Ordinal);
        var invokeTools = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var resultTools = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var errorCodes = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var row in rows)
        {
            if (string.IsNullOrEmpty(row.NodeId))
            {
                continue;
            }

            if (row.EventType == AiExecutionEventTypes.ToolInvoke)
            {
                if (TryReadString(row.PayloadJson, "toolName", out var invokeTool))
                {
                    ToolsFor(invokeTools, row.NodeId).Add(invokeTool);
                }
            }
            else if (row.EventType == AiExecutionEventTypes.ToolResult)
            {
                if (TryReadString(row.PayloadJson, "toolName", out var resultTool))
                {
                    ToolsFor(resultTools, row.NodeId).Add(resultTool);
                }
            }
            else if (row.EventType == AiExecutionEventTypes.Error)
            {
                if (TryReadString(row.PayloadJson, "code", out var code))
                {
                    errorCodes[row.NodeId] = code;
                }
            }
        }

        foreach (var row in rows.Where(static row => row.EventType == AiExecutionEventTypes.NodeFinished))
        {
            if (string.IsNullOrEmpty(row.NodeId))
            {
                continue;
            }

            string? content = null;
            string? next = null;
            try
            {
                using var payload = JsonDocument.Parse(row.PayloadJson);
                var root = payload.RootElement;
                content = root.TryGetProperty("content", out var contentElement)
                    && contentElement.ValueKind == JsonValueKind.String
                    ? contentElement.GetString()
                    : null;
                next = root.TryGetProperty("nextNodeId", out var nextElement)
                    && nextElement.ValueKind == JsonValueKind.String
                        ? nextElement.GetString()
                        : null;
            }
            catch (JsonException)
            {
                // 单条脏载荷不阻塞其余节点对比
            }

            ToolsOrFallback(invokeTools, resultTools, row.NodeId!, out var tools);
            errorCodes.TryGetValue(row.NodeId, out var errorCode);
            snapshot[row.NodeId] = new AiReplayNodeSnapshot(content, string.IsNullOrEmpty(next) ? null : next,
                tools, errorCode);
        }

        // 仅产生工具调用或错误事件而未走到 node_finished 的节点也纳入对比。
        foreach (var nodeId in invokeTools.Keys.Concat(resultTools.Keys).Concat(errorCodes.Keys).Distinct(StringComparer.Ordinal))
        {
            if (snapshot.ContainsKey(nodeId))
            {
                continue;
            }

            ToolsOrFallback(invokeTools, resultTools, nodeId, out var tools);
            errorCodes.TryGetValue(nodeId, out var errorCode);
            snapshot[nodeId] = new AiReplayNodeSnapshot(null, null, tools, errorCode);
        }

        return snapshot;
    }

    private static List<string> ToolsFor(Dictionary<string, List<string>> map, string nodeId)
    {
        if (!map.TryGetValue(nodeId, out var list))
        {
            list = [];
            map[nodeId] = list;
        }

        return list;
    }

    private static void ToolsOrFallback(Dictionary<string, List<string>> invokes,
        Dictionary<string, List<string>> results, string nodeId, out IReadOnlyList<string> tools)
    {
        if (invokes.TryGetValue(nodeId, out var invokeList) && invokeList.Count > 0)
        {
            tools = invokeList;
        }
        else if (results.TryGetValue(nodeId, out var resultList))
        {
            tools = resultList;
        }
        else
        {
            tools = [];
        }
    }

    private static bool TryReadString(string payloadJson, string property, out string value)
    {
        value = string.Empty;
        try
        {
            using var document = JsonDocument.Parse(payloadJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty(property, out var element)
                || element.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            value = element.GetString() ?? string.Empty;
            return !string.IsNullOrEmpty(value);
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
