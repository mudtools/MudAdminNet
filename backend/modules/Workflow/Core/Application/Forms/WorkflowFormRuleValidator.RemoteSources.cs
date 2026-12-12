using System.Text;
using System.Text.Json;

using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application;

public static partial class WorkflowFormRuleValidator
{
    /// <summary>提取已校验表单中的远程数据源键；损坏内容按空清单处理，不阻断发起中心。</summary>
    public static IReadOnlyCollection<string> ExtractRemoteSourceKeys(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || Encoding.UTF8.GetByteCount(json) > MaxRuntimeJsonBytes)
        {
            return [];
        }
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("rule", out var rule)
                || rule.ValueKind != JsonValueKind.Array)
            {
                return [];
            }
            var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CollectRemoteSourceKeys(rule, sources, 1);
            return sources;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static void CollectRemoteSourceKeys(JsonElement element, HashSet<string> sources, int depth)
    {
        if (depth > MaxDepth)
        {
            return;
        }
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                CollectRemoteSourceKeys(item, sources, depth + 1);
            }
            return;
        }
        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }
        if (element.TryGetProperty("type", out var type)
            && type.ValueKind == JsonValueKind.String
            && type.GetString() == "remoteSelect"
            && element.TryGetProperty("props", out var props)
            && props.ValueKind == JsonValueKind.Object
            && props.TryGetProperty("sourceKey", out var sourceKey)
            && sourceKey.ValueKind == JsonValueKind.String
            && sourceKey.GetString() is { } key
            && RemoteSourceKeyPattern.IsMatch(key))
        {
            sources.Add(key);
        }
        foreach (var property in element.EnumerateObject())
        {
            CollectRemoteSourceKeys(property.Value, sources, depth + 1);
        }
    }

    /// <summary>远程选择控件：只认后台登记的 sourceKey，属性白名单固定，不接受 URL/请求头/脚本</summary>
    private static void ValidateRemoteSelect(JsonElement node, string field, HashSet<string> remoteSources)
    {
        if (!node.TryGetProperty("props", out var props) || props.ValueKind != JsonValueKind.Object)
        {
            throw new DomainException($"字段 {field} 的远程选择控件必须配置 props.sourceKey");
        }

        string? sourceKey = null;
        foreach (var property in props.EnumerateObject())
        {
            if (!RemoteSelectPropKeys.Contains(property.Name))
            {
                throw new DomainException($"字段 {field} 的远程选择属性 {property.Name} 不允许");
            }
            if (string.Equals(property.Name, "sourceKey", StringComparison.Ordinal))
            {
                if (property.Value.ValueKind != JsonValueKind.String)
                {
                    throw new DomainException($"字段 {field} 的远程数据源 sourceKey 必须是字符串");
                }
                sourceKey = property.Value.GetString();
            }
        }
        if (string.IsNullOrEmpty(sourceKey) || !RemoteSourceKeyPattern.IsMatch(sourceKey))
        {
            throw new DomainException($"字段 {field} 的远程数据源 sourceKey 非法：只允许字母开头、字母/数字/下划线/短横线");
        }
        remoteSources.Add(sourceKey);
    }
}
