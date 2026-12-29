using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Domain.Conditions;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Serialization;
using System.Text.Json;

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
        WorkflowFieldValueShapes.Scalar, WorkflowFieldValueShapes.SingleSelect,
        WorkflowFieldValueShapes.MultiSelect, WorkflowFieldValueShapes.Range
    };

    /// <summary>
    /// 校验编辑态输入（无 route）：route 的唯一真源是流程绑定，
    /// 载荷再带 route 属于旧口径，直接拒绝。
    /// </summary>
    public static IReadOnlyList<WorkflowFieldDescriptor> ValidateInput(JsonElement descriptor)
    {
        RejectRoute(descriptor);
        return ReadFields(descriptor);
    }

    /// <summary>校验存储态快照（含 route）：读回时要求 route 与绑定一致。</summary>
    public static IReadOnlyList<WorkflowFieldDescriptor> ValidateStored(string? raw, string route)
    {
        var root = ParseRoot(raw);
        RequireString(root, "route", route);
        return ReadFields(root);
    }

    /// <summary>把编辑态输入规范化为存储态快照：注入绑定 route 后自校验再写入节点 ext。</summary>
    public static void Apply(FlowNode applyNode, JsonElement descriptor, string route)
    {
        ValidateInput(descriptor);
        var canonical = InjectRoute(descriptor, route);
        ValidateStored(canonical, route);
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

    private static JsonElement ParseRoot(string? raw)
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
            return root.Clone();
        }
    }

    private static void RejectRoute(JsonElement root)
    {
        if (root.TryGetProperty("route", out _))
        {
            throw new DomainException("业务表单描述符不应包含 route，route 由流程绑定注入");
        }
    }

    private static string InjectRoute(JsonElement root, string route)
    {
        var payload = new Dictionary<string, object?>
        {
            // 存储态统一规范化为字符串 "1"，与读回校验口径一致。
            ["schemaVersion"] = ExpectedSchemaVersion.ToString(
                System.Globalization.CultureInfo.InvariantCulture),
            ["engine"] = root.GetProperty("engine").GetString(),
            ["route"] = route,
            ["fields"] = root.GetProperty("fields").EnumerateArray().Select(item => (object)item.Clone()).ToList(),
        };
        return JsonSerializer.Serialize(payload, CanonicalOptions);
    }

    private static List<WorkflowFieldDescriptor> ReadFields(JsonElement root)
    {
        RejectUnknownKeys(root, SchemaVersionKey, EngineKey, FieldsKey, RouteKey);
        RequireSchemaVersion(root);
        RequireString(root, EngineKey, "business-descriptor");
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

    /// <summary>
    /// schemaVersion 兼容数字与字符串两种 JSON 序列化：前端契约为数字 1，
    /// 历史载荷或其他端可能给出字符串 "1"；其余取值一律拒绝。
    /// </summary>
    private static void RequireSchemaVersion(JsonElement root)
    {
        if (ReadSchemaVersion(root) != ExpectedSchemaVersion)
        {
            throw new DomainException($"业务表单描述符属性 [{SchemaVersionKey}] 必须为 [{ExpectedSchemaVersion}]");
        }
    }

    private static long ReadSchemaVersion(JsonElement root)
    {
        if (!root.TryGetProperty(SchemaVersionKey, out var value))
        {
            throw new DomainException($"业务表单描述符缺少有效属性 [{SchemaVersionKey}]");
        }
        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt64(out var number) => number,
            JsonValueKind.String when long.TryParse(value.GetString(),
                System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var text) => text,
            _ => -1,
        };
    }

    private static void RejectUnknownKeys(JsonElement root, params string[] allowed)
    {
        var whitelist = new HashSet<string>(allowed, StringComparer.Ordinal);
        foreach (var property in root.EnumerateObject())
        {
            if (!whitelist.Contains(property.Name))
            {
                throw new DomainException($"业务表单描述符包含不支持的属性 [{property.Name}]");
            }
        }
    }

    private const long ExpectedSchemaVersion = 1;
    private const string SchemaVersionKey = "schemaVersion";
    private const string EngineKey = "engine";
    private const string FieldsKey = "fields";
    private const string RouteKey = "route";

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
