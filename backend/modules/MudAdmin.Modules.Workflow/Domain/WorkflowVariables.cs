using System.Text.Json;
using System.Text.Json.Nodes;

using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 流程变量（flow_instance.variable / flow_his_task.variable 的 json 串）：
/// 对应源 warm-flow 的 Instance.getVariableMap / TaskServiceImpl.mergeVariable —— 旧变量保留，新变量覆盖同名键。
/// </summary>
public static class WorkflowVariables
{
    private static readonly JsonSerializerOptions WriteOptions = JsonDefaults.Storage;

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

    /// <summary>
    /// 合并变量并序列化（源 MapUtil.mergeAll(instance.variableMap, flowParams.variable)）。
    /// 键按大小写不敏感覆盖：先移除既有同义键再写入，避免 json 中同时存在 initiator 与 INITIATOR。
    /// </summary>
    public static string Merge(string? existingJson, IReadOnlyDictionary<string, object?>? variables)
    {
        var merged = Parse(existingJson);
        if (variables is not null)
        {
            foreach (var (key, value) in variables)
            {
                var existingKey = merged.Select(item => item.Key)
                    .FirstOrDefault(item => string.Equals(item, key, StringComparison.OrdinalIgnoreCase));
                if (existingKey is not null && existingKey != key)
                {
                    merged.Remove(existingKey);
                }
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

    /// <summary>
    /// 复制为大小写不敏感的变量字典：与 <see cref="ToMap"/> 同口径，
    /// 避免调用方传入 initiator 与引擎写入 INITIATOR 形成双键。
    /// </summary>
    public static Dictionary<string, object?> CopyMap(IReadOnlyDictionary<string, object?>? variables)
    {
        var map = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (variables is null)
        {
            return map;
        }
        foreach (var (key, value) in variables)
        {
            map[key] = value;
        }
        return map;
    }

    /// <summary>
    /// 写入引擎内置变量：先删除同名键（大小写不敏感，调用方可能写成 INITIATOR），
    /// 再按标准名写入，保证 json 里只出现一个键且取值来自引擎。
    /// </summary>
    public static void SetBuiltIn(IDictionary<string, object?> variables, string key, object? value)
    {
        variables.Remove(key);
        variables[key] = value;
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
                _ => JsonSerializer.Deserialize<JsonElement>(node.ToJsonString(), WriteOptions)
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

    /// <summary>变量值转用户 id（数字/数字串；其它返回 null）</summary>
    public static long? ToUserId(object? value) => value switch
    {
        null => null,
        long id when id > 0 => id,
        int id when id > 0 => id,
        decimal number when number > 0 && number == decimal.Truncate(number) => (long)number,
        string text when long.TryParse(text.Trim(), out var id) && id > 0 => id,
        _ => null
    };

    /// <summary>表单数据变量名（源 <c>FlowCons.FORM_DATA</c>：通用表单办理写入流程变量）</summary>
    public const string FormData = "formData";

    /// <summary>抄送列表变量名（源 FlowConstant.FLOW_COPY_LIST）</summary>
    public const string FlowCopyList = "flowCopyList";

    /// <summary>通知方式变量名（源 FlowConstant.MESSAGE_TYPE）</summary>
    public const string MessageType = "messageType";

    /// <summary>通知内容变量名（源 FlowConstant.MESSAGE_NOTICE）</summary>
    public const string MessageNotice = "messageNotice";

    /// <summary>读取表单数据（缺失或 null 返回 null；存在则返回可直接序列化的 JsonElement）</summary>
    public static object? ReadFormData(string? json)
    {
        var node = Parse(json)[FormData];
        if (node is null)
        {
            return null;
        }
        return JsonSerializer.Deserialize<JsonElement>(node.ToJsonString(), WriteOptions);
    }

    /// <summary>实例变量中的 formData 序列化为单据投影 data 列（与变量同一写入口径；缺失/null 返回 null）</summary>
    public static string? SerializeFormData(string? json)
    {
        var node = Parse(json)[FormData];
        if (node is null || node.GetValueKind() == JsonValueKind.Null)
        {
            return null;
        }
        return node.ToJsonString(WriteOptions);
    }

    /// <summary>读取投影 data 列（反序列化为可直接出参的 JsonElement；空或非法 json 返回 null）</summary>
    public static object? DeserializeFormData(string? json) => WorkflowJson.Parse(json);
}
