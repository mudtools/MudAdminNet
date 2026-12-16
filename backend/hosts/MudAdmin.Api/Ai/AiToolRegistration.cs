using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Ai;
using MudAdmin.Ai.Tools;
using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Api.Ai;

/// <summary>
/// AI 工具注册（Microsoft.Extensions.AI 的 <see cref="AIFunction"/>）：
/// Agent 侧的 <c>ChatOptions.Tools</c> 直接使用这些函数；MCP 侧用同一 <see cref="IAiToolService"/>
/// 包装成 McpServerTool，保证两条通道的工具语义一致。
/// </summary>
public static class AiToolRegistration
{
    /// <summary>注册内置 AIFunction（作用域内解析工具服务，保证拿到当前请求用户）</summary>
    public static IServiceCollection AddMudAdminAiTools(this IServiceCollection services)
    {
        services.AddScoped<AIFunction>(provider =>
            CreateCurrentUserFunction(provider.GetRequiredService<IAiToolService>()));
        services.AddScoped<AIFunction>(provider =>
            CreateServerTimeFunction(provider.GetRequiredService<IAiToolService>()));
        return services;
    }

    /// <summary>按指定用户上下文构建内置工具，供跨请求 MCP 会话显式绑定用户。</summary>
    public static AIFunction[] CreateFunctions(IAiToolService tools)
        => [CreateCurrentUserFunction(tools), CreateServerTimeFunction(tools)];

    private static AIFunction CreateCurrentUserFunction(IAiToolService tools)
        => AIFunctionFactory.Create((Func<string>)tools.GetCurrentUserJson, AiToolCatalog.CurrentUserToolName,
            "获取当前登录用户信息（用户id、用户名、昵称、部门id）");

    private static AIFunction CreateServerTimeFunction(IAiToolService tools)
        => AIFunctionFactory.Create((Func<string>)tools.GetServerTimeJson, AiToolCatalog.ServerTimeToolName,
            "获取服务端当前时间（ISO 8601 与时区偏移）");
}
