using System.Text.Json;

using MudAdmin.Api.Contracts.Workflow;

using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Domain.Conditions;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.Workflow.Application.Forms;

/// <summary>业务表单描述符是宿主设计声明快照，不承载业务数据或运行时权限。</summary>
public static class WorkflowBusinessFormDescriptorValidator
{
    public const string ExtCode = "BusinessFormDescriptor";

    private static readonly HashSet<string> ValueTypes = new(StringComparer.Ordinal)
    {
        WorkflowFieldValueTypes.Text, WorkflowFieldValueTypes.Number, WorkflowFieldValueTypes.Boolean,
        WorkflowFieldValueTypes.Date, WorkflowFieldValueTypes.DateTime, WorkflowFieldValueTypes.User,
        WorkflowFieldValueTypes.Dept
    };

    private static readonly HashSet<string> ValueShapes = new(StringComparer.Ordinal)
    {
        WorkflowFieldValueShapes.Scalar, WorkflowFieldValueShapes.MultiSelect, WorkflowFieldValueShapes.Range
    };

    public static IReadOnlyList<WorkflowFieldDescriptor> Validate(string? raw, string route)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new DomainException("业务表单必须提供字段描述符");
        }
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(raw);
        }
        catch (JsonException ex)
        {
            throw new DomainException($"业务表单描述符不是合法 JSON：{ex.Message}");
        }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new DomainException("业务表单描述符必须是 JSON 对象");
            }
            RequireString(root, "schemaVersion", "1");
            RequireString(root, "engine", "business-descriptor");
            RequireString(root, "route", route);
            if (!root.TryGetProperty("fields", out var fields) || fields.ValueKind != JsonValueKind.Array)
            {
                throw new DomainException("业务表单描述符 fields 必须是数组");
            }

            var result = new List<WorkflowFieldDescriptor>();
            var paths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in fields.EnumerateArray())
            {
                if (field.ValueKind != JsonValueKind.Object)
                {
                    throw new DomainException("业务表单字段描述符必须是 JSON 对象");
                }
                var fieldName = RequireString(field, "field");
                var path = RequireString(field, "path");
                if (path != fieldName || path != path.Trim() || path.StartsWith("formData.", StringComparison.Ordinal))
                {
                    throw new DomainException("业务表单字段标识与路径必须一致，且不能包含 formData 前缀");
                }
                if (!paths.Add(path))
                {
                    throw new DomainException($"业务表单字段路径 [{path}] 重复");
                }
                var valueType = RequireString(field, "valueType");
                var valueShape = RequireString(field, "valueShape");
                if (!ValueTypes.Contains(valueType) || !ValueShapes.Contains(valueShape))
                {
                    throw new DomainException($"业务表单字段 [{path}] 的值类型或形状不受支持");
                }
                if (!field.TryGetProperty("allowedOperators", out var operators)
                    || operators.ValueKind != JsonValueKind.Array || operators.GetArrayLength() == 0)
                {
                    throw new DomainException($"业务表单字段 [{path}] 必须声明允许的运算符");
                }
                var allowed = new List<string>();
                foreach (var item in operators.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String
                        || !WorkflowConditionOperators.All.Contains(item.GetString() ?? string.Empty))
                    {
                        throw new DomainException($"业务表单字段 [{path}] 包含不支持的运算符");
                    }
                    allowed.Add(item.GetString()!);
                }
                var conditionable = RequireBoolean(field, "conditionable");
                var permissionable = RequireBoolean(field, "permissionable");
                var serverOwned = RequireBoolean(field, "serverOwned");
                if (serverOwned && (conditionable || permissionable))
                {
                    throw new DomainException($"业务表单字段 [{path}] 为服务端托管字段，不可条件或授权");
                }
                result.Add(new WorkflowFieldDescriptor
                {
                    Field = fieldName,
                    Path = path,
                    Title = RequireString(field, "title"),
                    ControlType = RequireString(field, "controlType"),
                    ValueType = valueType,
                    ValueShape = valueShape,
                    AllowedOperators = allowed,
                    Conditionable = conditionable,
                    Permissionable = permissionable,
                    ServerOwned = serverOwned
                });
            }
            return result;
        }
    }

    public static void Apply(FlowNode applyNode, JsonElement descriptor, string route)
    {
        var canonical = Canonicalize(descriptor);
        Validate(canonical, route);
        var ext = WorkflowNodeEventConfig.ReadExt(applyNode.Ext);
        ext[ExtCode] = canonical;
        applyNode.Ext = JsonSerializer.Serialize(ext, CanonicalOptions);
    }

    public static void Remove(FlowNode applyNode)
    {
        var ext = WorkflowNodeEventConfig.ReadExt(applyNode.Ext);
        if (!ext.Remove(ExtCode))
        {
            return;
        }
        applyNode.Ext = ext.Count == 0 ? null : JsonSerializer.Serialize(ext, CanonicalOptions);
    }

    public static string? Read(FlowNode? applyNode)
        => WorkflowNodeEventConfig.ReadExt(applyNode?.Ext).GetValueOrDefault(ExtCode);

    private static readonly JsonSerializerOptions CanonicalOptions = JsonDefaults.Storage;

    public static string Canonicalize(JsonElement descriptor)
        => JsonSerializer.Serialize(descriptor, CanonicalOptions);

    private static string RequireString(JsonElement element, string name, string? expected = null)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(value.GetString()))
        {
            throw new DomainException($"业务表单描述符缺少有效属性 [{name}]");
        }
        var text = value.GetString()!.Trim();
        if (expected is not null && !string.Equals(text, expected, StringComparison.Ordinal))
        {
            throw new DomainException($"业务表单描述符属性 [{name}] 必须为 [{expected}]");
        }
        return text;
    }

    private static bool RequireBoolean(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw new DomainException($"业务表单描述符属性 [{name}] 必须是布尔值");
        }
        return value.GetBoolean();
    }
}
