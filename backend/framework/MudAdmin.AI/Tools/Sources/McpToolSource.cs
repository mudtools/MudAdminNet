using System.Reflection;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.AI;

namespace MudAdmin.AI.Tools.Sources;

/// <summary>
/// MCP 工具来源：按智能体快照声明的服务 ID 过滤；跨服务同名工具以运行期名隔离，
/// 授权键含服务 ID，避免跨服务授权互相影响。
/// </summary>
internal sealed class McpToolSource(IMcpClientToolSource mcpToolSource) : IAiToolSource
{
    public string Key => "mcp";

    public async Task<IReadOnlyList<AiToolFunction>> GetFunctionsAsync(AiToolSourceContext context,
        CancellationToken ct)
    {
        var items = new List<AiToolFunction>();
        foreach (var group in await mcpToolSource.GetToolsByServerAsync(ct))
        {
            // 授权页列举（无快照）按全量列出；运行期快照存在却未引用任何服务时不得回退为“全部服务可见”
            if (context.Skills is not null
                && !(context.Skills.McpServerIds is { Count: > 0 }
                    && context.Skills.McpServerIds.Contains(group.ServerId)))
            {
                continue;
            }

            foreach (var function in group.Tools)
            {
                items.Add(new AiToolFunction(
                    AiToolDescriptors.Mcp(group.ServerId, function) with
                    {
                        GroupKey = group.ServerId,
                        GroupName = string.IsNullOrWhiteSpace(group.ServerName)
                            ? $"MCP 服务 {group.ServerId}"
                            : group.ServerName,
                    },
                    new McpScopedFunction(function, group.ServerId)));
            }
        }

        return items;
    }

    /// <summary>运行期包装：把服务 ID 编进函数名，保证跨服务同名工具在模型侧唯一。</summary>
    private sealed class McpScopedFunction(AIFunction inner, string serverId) : AIFunction
    {
        private readonly string _runtimeName = $"mcp_{serverId}_{Convert.ToBase64String(
            Encoding.UTF8.GetBytes(inner.Name)).TrimEnd('=').Replace('+', '-').Replace('/', '_')}";

        public override string Name => _runtimeName;
        public override string Description => inner.Description;
        public override MethodInfo? UnderlyingMethod => inner.UnderlyingMethod;
        public override JsonSerializerOptions JsonSerializerOptions => inner.JsonSerializerOptions;
        public override JsonElement JsonSchema => inner.JsonSchema;
        public override JsonElement? ReturnJsonSchema => inner.ReturnJsonSchema;
        public override IReadOnlyDictionary<string, object?> AdditionalProperties => inner.AdditionalProperties;

        protected override ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments,
            CancellationToken cancellationToken)
            => inner.InvokeAsync(arguments, cancellationToken);
    }
}
