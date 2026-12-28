using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.AI.Tools;

using MudAdmin.AI.Tools.Sources;
namespace MudAdmin.UnitTests.Ai;

/// <summary>测试用工具来源：只承载给定函数，不模拟授权/预算（目录本身已有独立测试）。</summary>
internal sealed class StubToolSource(IReadOnlyList<AIFunction>? functions = null) : IAiToolSource
{
    public string Key => "stub";

    public Task<IReadOnlyList<AiToolFunction>> GetFunctionsAsync(AiToolSourceContext context,
        CancellationToken ct)
    {
        // 与真实内置来源同口径：快照 ToolNames 为 null 时全量，空名单时不挂载
        var selectedNames = context.Skills?.ToolNames;
        var items = (functions ?? [])
            .Where(function => selectedNames is null || selectedNames.Contains(function.Name))
            .Select(function => new AiToolFunction(
                new AiToolDescriptor(function.Name, function.Name, function.Description ?? string.Empty,
                    "内置", AiToolKeys.Builtin(function.Name), false,
                    AiToolWriteNames.Names.Contains(function.Name)
                        ? AiToolCapability.WritesFiles
                        : AiToolCapability.ReadOnly),
                function))
            .ToList();
        return Task.FromResult<IReadOnlyList<AiToolFunction>>(items);
    }
}

/// <summary>测试用 MCP 来源：按服务 ID 产出同名工具的独立授权键。</summary>
internal sealed class StubMcpToolSource(string serverId, AIFunction function) : IAiToolSource
{
    public string Key => "mcp";

    public Task<IReadOnlyList<AiToolFunction>> GetFunctionsAsync(AiToolSourceContext context,
        CancellationToken ct)
    {
        // 与真实 MCP 来源同口径：授权页列举（无快照）全量产出；运行期快照未引用本服务时不产出
        if (context.Skills is not null
            && !(context.Skills.McpServerIds is { Count: > 0 }
                && context.Skills.McpServerIds.Contains(serverId)))
        {
            return Task.FromResult<IReadOnlyList<AiToolFunction>>([]);
        }

        var item = new AiToolFunction(
            new AiToolDescriptor(function.Name, function.Name, function.Description ?? string.Empty,
                "MCP", AiToolKeys.Mcp(serverId, function.Name), true),
            function);
        return Task.FromResult<IReadOnlyList<AiToolFunction>>([item]);
    }
}
