using System.Text.Json;

using RuoYi.Modules.Workflow.Domain;

namespace RuoYi.Modules.Workflow.Application;

/// <summary>
/// 字段级表单权限（node.ext.FormFieldPermissionEnum）：JSON 对象 { "字段键": "hidden|readonly|editable" }。
/// 值非法时归一为 editable；未配置返回空字典（前端按可编辑处理）。
/// </summary>
public static class WorkflowFormFieldPermissionConfig
{
    /// <summary>字段权限在 node.ext 中的编码</summary>
    public const string EXT_CODE = "FormFieldPermissionEnum";

    /// <summary>隐藏</summary>
    public const string HIDDEN = "hidden";

    /// <summary>只读</summary>
    public const string READONLY = "readonly";

    /// <summary>可编辑</summary>
    public const string EDITABLE = "editable";

    /// <summary>解析节点字段权限</summary>
    public static IReadOnlyDictionary<string, string> Parse(FlowNode? node)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var raw = WorkflowNodeEventConfig.ReadExt(node?.Ext).GetValueOrDefault(EXT_CODE);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return result;
        }

        try
        {
            using var document = JsonDocument.Parse(raw!);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return result;
            }

            foreach (var property in document.RootElement.EnumerateObject())
            {
                var value = property.Value.ValueKind == JsonValueKind.String
                    ? property.Value.GetString()
                    : property.Value.ToString();
                result[property.Name] = Normalize(value);
            }
        }
        catch (JsonException)
        {
            // 非法配置按未配置处理，避免审批页因为脏数据无法打开
        }
        return result;
    }

    private static string Normalize(string? value)
        => value?.Trim().ToLowerInvariant() switch
        {
            HIDDEN => HIDDEN,
            READONLY => READONLY,
            _ => EDITABLE
        };
}
