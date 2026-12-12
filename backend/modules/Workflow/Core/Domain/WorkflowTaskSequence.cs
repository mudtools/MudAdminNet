using System.Globalization;

namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 顺签待办队列的序列化（flow_task.pending_handlers，逗号分隔的用户 id）：
/// 顺签节点同一时刻只有一位办理人持有 flow_task_user 待办权限，其余按配置顺序排队。
/// </summary>
public static class WorkflowTaskSequence
{
    /// <summary>解析待办队列；空值/非法项忽略</summary>
    public static IReadOnlyList<long> Parse(string? pendingHandlers)
    {
        if (string.IsNullOrWhiteSpace(pendingHandlers))
        {
            return [];
        }

        return pendingHandlers
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(text => long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : 0L)
            .Where(id => id > 0)
            .ToArray();
    }

    /// <summary>序列化待办队列；空队列返回 null（表列不保留空串）</summary>
    public static string? Serialize(IEnumerable<long> handlerIds)
    {
        var text = string.Join(',', handlerIds.Where(id => id > 0).Distinct());
        return text.Length == 0 ? null : text;
    }
}
