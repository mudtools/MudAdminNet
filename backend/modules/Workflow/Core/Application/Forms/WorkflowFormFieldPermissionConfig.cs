using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Domain;
using System.Text.Json;

namespace MudAdmin.Modules.Workflow.Application.Forms;

/// <summary>
/// 字段级表单权限（node.ext.FormFieldPermissionEnum）：JSON 对象 { "字段路径": "hidden|readonly|required|editable" }。
/// 键为 <see cref="WorkflowFormRuleValidator.ExtractFields"/> 的 Path（嵌套字段用 parent.child）。
/// 运行期值非法时归一为 editable；设计器保存时由 <see cref="Validate"/> 拒绝非法取值与悬空键。
/// </summary>
public static class WorkflowFormFieldPermissionConfig
{
    /// <summary>字段权限在 node.ext 中的编码</summary>
    public const string ExtCode = "FormFieldPermissionEnum";

    /// <summary>隐藏</summary>
    public const string Hidden = "hidden";

    /// <summary>只读</summary>
    public const string Readonly = "readonly";

    /// <summary>必填（在此节点追加必填，可与表单自身必填叠加）</summary>
    public const string Required = "required";

    /// <summary>可编辑</summary>
    public const string Editable = "editable";

    /// <summary>合法取值集合（保存时校验，运行期仍按 <see cref="Normalize"/> 容错）</summary>
    public static readonly IReadOnlySet<string> Modes =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Hidden, Readonly, Required, Editable };

    /// <summary>取节点上指定权限模式的字段路径（已归一）</summary>
    public static IReadOnlyList<string> FieldsWithMode(FlowNode? node, string mode)
        => Parse(node)
            .Where(pair => string.Equals(pair.Value, mode, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Key)
            .ToList();

    /// <summary>解析节点字段权限</summary>
    public static IReadOnlyDictionary<string, string> Parse(FlowNode? node)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var raw = WorkflowNodeEventConfig.ReadExt(node?.Ext).GetValueOrDefault(ExtCode);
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

    /// <summary>
    /// 保存时校验：JSON 结构、取值合法性、键是否为绑定表单的真实字段路径。
    /// 返回中文错误列表，空列表表示通过。
    /// </summary>
    public static IReadOnlyList<string> Validate(string? raw, IReadOnlyCollection<string> fieldPaths)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return errors;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(raw);
        }
        catch (JsonException)
        {
            errors.Add("字段权限不是合法 JSON");
            return errors;
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                errors.Add("字段权限必须是 JSON 对象");
                return errors;
            }

            var known = new HashSet<string>(fieldPaths, StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                var value = property.Value.ValueKind == JsonValueKind.String
                    ? property.Value.GetString()
                    : property.Value.ToString();
                if (!Modes.Contains(value?.Trim() ?? string.Empty))
                {
                    errors.Add($"字段 [{property.Name}] 的权限值 [{value}] 非法，仅支持 hidden/readonly/required/editable");
                }
                if (!known.Contains(property.Name))
                {
                    errors.Add($"字段 [{property.Name}] 在绑定表单中不存在");
                }
            }
        }
        return errors;
    }

    /// <summary>基于统一描述符校验字段权限，并拒绝容器/服务端托管等不可授权字段。</summary>
    public static IReadOnlyList<string> Validate(string? raw, IReadOnlyList<WorkflowFieldDescriptor> descriptors)
    {
        var errors = Validate(raw, descriptors.Select(field => field.Path).ToList()).ToList();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return errors;
        }
        try
        {
            using var document = JsonDocument.Parse(raw);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return errors;
            }
            var fields = descriptors.ToDictionary(field => field.Path, StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (fields.TryGetValue(property.Name, out var field) && !field.Permissionable)
                {
                    errors.Add($"字段 [{property.Name}] 不支持字段权限");
                }
            }
        }
        catch (JsonException)
        {
            // 基础校验已返回 JSON 结构错误。
        }
        return errors;
    }

    private static string Normalize(string? value)
        => value?.Trim().ToLowerInvariant() switch
        {
            Hidden => Hidden,
            Readonly => Readonly,
            Required => Required,
            _ => Editable
        };
}
