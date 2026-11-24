using MudAdmin.Ai;
using MudAdmin.Ai.Workflow;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Ai;

/// <summary>
/// AI 适配器装配：模型清单/运行时、MCP 工具、Agent 会话与两个聊天端口。
/// </summary>
public static class AiServiceCollectionExtensions
{
    public static IServiceCollection AddMudAdminAi(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<AiOptions>(configuration.GetSection(AiOptions.SectionName));
        services.AddSingleton<IAiChatClientProvider, OpenAiChatClientProvider>();
        // 模型清单：Singleton（快照跨请求复用）+ 端口转发，便于失效服务/命令共用同一实例
        services.AddSingleton<AiModelRegistry>();
        services.AddSingleton<IAiModelRegistry>(provider => provider.GetRequiredService<AiModelRegistry>());
        // 跨实例失效订阅只由 Web 宿主挂载（AddMudAdminAiModelInvalidation）：
        // 执行端不处理 AI 会话，不必为 ai:model:changed 维持无谓的 Redis 订阅
        // 管理端连通性测试（复用同一 IChatClient 管道）
        services.AddScoped<IAiModelProbe, AiModelProbe>();
        // 用量/偏好（sys_ai_usage / sys_ai_user_pref）的实现随 Persistence.FreeSql，由组合根统一注册
        services.AddScoped<IAiToolService, AiToolService>();
        // 外部 MCP 工具（MCP 客户端）：未配置 Ai:McpServers 时零开销；连接失败只告警
        services.AddHttpClient(McpClientToolSource.HttpClientName,
            client => client.Timeout = TimeSpan.FromSeconds(30));
        services.AddSingleton<IMcpClientToolSource, McpClientToolSource>();
        // 同一个 Agent/会话实现同时暴露非流式与流式两个端口（共享 ai:session:{userId}:{sessionId} 快照）
        services.AddScoped<MafAiChatClient>();
        services.AddScoped<IAiChatClient>(provider => provider.GetRequiredService<MafAiChatClient>());
        services.AddScoped<IAiChatStreamClient>(provider => provider.GetRequiredService<MafAiChatClient>());
        // 运行时信息（/ai/config）与会话清理（DELETE /ai/session/{id}）
        services.AddScoped<IAiRuntimeInfoProvider, AiRuntimeInfoProvider>();
        services.AddScoped<IAiSessionStore, AiSessionStore>();
        // 工作流表单结构生成（设计器「AI 生成」）：复用对话端口，只产出 JSON 文本
        services.AddScoped<IFormSchemaGenerator, WorkflowFormSchemaGenerator>();

        return services;
    }

    /// <summary>
    /// 模型清单跨实例失效订阅（订阅 <c>ai:model:changed</c>，Redis 不可用时只告警并退化为快照 TTL 收敛）。
    /// 仅 Web 宿主需要：执行端不处理 AI 会话，注册后只会多一个无用的订阅。
    /// </summary>
    public static IServiceCollection AddMudAdminAiModelInvalidation(this IServiceCollection services)
        => services.AddHostedService<AiModelInvalidationService>();
}
