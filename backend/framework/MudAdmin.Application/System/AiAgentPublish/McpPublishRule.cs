using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Application.System;

using MudAdmin.Application.Ai.Ports;
namespace MudAdmin.Application.System;

/// <summary>MCP 服务引用校验：模块目录缺失或引用了不存在/未启用的服务时阻断。</summary>
internal sealed class McpPublishRule(
    IAiAgentMcpStore mcpStore,
    IEnumerable<IAiMcpServerDirectory> mcpServerDirectories) : IAiAgentPublishRule
{
    private readonly IAiMcpServerDirectory? _mcpServerDirectory =
        AiCapabilityResolver.SingleOrNone(mcpServerDirectories, "MCP 服务目录");

    public async Task<AiAgentPublishRuleResult> EvaluateAsync(AiAgentPublishContext context, CancellationToken ct)
    {
        var issues = new List<AiAgentPublishIssue>();
        var serverIds = await mcpStore.GetServerIdsAsync(context.Version.Id, ct);
        if (serverIds.Count == 0)
        {
            return AiAgentPublishRuleResult.Empty;
        }

        var mcpServerDirectory = _mcpServerDirectory;
        if (mcpServerDirectory is null)
        {
            issues.Add(AiAgentPublishIssues.Blocking("mcp_module_missing",
                "MCP 服务模块未启用，无法发布绑定了 MCP 服务的智能体"));
            return AiAgentPublishRuleResult.WithIssues(issues);
        }

        var enabled = (await mcpServerDirectory.ListEnabledAsync(ct)).Select(server => server.Id).ToHashSet();
        var unavailable = serverIds.Where(id => !enabled.Contains(id)).ToArray();
        if (unavailable.Length > 0)
        {
            issues.Add(AiAgentPublishIssues.Blocking("mcp_unavailable",
                $"MCP 服务不存在或已停用：{string.Join("、", unavailable)}"));
        }
        return AiAgentPublishRuleResult.WithIssues(issues);
    }
}
