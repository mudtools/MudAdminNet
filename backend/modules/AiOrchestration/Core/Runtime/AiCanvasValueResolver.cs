using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Expressions;
using System.Text.Json;

namespace MudAdmin.Modules.AiOrchestration.Runtime;

/// <summary>
/// 画布取值解析：把条件表达式与模板中的变量路径（如 <c>begin.query</c>、<c>llm_1.content</c>）
/// 映射为 CLR 值。保留根 <c>sys/now/env/item/index</c> 先行返回，其余先查节点输出
/// （含 <c>citations/toolCalls</c> 列表字段），再回退变量表；无法解析时返回 null（条件模式已在编译期拒绝）。
/// </summary>
internal static class AiCanvasValueResolver
{
    /// <summary>
    /// 解析变量路径；无法解析时返回 null。<paramref name="aliasOutputs"/> 为节点 inputMap 声明的
    /// 「别名 → 上游输出」视图，仅本节点可见，优先于画布输出与变量表。
    /// </summary>
    public static object? Resolve(AiCanvasState canvas, AiWorkflowRunContext run, AiVariablePathNode path,
        IReadOnlyDictionary<string, AiNodeOutput>? aliasOutputs = null)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(run);

        // 无选择器：只允许全局变量裸引用（如 {{who}}）；节点输出必须显式字段（如 {{m1.content}}）。
        // 宏作用域（item/index）同样支持裸引用，供子图模板 {{item}} 直接使用。
        if (path.Selectors.Count == 0)
        {
            if (canvas.GetVariable(path.Root) is { } bare)
            {
                return ToClr(bare);
            }

            return canvas.GetScope(path.Root) is { } scoped ? ToClr(scoped) : null;
        }

        var root = path.Root;
        if (string.Equals(root, "sys", StringComparison.Ordinal))
        {
            return SelectFromDictionary(SystemRoot(canvas, run), path.Selectors, 0);
        }

        if (string.Equals(root, "now", StringComparison.Ordinal))
        {
            return SelectFromDictionary(ClockRoot(run.Clock), path.Selectors, 0);
        }

        // env 暂不开放（保留根）；item/index 由 Loop/Parallel 宏在执行期注入画布作用域。
        if (string.Equals(root, "env", StringComparison.Ordinal))
        {
            return null;
        }

        if (string.Equals(root, "item", StringComparison.Ordinal)
            || string.Equals(root, "index", StringComparison.Ordinal))
        {
            var scoped = canvas.GetScope(root);
            return scoped is { } element ? ToClr(element) : null;
        }

        // 节点 inputMap 别名优先于画布输出：仅声明该别名的节点能解析到（编译期已按节点白名单校验）。
        if (aliasOutputs is not null && aliasOutputs.TryGetValue(root, out var aliased))
        {
            return SelectFromDictionary(OutputRoot(aliased), path.Selectors, 0);
        }

        // 画布输出以 nodeId 原样存储（检查点直读同名键），表达式根即 nodeId。
        if (canvas.Outputs.TryGetValue(root, out var output))
        {
            return SelectFromDictionary(OutputRoot(output), path.Selectors, 0);
        }

        var variable = canvas.GetVariable(root);
        if (variable is { } value)
        {
            return SelectMember(ToClr(value), path.Selectors, 0);
        }

