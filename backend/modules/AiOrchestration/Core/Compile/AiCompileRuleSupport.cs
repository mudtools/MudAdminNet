using System.Text.Json;
using System.Text.RegularExpressions;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Components;
using MudAdmin.Modules.AiOrchestration.Components.Nodes.Gates;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Modules.AiOrchestration.Compile;

/// <summary>
/// 编译规则共享判据：保留常量、问题构造与 inputMap 读取，避免各规则各自复制一套口径。
/// </summary>
internal static class AiCompileRuleSupport
{
    /// <summary>节点 id 标识约束（字母/下划线开头的 1~64 位标识）。</summary>
    public static readonly Regex NodeIdPattern = ValidationPatterns.Identifier64();

    /// <summary>变量声明合法类型。</summary>
    public static readonly HashSet<string> VariableTypes =
        new(StringComparer.Ordinal) { "string", "number", "boolean", "json" };

    /// <summary>表达式/模板保留根（系统内置上下文，无需声明）。</summary>
    public static readonly HashSet<string> ReservedRoots =
        new(StringComparer.Ordinal) { "sys", "env", "item", "index", "now" };

    /// <summary>子图宏类型：自身是普通拓扑节点，子节点经 parentId 折叠到宏作用域。</summary>
    public static readonly HashSet<string> MacroTypes =
        new(StringComparer.Ordinal) { AiNodeTypes.Loop, AiNodeTypes.Parallel };

    /// <summary>需要显式声明数据来源的节点类型（多上游且无 dataFrom/inputMap 时拒绝）。</summary>
    public static readonly HashSet<string> DataConsumingTypes =
        new(StringComparer.Ordinal)
        {
            AiNodeTypes.Llm, AiNodeTypes.Agent, AiNodeTypes.Retrieval, AiNodeTypes.Tool,
            AiNodeTypes.Message, AiNodeTypes.Approval, AiNodeTypes.UserFillUp
        };

    /// <summary>构造统一问题的工厂（字段与错误码口径集中于此）。</summary>
    public static AiOrchestrationCompileIssue Issue(string nodeId, string field, string code, string message)
        => new(nodeId ?? string.Empty, field, code, message);

    /// <summary>paramSchema 问题码 → 编译错误码映射。</summary>
    public static string MapParamCode(string code) => code switch
    {
        AiNodeParamIssueCodes.Required => AiWorkflowCompileCodes.NodeParamRequired,
        AiNodeParamIssueCodes.Unknown => AiWorkflowCompileCodes.NodeParamUnknown,
        AiNodeParamIssueCodes.Type => AiWorkflowCompileCodes.NodeParamType,
        _ => AiWorkflowCompileCodes.NodeParamRange
    };

    /// <summary>读取节点 <c>params.inputMap</c> 的别名集合；非对象或空对象按未声明处理。</summary>
    public static HashSet<string> InputMapAliases(AiCompiledNode node)
    {
        var aliases = new HashSet<string>(StringComparer.Ordinal);
        var mapJson = AiNodeParams.ObjectJsonParam(node, "inputMap");
        if (string.IsNullOrEmpty(mapJson))
        {
            return aliases;
        }

        using var document = JsonDocument.Parse(mapJson);
        foreach (var entry in document.RootElement.EnumerateObject())
        {
            aliases.Add(entry.Name);
        }

        return aliases;
    }

    /// <summary>读取 <c>inputMap</c> 的「别名 → 上游 nodeId」条目（值非字符串的条目被忽略）。</summary>
    public static IEnumerable<(string Alias, string Upstream)> InputMapEntries(AiCompiledNode node)
    {
        var mapJson = AiNodeParams.ObjectJsonParam(node, "inputMap");
        if (string.IsNullOrEmpty(mapJson))
        {
            yield break;
        }

        using var document = JsonDocument.Parse(mapJson);
        foreach (var entry in document.RootElement.Clone().EnumerateObject())
        {
            if (entry.Value.ValueKind == JsonValueKind.String)
            {
                yield return (entry.Name, entry.Value.GetString() ?? string.Empty);
            }
        }
    }

    /// <summary>构造节点级模板根集合：在全局根之上追加本节点 inputMap 声明的别名。</summary>
    public static IReadOnlySet<string> WithInputMapRoots(AiCompiledNode node, IReadOnlySet<string> allowedRoots)
    {
        var aliases = InputMapAliases(node);
        if (aliases.Count == 0)
        {
            return allowedRoots;
        }

        var roots = new HashSet<string>(allowedRoots, StringComparer.Ordinal);
        foreach (var alias in aliases)
        {
            roots.Add(alias);
        }

        return roots;
    }

    /// <summary>变量初始值类型与声明类型一致性。</summary>
    public static bool VariableValueTypeMatches(string type, JsonElement value) => type switch
    {
        "string" => value.ValueKind == JsonValueKind.String,
        "number" => value.ValueKind == JsonValueKind.Number,
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        _ => true
    };
}
