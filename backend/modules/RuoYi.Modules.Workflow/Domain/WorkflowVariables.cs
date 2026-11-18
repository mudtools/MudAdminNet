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
}
