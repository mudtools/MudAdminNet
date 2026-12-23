using System.Text.Json;

using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.AI.Usage;

/// <summary>
/// 上下文分类 token 估算：按当轮拼装的消息分段与工具 Schema 统计 6 类占用，并负责落库快照 JSON 的读写。
/// 非文本内容（如图片二进制）不计入，多步工具循环的中间返回不在估算范围内。
/// </summary>
internal static class AiContextBreakdownCalculator
{
    private const string McpPrefix = "mcp:";
    private const string SkillPrefix = "skill:";
    private const int MaxJsonChars = 2000;

    private static readonly string[] Order =
    [
        AiContextUsageCategoryKeys.SystemPrompt,
        AiContextUsageCategoryKeys.Knowledge,
        AiContextUsageCategoryKeys.Tools,
        AiContextUsageCategoryKeys.Mcp,
        AiContextUsageCategoryKeys.Skills,
        AiContextUsageCategoryKeys.Messages
    ];

    /// <summary>构建固定 6 类顺序的快照 JSON：消息前 knowledgeCount+memoryCount 条归知识与记忆，其余归对话消息。</summary>
    public static string BuildJson(IAiTokenCounter tokenCounter, string? instructions,
        IReadOnlyList<ChatMessage> messages, int knowledgeCount, int memoryCount,
        IReadOnlyList<AITool> tools, IReadOnlyList<string> toolKeys)
    {
        var toolTokens = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            [AiContextUsageCategoryKeys.Tools] = 0,
            [AiContextUsageCategoryKeys.Mcp] = 0,
            [AiContextUsageCategoryKeys.Skills] = 0
        };
        for (var i = 0; i < tools.Count; i++)
        {
            if (tools[i] is not AIFunction function)
            {
                continue;
            }

            var key = i < toolKeys.Count ? toolKeys[i] : string.Empty;
            var bucket = ResolveToolCategory(key);
            var schemaJson = JsonSerializer.Serialize(new
            {
                name = function.Name,
                description = function.Description,
                parameters = function.JsonSchema
            }, JsonDefaults.Web);
            toolTokens[bucket] += tokenCounter.Count(schemaJson);
        }

        var knowledgeEnd = Math.Clamp(knowledgeCount, 0, messages.Count);
        var memoryEnd = Math.Clamp(knowledgeEnd + memoryCount, knowledgeEnd, messages.Count);
        var items = new List<AiContextUsageCategory>(Order.Length)
        {
            new(AiContextUsageCategoryKeys.SystemPrompt, tokenCounter.Count(instructions ?? string.Empty)),
            new(AiContextUsageCategoryKeys.Knowledge, SumTokens(tokenCounter, messages, 0, memoryEnd)),
            new(AiContextUsageCategoryKeys.Tools, toolTokens[AiContextUsageCategoryKeys.Tools]),
            new(AiContextUsageCategoryKeys.Mcp, toolTokens[AiContextUsageCategoryKeys.Mcp]),
            new(AiContextUsageCategoryKeys.Skills, toolTokens[AiContextUsageCategoryKeys.Skills]),
            new(AiContextUsageCategoryKeys.Messages, SumTokens(tokenCounter, messages, memoryEnd, messages.Count))
        };
        return JsonSerializer.Serialize(items, JsonDefaults.Web);
    }

    /// <summary>解析快照 JSON：空白、超长、损坏或不含已知分类时返回 null，由调用方走回退口径。</summary>
    public static IReadOnlyList<AiContextUsageCategory>? ParseJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxJsonChars)
        {
            return null;
        }

        List<AiContextUsageCategory>? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<List<AiContextUsageCategory>>(json, JsonDefaults.Web);
        }
        catch (JsonException)
        {
            return null;
        }

        if (parsed is null || parsed.Count == 0)
        {
            return null;
        }

        var sums = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in parsed)
        {
            if (item is null || !Order.Contains(item.Key, StringComparer.Ordinal))
            {
                continue;
            }

            sums[item.Key] = sums.GetValueOrDefault(item.Key) + Math.Max(0, item.Tokens);
        }

        if (sums.Count == 0)
        {
            return null;
        }

        return Order.Where(sums.ContainsKey).Select(key => new AiContextUsageCategory(key, sums[key])).ToArray();
    }

    private static string ResolveToolCategory(string toolKey)
    {
        if (toolKey.StartsWith(McpPrefix, StringComparison.Ordinal))
        {
            return AiContextUsageCategoryKeys.Mcp;
        }

        return toolKey.StartsWith(SkillPrefix, StringComparison.Ordinal)
            ? AiContextUsageCategoryKeys.Skills
            : AiContextUsageCategoryKeys.Tools;
    }

    private static int SumTokens(IAiTokenCounter tokenCounter, IReadOnlyList<ChatMessage> messages,
        int startInclusive, int endExclusive)
    {
        var sum = 0;
        for (var i = startInclusive; i < endExclusive; i++)
        {
            sum += tokenCounter.Count(messages[i].Text);
        }
        return sum;
    }
}
