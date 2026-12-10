using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Application.System;

/// <summary>按稳定 JSON Path 比较智能体配置；对象属性无序，数组作为整体值。</summary>
public static class AiAgentConfigComparer
{
    private static readonly Regex IdentifierPattern = new("^[A-Za-z_$][A-Za-z0-9_$]*$", RegexOptions.Compiled);

    /// <summary>节点取值序列化选项（camelCase + 忽略 null，与配置 JSON 口径一致）</summary>
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;

    public static IReadOnlyList<SysAiAgentConfigDiff> Compare(string baseJson, string targetJson)
    {
        var baseNode = Parse(baseJson);
        var targetNode = Parse(targetJson);
        var differences = new List<SysAiAgentConfigDiff>();
        CompareNode(baseNode, targetNode, "$", differences);
        return differences.OrderBy(item => item.Path, StringComparer.Ordinal).ToArray();
    }

    public static IReadOnlyList<SysAiAgentConfigDiff> CompareVersions(string baseJson, string targetJson,
        IReadOnlyList<long> baseKnowledgeIds, IReadOnlyList<long> targetKnowledgeIds,
        IReadOnlyList<string> baseMcpServerIds, IReadOnlyList<string> targetMcpServerIds,
        IReadOnlyList<long>? baseSubAgentIds = null, IReadOnlyList<long>? targetSubAgentIds = null,
        IReadOnlyList<long>? baseSkillPackageIds = null, IReadOnlyList<long>? targetSkillPackageIds = null)
    {
        var baseNode = ParseObject(baseJson);
        var targetNode = ParseObject(targetJson);
        var basePrompt = baseNode["prompt"] as JsonObject;
        var targetPrompt = targetNode["prompt"] as JsonObject;
        var baseFrozen = basePrompt?["content"] is not null;
        var targetFrozen = targetPrompt?["content"] is not null;
        if (baseFrozen != targetFrozen)
        {
            basePrompt?.Remove("content");
            targetPrompt?.Remove("content");
        }

        SetKnowledgeIds(baseNode, baseKnowledgeIds);
        SetKnowledgeIds(targetNode, targetKnowledgeIds);
        SetMcpServerIds(baseNode, baseMcpServerIds);
        SetMcpServerIds(targetNode, targetMcpServerIds);
        // 子智能体引用同为关系表唯一真相（快照 JSON 不写 ID）：必须显式回填后再比较，
        // 否则「增删子智能体」会被误判为无未发布改动。
        SetSubAgentIds(baseNode, baseSubAgentIds);
        SetSubAgentIds(targetNode, targetSubAgentIds);
        // 技能包引用同为关系表唯一真相：显式回填后再比较，否则增删技能包会被误判为无改动。
        SetSkillPackageIds(baseNode, baseSkillPackageIds);
        SetSkillPackageIds(targetNode, targetSkillPackageIds);
        var differences = new List<SysAiAgentConfigDiff>();
        CompareNode(baseNode, targetNode, "$", differences);
        return differences.OrderBy(item => item.Path, StringComparer.Ordinal).ToArray();
    }

    private static JsonObject ParseObject(string json)
        => Parse(json) as JsonObject ?? throw new ServiceException("智能体配置必须是 JSON 对象");

    private static void SetKnowledgeIds(JsonObject config, IReadOnlyList<long> knowledgeIds)
    {
        var knowledge = config["knowledge"] as JsonObject ?? new JsonObject();
        knowledge["ids"] = new JsonArray(knowledgeIds.Distinct().Order()
            .Select(id => JsonValue.Create(id.ToString(CultureInfo.InvariantCulture))).ToArray());
        config["knowledge"] = knowledge;
    }

    private static void SetMcpServerIds(JsonObject config, IReadOnlyList<string> mcpServerIds)
    {
        var skills = config["skills"] as JsonObject ?? new JsonObject();
        skills["mcpServerIds"] = new JsonArray(mcpServerIds.Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select(id => JsonValue.Create(id)).ToArray());
        config["skills"] = skills;
    }

    private static void SetSubAgentIds(JsonObject config, IReadOnlyList<long>? subAgentIds)
    {
        var ids = (subAgentIds ?? []).Where(id => id > 0).Distinct().Order().ToArray();
        var orchestration = config["orchestration"] as JsonObject ?? new JsonObject();
        if (ids.Length == 0)
        {
            // 空引用不写属性：与「未配置引用」同形，避免把首次挂载子智能体从 added 误报成 changed
            orchestration.Remove("subAgentIds");
        }
        else
        {
            orchestration["subAgentIds"] = new JsonArray(ids
                .Select(id => JsonValue.Create(id.ToString(CultureInfo.InvariantCulture))).ToArray());
        }
        config["orchestration"] = orchestration;
    }

