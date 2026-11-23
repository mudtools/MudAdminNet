using Microsoft.Extensions.AI;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace MudAdmin.Api.Ai;

/// <summary>
/// MCP 工具集装配：把 Api 注册的 <see cref="AIFunction"/>（与 Agent 同一批）转成 <see cref="McpServerTool"/>。
/// 为什么在**每次请求**装配：MCP 传输在 SDK 的后台循环里处理消息，无法可靠复用某个请求的 Scoped 容器；
/// 直接让工具委托捕获已构建的 AIFunction（其内部服务均为无状态：AsyncLocal 用户 + TimeProvider），
/// 既避免作用域被释放，也保证每条通道的工具语义完全一致。
/// 约束：新增工具必须是「无状态、无 IDisposable 依赖」的只读查询；有状态工具应改为按请求重建工具集。
/// </summary>
public sealed class McpToolsetFactory
{
    /// <summary>服务名</summary>
    public const string ServerName = "mudadmin-net";

    /// <summary>服务版本</summary>
    public const string ServerVersion = "1.0.0";

    /// <summary>用当前请求作用域内的 AIFunction 构建 MCP 选项</summary>
    public McpServerOptions Create(IServiceProvider services)
    {
        var tools = new McpServerPrimitiveCollection<McpServerTool>();
        foreach (var function in services.GetServices<AIFunction>())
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
}