        return null;
    }

    internal static string OutputKey(string nodeId) => nodeId;

    private static object? AsClr(JsonElement? element) => element is { } value ? ToClr(value) : null;

    private static Dictionary<string, object?> SystemRoot(AiCanvasState canvas, AiWorkflowRunContext run)
    {
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["userId"] = AsClr(canvas.GetVariable("sys:userId")) ?? run.UserId,
            ["userName"] = AsClr(canvas.GetVariable("sys:userName")) as string ?? run.UserName,
            ["query"] = AsClr(canvas.GetVariable("sys:query")) as string ?? string.Empty,
            ["sessionId"] = AsClr(canvas.GetVariable("sys:sessionId")) as string ?? run.SessionId,
            ["runKey"] = run.RunKey,
            ["agentId"] = run.AgentId,
            ["agentVersionId"] = run.AgentVersionId,
            ["source"] = run.Source,
        };
    }

    private static Dictionary<string, object?> ClockRoot(TimeProvider clock)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["year"] = now.Year,
            ["month"] = now.Month,
            ["day"] = now.Day,
            ["hour"] = now.Hour,
            ["minute"] = now.Minute,
            ["second"] = now.Second,
        };
    }

    private static Dictionary<string, object?> OutputRoot(AiNodeOutput output)
    {
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["content"] = output.Content,
            ["modelKey"] = output.ModelKey,
            ["inputTokens"] = output.InputTokens,
            ["outputTokens"] = output.OutputTokens,
            ["citations"] = ToClrCitations(output.Citations),
            ["pendingAction"] = output.PendingAction is null
                ? null
                : new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["id"] = output.PendingAction.Id,
                    ["title"] = output.PendingAction.Title,
                    ["format"] = output.PendingAction.Format,
                    ["summary"] = output.PendingAction.Summary,
                    ["actionKind"] = output.PendingAction.ActionKind,
                    ["detailsJson"] = output.PendingAction.DetailsJson,
                    ["toolKey"] = output.PendingAction.ToolKey,
                },
            ["toolCalls"] = ToClrToolCalls(output.ToolCalls),
            ["terminal"] = output.Terminal,
        };
    }

    private static List<object?>? ToClrCitations(IReadOnlyList<AiChatCitation>? citations)
    {
        if (citations is not { Count: > 0 })
        {
            return null;
        }

        var result = new List<object?>(citations.Count);
        foreach (var citation in citations)
        {
            result.Add(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["knowledgeId"] = citation.KnowledgeId,
                ["knowledgeName"] = citation.KnowledgeName,
                ["documentId"] = citation.DocumentId,
                ["fileName"] = citation.FileName,
                ["chunkId"] = citation.ChunkId,
                ["chunkNo"] = citation.ChunkNo,
                ["snippet"] = citation.Snippet,
                ["score"] = citation.Score,
            });
        }

        return result;
    }

    private static List<object?>? ToClrToolCalls(IReadOnlyList<AiToolCallTrace>? toolCalls)
    {
        if (toolCalls is not { Count: > 0 })
        {
            return null;
        }

        var result = new List<object?>(toolCalls.Count);
        foreach (var trace in toolCalls)
        {
            result.Add(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["name"] = trace.Name,
                ["resultSummary"] = trace.ResultSummary,
                ["durationMs"] = trace.DurationMs,
            });
        }

        return result;
    }

    private static object? SelectFromDictionary(
        Dictionary<string, object?> source, IReadOnlyList<string> selectors, int offset)
    {
        if (!source.TryGetValue(selectors[offset], out var current))
        {
            return null;
        }

        return SelectMember(current, selectors, offset + 1);
    }

    private static object? SelectMember(object? current, IReadOnlyList<string> selectors, int offset)
    {
        for (var index = offset; index < selectors.Count; index++)
        {
            var key = selectors[index];
            if (current is IReadOnlyDictionary<string, object?> dictionary)
            {
                current = dictionary.TryGetValue(key, out var value) ? value : null;
            }
            else if (current is IReadOnlyList<object?> list
                && int.TryParse(key, out var position)
                && position >= 0
                && position < list.Count)
            {
                current = list[position];
            }
            else
            {
                current = null;
            }

            if (current is null)
            {
                return null;
            }
        }

        return current;
    }

    /// <summary>JsonElement → CLR（字典/列表/标量），供变量赋值与模板值使用。</summary>
    internal static object? ToClr(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.TryGetInt64(out var integer) ? integer : element.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Array => ToClrArray(element),
            JsonValueKind.Object => ToClrObject(element),
            _ => null,
        };
    }

    private static List<object?> ToClrArray(JsonElement element)
    {
        var items = new List<object?>(element.GetArrayLength());
        foreach (var item in element.EnumerateArray())
        {
            items.Add(ToClr(item));
        }

        return items;
    }

    private static Dictionary<string, object?> ToClrObject(JsonElement element)
    {
        var members = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            members[property.Name] = ToClr(property.Value);
        }

        return members;
    }
}
