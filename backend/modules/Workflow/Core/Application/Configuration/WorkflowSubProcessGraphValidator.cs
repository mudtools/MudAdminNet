using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Configuration;

/// <summary>
/// 子流程引用图校验（保存/导入期）：配置合法性 + 引用存在性 + 递归深度 + 成环。
/// 只用定义库做结构巡检（取各流程编码的最新版本），不要求子流程已发布（发布由运行期启动时校验）。
/// </summary>
public sealed class WorkflowSubProcessGraphValidator(IFlowDefinitionRepository definitions)
{
    /// <summary>子流程最大嵌套深度</summary>
    public const int MaxDepth = 5;

    private readonly Dictionary<string, IReadOnlyList<SubProcessReference>> cache = new(StringComparer.Ordinal);

    /// <summary>校验待保存定义的子流程引用；失败抛 <see cref="DomainException"/></summary>
    public async Task ValidateAsync(FlowDefinition definition, IReadOnlyList<FlowNode> nodes,
        CancellationToken ct = default)
    {
        var directReferences = Collect(nodes, definition.FlowCode);
        foreach (var reference in directReferences)
        {
            await WalkAsync(reference, 1, [definition.FlowCode], ct);
        }
    }

    private async Task WalkAsync(SubProcessReference reference, int depth, List<string> stack,
        CancellationToken ct)
    {
        if (depth > MaxDepth)
        {
            throw new DomainException(
                $"子流程引用层级超过 {MaxDepth} 层：{string.Join(" → ", stack.Append(reference.Code))}");
        }
        if (stack.Contains(reference.Code, StringComparer.Ordinal))
        {
            throw new DomainException(
                $"子流程引用成环：{string.Join(" → ", stack.Append(reference.Code))}");
        }

        var children = await LoadReferencesAsync(reference, ct);
        stack.Add(reference.Code);
        foreach (var child in children)
        {
            await WalkAsync(child, depth + 1, stack, ct);
        }
        stack.RemoveAt(stack.Count - 1);
    }

    private async Task<IReadOnlyList<SubProcessReference>> LoadReferencesAsync(SubProcessReference reference,
        CancellationToken ct)
    {
        if (cache.TryGetValue(reference.Code, out var cached))
        {
            return cached;
        }

        var versions = await definitions.GetByFlowCodeAsync(reference.Code, ct);
        var latest = versions.OrderByDescending(item => item.Id).FirstOrDefault()
                     ?? throw new DomainException(
                         $"子流程节点【{reference.Label}】引用的流程【{reference.Code}】不存在");
        var nodes = await definitions.GetNodesAsync(latest.Id, ct);
        var result = Collect(nodes, reference.Code);
        cache[reference.Code] = result;
        return result;
    }

    /// <summary>收集节点上的子流程引用并做单项配置校验（自身引用直接拒绝）</summary>
    private static List<SubProcessReference> Collect(IReadOnlyList<FlowNode> nodes, string ownerFlowCode)
    {
        var result = new List<SubProcessReference>();
        foreach (var node in nodes)
        {
            if (WorkflowSubProcessConfig.Parse(node) is not { } config)
            {
                continue;
            }

            var label = string.IsNullOrWhiteSpace(node.NodeName) ? node.NodeCode : node.NodeName!;
            config.Validate(label);
            if (string.Equals(config.DefinitionCode, ownerFlowCode, StringComparison.Ordinal))
            {
                throw new DomainException($"子流程节点【{label}】不能引用自身流程【{ownerFlowCode}】");
            }
            result.Add(new SubProcessReference(config.DefinitionCode, label));
        }
        return result;
    }

    private sealed record SubProcessReference(string Code, string Label);
}
