using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Compile;

namespace MudAdmin.Modules.AiOrchestration.Runtime;

/// <summary>
/// 回放服务（FR-F.3）：按运行 ID 读取事件时间线、重建冻结画布、对比两次运行的节点输出与路由。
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
    /// 对比两次运行的节点级行为：输出正文与分支命中路由（FR-F.3④）。
    /// 仅统计两边都出现过的 <c>node_finished</c>；单侧缺失记为该侧无输出。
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
            if (!contentChanged && !routeChanged)
            {
                continue;
            }

            differences.Add(new AiReplayNodeDiff(nodeId, leftNode.Content, rightNode.Content,
                leftNode.NextNodeId, rightNode.NextNodeId, contentChanged, routeChanged));
        }

        var equalNodes = left.Keys.Union(right.Keys, StringComparer.Ordinal).Count() - differences.Count;

        // 回放通过率：无正文/路由漂移记 same，否则记 changed（FR-F.6）。
        AiOrchestrationMetrics.OnReplayDiff(differences.Count == 0);
        return new AiReplayDiffReport(leftRunId, rightRunId, equalNodes, differences);
    }

    /// <summary>节点级快照：用于 diff 的最小事实（输出正文 + 命中后继）。</summary>
    private readonly record struct AiReplayNodeSnapshot(string? Content, string? NextNodeId);

    private async Task<Dictionary<string, AiReplayNodeSnapshot>> SnapshotAsync(long runId,
        CancellationToken ct)
    {
        var rows = await _events.ListByRunAsync(runId, ct).ConfigureAwait(false);
        var snapshot = new Dictionary<string, AiReplayNodeSnapshot>(StringComparer.Ordinal);
        foreach (var row in rows.Where(static row => row.EventType == AiExecutionEventTypes.NodeFinished)
                     .OrderBy(static row => row.Seq))
        {
            if (string.IsNullOrEmpty(row.NodeId))
            {
                continue;
            }

            using var payload = JsonDocument.Parse(row.PayloadJson);
            var root = payload.RootElement;
            var content = root.TryGetProperty("content", out var contentElement)
                ? contentElement.GetString()
                : null;
            var next = root.TryGetProperty("nextNodeId", out var nextElement)
                && nextElement.ValueKind == JsonValueKind.String
                    ? nextElement.GetString()
                    : null;
            snapshot[row.NodeId!] = new AiReplayNodeSnapshot(content, string.IsNullOrEmpty(next) ? null : next);
        }

        return snapshot;
    }
}
