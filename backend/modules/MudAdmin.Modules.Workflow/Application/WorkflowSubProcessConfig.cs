using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>
/// 子流程节点配置（node.ext 读取）：
/// <c>SubProcessCode</c> 子流程编码、<c>SubProcessVersionPolicy</c>（latest/fixed）、
/// <c>SubProcessVersion</c>（fixed 时的版本号）、<c>SubProcessInput</c>（子变量=父变量）、
/// <c>SubProcessOutput</c>（父变量=子变量）、<c>SubProcessCompleteRatio</c>（0~1，默认 1）。
/// 属应用层装配（读节点配置 → 启动子实例），与事件配置同一容错口径：ext 非法视为未配置。
/// </summary>
public sealed record WorkflowSubProcessConfig(
    string DefinitionCode,
    string VersionPolicy,
    string? Version,
    string InputMapping,
    string OutputMapping,
    decimal CompleteRatio)
{
    /// <summary>最新已发布版本</summary>
    public const string VersionPolicyLatest = "latest";

    /// <summary>固定版本（必须配合 <c>SubProcessVersion</c>）</summary>
    public const string VersionPolicyFixed = "fixed";

    /// <summary>ext 编码</summary>
    public const string CodeKey = "SubProcessCode";

    /// <summary>版本策略编码</summary>
    public const string VersionPolicyKey = "SubProcessVersionPolicy";

    /// <summary>版本号编码</summary>
    public const string VersionKey = "SubProcessVersion";

    /// <summary>输入映射编码（子变量=父变量）</summary>
    public const string InputKey = "SubProcessInput";

    /// <summary>输出映射编码（父变量=子变量）</summary>
    public const string OutputKey = "SubProcessOutput";

    /// <summary>完成比例编码</summary>
    public const string CompleteRatioKey = "SubProcessCompleteRatio";

    /// <summary>解析子流程节点配置；非子流程节点返回 null</summary>
    public static WorkflowSubProcessConfig? Parse(FlowNode node)
    {
        if (!WorkflowNodeKindConfig.Parse(node).IsSubProcess)
        {
            return null;
        }

        var ext = WorkflowNodeEventConfig.ReadExt(node.Ext);
        var ratio = decimal.TryParse(ext.GetValueOrDefault(CompleteRatioKey), out var parsed) ? parsed : 1m;
        return new WorkflowSubProcessConfig(
            ext.GetValueOrDefault(CodeKey)?.Trim() ?? string.Empty,
            (ext.GetValueOrDefault(VersionPolicyKey)?.Trim() ?? VersionPolicyLatest).ToLowerInvariant(),
            ext.GetValueOrDefault(VersionKey)?.Trim(),
            ext.GetValueOrDefault(InputKey) ?? string.Empty,
            ext.GetValueOrDefault(OutputKey) ?? string.Empty,
            ratio);
    }

    /// <summary>配置合法性（保存/发布期与运行期共用；失败抛中文领域异常）</summary>
    public void Validate(string nodeLabel)
    {
        if (string.IsNullOrWhiteSpace(DefinitionCode))
        {
            throw new DomainException($"子流程节点【{nodeLabel}】必须配置子流程编码(SubProcessCode)");
        }
        if (VersionPolicy is not (VersionPolicyLatest or VersionPolicyFixed))
        {
            throw new DomainException($"子流程节点【{nodeLabel}】版本策略[{VersionPolicy}]无效，仅支持 latest / fixed");
        }
        if (VersionPolicy == VersionPolicyFixed && string.IsNullOrWhiteSpace(Version))
        {
            throw new DomainException($"子流程节点【{nodeLabel}】固定版本策略必须填写版本号(SubProcessVersion)");
        }
        if (CompleteRatio is <= 0 or > 1)
        {
            throw new DomainException($"子流程节点【{nodeLabel}】完成比例必须在 0~1 之间");
        }
        ValidateMapping(InputMapping, nodeLabel, "输入映射");
        ValidateMapping(OutputMapping, nodeLabel, "输出映射");
    }

    /// <summary>按输入映射构造子实例变量（子变量=父变量；源变量缺失时跳过）</summary>
    public Dictionary<string, object?> BuildInputVariables(IReadOnlyDictionary<string, object?> parentVariables)
    {
        var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (target, source) in ParseMapping(InputMapping))
        {
            if (parentVariables.TryGetValue(source, out var value))
            {
                result[target] = value;
            }
        }
        return result;
    }

    /// <summary>按输出映射把子实例变量写回父变量（父变量=子变量；子变量缺失时跳过）</summary>
    public void ApplyOutput(IDictionary<string, object?> parentVariables,
        IReadOnlyDictionary<string, object?> childVariables)
    {
        foreach (var (target, source) in ParseMapping(OutputMapping))
        {
            if (childVariables.TryGetValue(source, out var value))
            {
                parentVariables[target] = value;
            }
        }
    }

    /// <summary>解析 "左=右,左2=右2" 形式的映射；非法片段忽略</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> ParseMapping(string? mapping)
    {
        var result = new List<KeyValuePair<string, string>>();
        if (string.IsNullOrWhiteSpace(mapping))
        {
            return result;
        }

        foreach (var pair in mapping.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries
                                                    | StringSplitOptions.TrimEntries))
        {
            var index = pair.IndexOf('=');
            if (index <= 0 || index == pair.Length - 1)
            {
                continue;
            }
            var left = pair[..index].Trim();
            var right = pair[(index + 1)..].Trim();
            if (left.Length > 0 && right.Length > 0)
            {
                result.Add(new KeyValuePair<string, string>(left, right));
            }
        }
        return result;
    }

    private static void ValidateMapping(string mapping, string nodeLabel, string title)
    {
        if (string.IsNullOrWhiteSpace(mapping))
        {
            return;
        }

        var invalid = mapping.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(pair =>
            {
                var index = pair.IndexOf('=');
                return index <= 0 || index == pair.Length - 1;
            });
        if (invalid is not null)
        {
            throw new DomainException($"子流程节点【{nodeLabel}】{title}格式错误：{invalid}（应为 目标=来源）");
        }
    }
}
