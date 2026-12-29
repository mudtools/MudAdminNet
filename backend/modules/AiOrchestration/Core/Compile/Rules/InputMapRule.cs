using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Modules.AiOrchestration.Compile.Rules;

/// <summary>
/// inputMap 规则：全节点校验别名格式/保留根冲突与非直接上游引用（含单入边与非消费型节点）。
/// </summary>
internal sealed class InputMapRule : IAiCompileRule
{
    /// <inheritdoc />
    public void Validate(CompileContext context)
    {
        foreach (var node in context.Nodes.Values)
        {
            var mapJson = AiNodeParams.ObjectJsonParam(node, "inputMap");
            if (string.IsNullOrEmpty(mapJson))
            {
                continue;
            }

            using var document = JsonDocument.Parse(mapJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var directUpstreams = new HashSet<string>(
                context.Edges.Where(edge => string.Equals(edge.To, node.NodeId, StringComparison.Ordinal))
                    .Select(static edge => edge.From),
                StringComparer.Ordinal);
            var badAliasReported = false;
            var unknownUpstreamReported = false;
            foreach (var entry in document.RootElement.EnumerateObject())
            {
                if ((!AiCompileRuleSupport.NodeIdPattern.IsMatch(entry.Name)
                     || AiCompileRuleSupport.ReservedRoots.Contains(entry.Name)) && !badAliasReported)
                {
                    badAliasReported = true;
                    context.Issues.Add(context.Issue(node.NodeId, "params.inputMap", AiWorkflowCompileCodes.DataFromConflict,
                        $"inputMap 别名非法或与保留根冲突：{entry.Name}"));
                }

                var upstream = entry.Value.ValueKind == JsonValueKind.String ? entry.Value.GetString() : null;
                if ((upstream is null || !directUpstreams.Contains(upstream)) && !unknownUpstreamReported)
                {
                    unknownUpstreamReported = true;
                    context.Issues.Add(context.Issue(node.NodeId, "params.inputMap", AiWorkflowCompileCodes.DataFromUnknown,
                        $"inputMap 指向的上游不在该节点直接入边集合中：{upstream ?? entry.Value.GetRawText()}"));
                }
            }
        }
    }
}
