using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Ai.Runtime;

/// <summary>
/// MCP 客户端缓存为单例，而数据库服务目录端口是 Scoped：刷新外部工具清单时显式开作用域读取一次。
/// 这是适配器内唯一保留的容器边界，对话编排与工具来源不得经由它解析自身依赖。
/// </summary>
internal static class AiMcpDirectoryLookup
{
    public static async Task<IReadOnlyList<AiMcpServerConnection>> ListEnabledAsync(
        IServiceScopeFactory scopeFactory,
        CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var directory = scope.ServiceProvider.GetRequiredService<IAiMcpServerDirectory>();
        return await directory.ListEnabledAsync(ct).ConfigureAwait(false);
    }
}
