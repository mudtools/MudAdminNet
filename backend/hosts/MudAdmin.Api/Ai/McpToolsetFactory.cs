using Microsoft.Extensions.AI;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.AI;
using MudAdmin.Api.Contracts.Models;

namespace MudAdmin.Api.Ai;

/// <summary>
/// MCP 工具集装配：把 Api 注册的 <see cref="AIFunction"/>（与 Agent 同一批）转成 <see cref="McpServerTool"/>。
/// 为什么在每次请求装配：MCP 传输在 SDK 的后台循环里处理消息，有状态会话由 McpSessionStore
/// 使用独立作用域构建并持有工具，无状态请求则使用当前请求作用域；工具委托只依赖当前用户上下文与时钟。
/// 约束：新增工具必须是「无状态、无 IDisposable 依赖」的只读查询；有状态工具应改为按请求重建工具集。
/// </summary>
public sealed class McpToolsetFactory
{
    /// <summary>服务名</summary>
    public const string ServerName = "mudadmin-net";

    /// <summary>服务版本</summary>
    public const string ServerVersion = "1.0.0";

    /// <summary>用给定作用域和登录用户构建 MCP 选项</summary>
    public McpServerOptions Create(IServiceProvider services, LoginUser user)
    {
        var toolService = new AiToolService(new SessionCurrentUser(user), services.GetRequiredService<TimeProvider>());
        var tools = new McpServerPrimitiveCollection<McpServerTool>();
        foreach (var function in AiToolRegistration.CreateFunctions(toolService))
        {
            tools.Add(McpServerTool.Create(function, new McpServerToolCreateOptions
            {
                Name = function.Name,
                Description = function.Description,
            }));
        }

        return new McpServerOptions
        {
            ServerInfo = new Implementation { Name = ServerName, Version = ServerVersion },
            Capabilities = new ServerCapabilities
            {
                Tools = new ToolsCapability { ListChanged = false }
            },
            ToolCollection = tools,
        };
    }

    private sealed class SessionCurrentUser(LoginUser loginUser) : ICurrentUser
    {
        public LoginUser LoginUser { get; } = loginUser;
    }
}
