using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Eval;

/// <summary>
/// 评测集构建器：由生产轨迹（事件时间线 + 最早检查点）转换出评测用例，
/// 提取 query + 初始变量为输入、终端节点输出为期望。
/// </summary>
internal sealed class AiEvalSetBuilder(
    IAiEvalSetStore sets,
    IAiEvalCaseStore cases,
    IExecutionEventStore events,
    IAiWorkflowCheckpointStore checkpoints,
    TimeProvider clock)
{
    private readonly IAiEvalSetStore _sets = sets ?? throw new ArgumentNullException(nameof(sets));
    private readonly IAiEvalCaseStore _cases = cases ?? throw new ArgumentNullException(nameof(cases));
    private readonly IExecutionEventStore _events = events ?? throw new ArgumentNullException(nameof(events));
    private readonly IAiWorkflowCheckpointStore _checkpoints = checkpoints
        ?? throw new ArgumentNullException(nameof(checkpoints));

    /// <summary>
    /// 由生产轨迹创建评测集：逐条读取事件时间线与最早检查点，提取 query + 初始变量为输入、终端节点输出为期望。
    /// </summary>
    public async Task<SysAiEvalSet> CreateSetFromRunAsync(AiEvalSetDraft draft, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (string.IsNullOrWhiteSpace(draft.Name))
        {
            throw new ArgumentException("评测集名称不能为空", nameof(draft));
        }

        if (draft.SourceRunIds.Count == 0)
        {
            throw new ArgumentException("至少需要一条来源轨迹", nameof(draft));
        }

        if (double.IsNaN(draft.Threshold) || draft.Threshold is < 0 or > 1)
        {
            throw new ArgumentException("达标阈值必须在 0~1 之间", nameof(draft));
        }

        var set = await _sets.CreateAsync(new SysAiEvalSet
        {
            Name = draft.Name.Trim(),
            Description = string.IsNullOrWhiteSpace(draft.Description) ? null : draft.Description.Trim(),
            OwnerUserId = draft.OwnerUserId,
            AgentId = draft.AgentId,
            AgentVersionId = draft.AgentVersionId,
        }, ct).ConfigureAwait(false);

        foreach (var runId in draft.SourceRunIds)
        {
            var evalCase = await BuildCaseFromRunAsync(set.Id, runId, draft.Threshold, ct).ConfigureAwait(false);
            await _cases.CreateAsync(evalCase, ct).ConfigureAwait(false);
            set.CasesCount++;
        }

        await _sets.SetCasesCountAsync(set.Id, set.CasesCount, clock.GetUtcNow().UtcDateTime, ct)
            .ConfigureAwait(false);
        return set;
    }

    /// <summary>单条轨迹转用例：终态输出优先、其次最后完成节点输出；无检查点时仅保留 query 空壳。</summary>
    public async Task<SysAiEvalCase> BuildCaseFromRunAsync(long setId, long runId, double threshold,
        CancellationToken ct)
    {
        var timeline = await _events.ListByRunAsync(runId, ct).ConfigureAwait(false);
        var expected = ExtractTerminalContent(timeline);

        var checkpointList = await _checkpoints.ListByRunAsync(runId, ct).ConfigureAwait(false);
        var canvas = checkpointList.Count == 0 ? null : TryRestore(checkpointList[0].StateJson);
        var query = canvas?.Query ?? string.Empty;

        return new SysAiEvalCase
        {
            SetId = setId,
            Title = BuildTitle(query, runId),
            InputJson = SerializeInput(canvas, runId),
            ExpectationJson = JsonSerializer.Serialize(new { expected }, JsonDefaults.Storage),
            SourceRunId = runId,
            Threshold = threshold,
        };
    }

    private static string BuildTitle(string query, long runId)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return $"轨迹 {runId}";
        }

        var singleLine = query.ReplaceLineEndings(" ").Replace('\n', ' ').Replace('\r', ' ');
        return AiEvalJsonCodec.Truncate(
            singleLine.Length <= SysAiEvalCase.TitleMaxLength
                ? singleLine
                : singleLine[..SysAiEvalCase.TitleMaxLength] + "…",
            SysAiEvalCase.TitleMaxLength + 1);
    }

    /// <summary>
    /// 从时间线提取期望输出：优先取终端节点输出，其次最后完成的节点；脏载荷跳过不影响其余轨迹。
    /// </summary>
    private static string ExtractTerminalContent(IReadOnlyList<AiExecutionEventRow> timeline)
    {
        string? terminal = null;
        string? last = null;
        foreach (var row in timeline.Where(static row => row.EventType == AiExecutionEventTypes.NodeFinished)
                     .OrderBy(static row => row.Seq))
        {
            if (string.IsNullOrEmpty(row.NodeId) || string.IsNullOrWhiteSpace(row.PayloadJson))
            {
                continue;
            }

            try
            {
                using var document = JsonDocument.Parse(row.PayloadJson);
                var root = document.RootElement;
                var content = root.TryGetProperty("content", out var contentElement)
                    && contentElement.ValueKind == JsonValueKind.String
                        ? contentElement.GetString() ?? string.Empty
                        : string.Empty;
                last = content;
                if (root.TryGetProperty("terminal", out var terminalElement)
                    && terminalElement.ValueKind == JsonValueKind.True)
                {
                    terminal = content;
                }
            }
            catch (JsonException)
            {
                // 单条脏载荷不影响其余轨迹提取
            }
        }

        return terminal ?? last ?? string.Empty;
    }

    private static string SerializeInput(AiCanvasState? canvas, long runId)
    {
        var variables = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (canvas is not null)
        {
            foreach (var pair in canvas.Variables)
            {
                if (pair.Key.StartsWith("variables:", StringComparison.Ordinal))
                {
                    variables[pair.Key["variables:".Length..]] = JsonElementToObject(pair.Value);
                }
            }
        }

        var payload = new
        {
            query = canvas?.Query ?? string.Empty,
            variables,
            // 来源轨迹：执行适配器据此重建工具冻结表（离线只读）
            sourceRunId = (long?)runId,
        };
        return JsonSerializer.Serialize(payload, JsonDefaults.Storage);
    }

    private static object? JsonElementToObject(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number => element.TryGetInt64(out var longValue) ? (object)longValue : element.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        _ => element.GetRawText(),
    };

    private static AiCanvasState? TryRestore(string stateJson)
    {
        try
        {
            return AiCanvasState.Restore(stateJson);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
