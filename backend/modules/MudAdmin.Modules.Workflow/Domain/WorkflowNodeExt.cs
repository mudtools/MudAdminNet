using System.Text.Json;

namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 节点 ext 读取（源 warm-flow <c>NodeExtEnum</c>：ext 为 <c>[{code,value}]</c> 数组，也兼容对象形态）。
/// 领域层纯静态解析，供节点种类、规则集等保存期与运行期共用；非法 JSON 视为未配置。
/// </summary>
public static class WorkflowNodeExt
{
    /// <summary>读取 ext 中指定 code 的值；未配置或 ext 非法返回 null</summary>
    public static string? ReadValue(string? ext, string code)
    {
        if (string.IsNullOrWhiteSpace(ext))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(ext!);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in root.EnumerateArray())
                {
                    if (!item.TryGetProperty("code", out var codeElement)
                        || !string.Equals(codeElement.GetString(), code, StringComparison.OrdinalIgnoreCase)
                        || !item.TryGetProperty("value", out var value))
                    {
                        continue;
                    }
                    return value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
                }
            }
            else if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty(code, out var property))
            {
                return property.ValueKind == JsonValueKind.String ? property.GetString() : property.ToString();
            }
        }
        catch (JsonException)
        {
            // ext 非法视为未配置（与事件配置的容错口径一致）
        }
        return null;
    }
}
