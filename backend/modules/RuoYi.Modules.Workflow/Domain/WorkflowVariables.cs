using System.Text.Json;
using System.Text.Json.Nodes;

namespace RuoYi.Modules.Workflow.Domain;

/// <summary>
/// 流程变量（flow_instance.variable / flow_his_task.variable 的 json 串）：
/// 对应源 warm-flow 的 Instance.getVariableMap / TaskServiceImpl.mergeVariable —— 旧变量保留，新变量覆盖同名键。
/// </summary>
public static class WorkflowVariables
{
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = false };

    /// <summary>解析变量串（空或非法 json 返回空对象，避免脏数据阻断流程）</summary>
    public static JsonObject Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonNode.Parse(json!) as JsonObject ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>合并变量并序列化（源 MapUtil.mergeAll(instance.variableMap, flowParams.variable)）</summary>
    public static string Merge(string? existingJson, IReadOnlyDictionary<string, object?>? variables)
    {
        var merged = Parse(existingJson);
        if (variables is not null)
        {
            foreach (var (key, value) in variables)
            {
                merged[key] = value is null ? null : JsonSerializer.SerializeToNode(value, WriteOptions);
            }
        }
        return merged.ToJsonString(WriteOptions);
    }

    /// <summary>
    /// 按字典整体序列化（不合并旧值）：监听器可增删变量，源端 listenerVariable.variable 与引擎共用同一份 map，
    /// 因此派发监听器后需要按当前字典回写实例变量（被删除的键随之从实例中消失）。
    /// </summary>
    public static string Serialize(IReadOnlyDictionary<string, object?> variables)
    {
        var json = new JsonObject();
        foreach (var (key, value) in variables)
        {
            json[key] = value is null ? null : JsonSerializer.SerializeToNode(value, WriteOptions);
        }
        return json.ToJsonString(WriteOptions);
    }

    /// <summary>变量转换为求值字典（json 值拍平为 string/decimal/bool，供条件表达式使用）</summary>
    public static Dictionary<string, object?> ToMap(string? json)
    {
        var map = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, node) in Parse(json))
        {
            map[key] = node switch
            {
                null => null,
                JsonValue value when value.TryGetValue<bool>(out var flag) => flag,
                JsonValue value when value.TryGetValue<decimal>(out var number) => number,
                JsonValue value when value.TryGetValue<string>(out var text) => text,
                // 对象/数组保留结构（formData 等嵌套值在回写实例时不能被拍平成字符串）
                _ => JsonSerializer.Deserialize<JsonElement>(node.ToJsonString())
            };
        }
        return map;
    }

    /// <summary>读取字符串变量（缺失返回 null）</summary>
    public static string? ReadString(string? json, string key)
    {
        var node = Parse(json)[key];
        return node switch
        {
            null => null,
            JsonValue value when value.TryGetValue<string>(out var text) => text,
            _ => node.ToJsonString()
        };
    }

    /// <summary>读取整数变量（缺失或非数字返回 null）</summary>
    public static long? ReadLong(string? json, string key)
    {
        var text = ReadString(json, key);
        return long.TryParse(text, out var value) ? value : null;
    }

    /// <summary>表单数据变量名（源 <c>FlowCons.FORM_DATA</c>：通用表单办理写入流程变量）</summary>
    public const string FORM_DATA = "formData";

    /// <summary>抄送列表变量名（源 FlowConstant.FLOW_COPY_LIST）</summary>
    public const string FLOW_COPY_LIST = "flowCopyList";

    /// <summary>通知方式变量名（源 FlowConstant.MESSAGE_TYPE）</summary>
    public const string MESSAGE_TYPE = "messageType";

    /// <summary>通知内容变量名（源 FlowConstant.MESSAGE_NOTICE）</summary>
    public const string MESSAGE_NOTICE = "messageNotice";

    /// <summary>读取表单数据（缺失或 null 返回 null；存在则返回可直接序列化的 JsonElement）</summary>
    public static object? ReadFormData(string? json)
    {
        var node = Parse(json)[FORM_DATA];
        if (node is null)
        {
            return null;
        }
        return JsonSerializer.Deserialize<JsonElement>(node.ToJsonString());
    }
}