    private static void SetSkillPackageIds(JsonObject config, IReadOnlyList<long>? skillPackageIds)
    {
        var ids = (skillPackageIds ?? []).Where(id => id > 0).Distinct().Order().ToArray();
        var skills = config["skills"] as JsonObject ?? new JsonObject();
        if (ids.Length == 0)
        {
            skills.Remove("skillPackageIds");
        }
        else
        {
            skills["skillPackageIds"] = new JsonArray(ids
                .Select(id => JsonValue.Create(id.ToString(CultureInfo.InvariantCulture))).ToArray());
        }
        config["skills"] = skills;
    }

    private static JsonNode Parse(string json)
    {
        try
        {
            return JsonNode.Parse(json) ?? throw new JsonException("配置 JSON 不能为空");
        }
        catch (JsonException ex)
        {
            throw new ServiceException($"智能体配置 JSON 不合法：{ex.Message}");
        }
    }

    private static void CompareNode(JsonNode? baseNode, JsonNode? targetNode, string path,
        ICollection<SysAiAgentConfigDiff> differences)
    {
        if (SemanticEqual(baseNode, targetNode))
        {
            return;
        }

        if (baseNode is JsonObject baseObject && targetNode is JsonObject targetObject)
        {
            foreach (var name in baseObject.Select(item => item.Key)
                         .Union(targetObject.Select(item => item.Key), StringComparer.Ordinal)
                         .OrderBy(item => item, StringComparer.Ordinal))
            {
                var childPath = PropertyPath(path, name);
                var hasBase = baseObject.TryGetPropertyValue(name, out var baseValue);
                var hasTarget = targetObject.TryGetPropertyValue(name, out var targetValue);
                if (!hasBase)
                {
                    differences.Add(new SysAiAgentConfigDiff(childPath, "added", null, ToElement(targetValue)));
                }
                else if (!hasTarget)
                {
                    differences.Add(new SysAiAgentConfigDiff(childPath, "removed", ToElement(baseValue), null));
                }
                else
                {
                    CompareNode(baseValue, targetValue, childPath, differences);
                }
            }
            return;
        }

        differences.Add(new SysAiAgentConfigDiff(path, "changed", ToElement(baseNode), ToElement(targetNode)));
    }

    private static bool SemanticEqual(JsonNode? left, JsonNode? right)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }
        if (left is JsonObject leftObject && right is JsonObject rightObject)
        {
            return leftObject.Count == rightObject.Count
                   && leftObject.All(item => rightObject.TryGetPropertyValue(item.Key, out var value)
                                              && SemanticEqual(item.Value, value));
        }
        if (left is JsonArray leftArray && right is JsonArray rightArray)
        {
            return leftArray.Count == rightArray.Count
                   && leftArray.Zip(rightArray).All(pair => SemanticEqual(pair.First, pair.Second));
        }
        if (left is JsonValue leftValue && right is JsonValue rightValue)
        {
            var kind = leftValue.GetValueKind();
            if (kind != rightValue.GetValueKind())
            {
                return false;
            }
            return kind switch
            {
                JsonValueKind.True => leftValue.GetValue<bool>() == rightValue.GetValue<bool>(),
                JsonValueKind.False => leftValue.GetValue<bool>() == rightValue.GetValue<bool>(),
                JsonValueKind.String => string.Equals(leftValue.GetValue<string>(), rightValue.GetValue<string>(),
                    StringComparison.Ordinal),
                JsonValueKind.Number => decimal.Parse(leftValue.ToJsonString(), CultureInfo.InvariantCulture)
                                        == decimal.Parse(rightValue.ToJsonString(), CultureInfo.InvariantCulture),
                _ => true
            };
        }
        return false;
    }

    private static string PropertyPath(string parent, string property)
        => IdentifierPattern.IsMatch(property)
            ? $"{parent}.{property}"
            : $"{parent}['{property.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal)}']";

    private static JsonElement? ToElement(JsonNode? node)
        => node is null ? null : JsonSerializer.SerializeToElement(node, JsonOptions);
}
