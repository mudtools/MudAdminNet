using System.Text.Json;

namespace MudAdmin.Api.Contracts.AI;

/// <summary>
/// 录制回放终答提取与归一化比对（纯函数）：从生产运行事件时间线提取终端节点输出，
/// 并提供跨 run 终答一致性校验用的归一化口径（折叠全部空白、统一换行）。
/// 评测 trace 装配器与 AI 层录制回放适配器共用同一份实现，避免两处各写一遍导致漂移。
/// </summary>
public static class AiReplayOutput
{
    /// <summary>
    /// 从时间线提取期望输出：优先取终端节点输出，其次最后完成的节点；脏载荷跳过不影响其余轨迹。
    /// </summary>
    public static string ExtractTerminalContent(IReadOnlyList<AiExecutionEventRow> timeline)
    {
        ArgumentNullException.ThrowIfNull(timeline);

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

    /// <summary>
    /// 归一化用于「重放终答 vs 源 run 终答」一致性断言：折叠所有空白并统一换行，
    /// 空内容与纯空白归一为空串，避免排版差异误报。
    /// </summary>
    public static string NormalizeForComparison(string? content)
        => string.IsNullOrWhiteSpace(content)
            ? string.Empty
            : string.Join(' ', content.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
