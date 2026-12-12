using System.Text.Json;

namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 工作流表单 JSON 解析：空白或非法 JSON 返回 <c>null</c>，不向调用方抛异常。
/// </summary>
public static class WorkflowJson
{
    public static JsonElement? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<JsonElement>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
