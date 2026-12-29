using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.AI.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.Persistence.FreeSql.ReadModels.System;

namespace MudAdmin.Persistence.FreeSql;

/// <summary>AI 资产独立装配入口，避免改动中央 Persistence 注册文件。</summary>
public static partial class AiAssetServiceCollectionExtensions
{
    public static IServiceCollection AddMudAdminAiAssets(this IServiceCollection services,
        AiAssetSeedBundle builtInSeeds)
    {
        services.TryAddScoped<ISysAiPromptRepository, SysAiPromptRepository>();
        // 版本历史（只追加）与引用读模型（解析配置 JSON 的派生视图，不建关系表）
        services.TryAddScoped<ISysAiPromptVersionRepository, SysAiPromptVersionRepository>();
        services.TryAddScoped<IAiPromptReferenceReader, AiPromptReferenceReader>();
        services.TryAddScoped<ISysAiAgentRepository, SysAiAgentRepository>();
        services.TryAddScoped<IAiAgentKnowledgeStore, AiAgentKnowledgeStore>();
        services.TryAddScoped<ISysAiMcpServerRepository, SysAiMcpServerRepository>();
        services.TryAddScoped<IAiAgentMcpStore, AiAgentMcpStore>();
        // 覆盖应用层的 Null 占位：RemoveAll 保证单一有效描述符，不依赖注册顺序
        services.RemoveAll<IAiAgentSubAgentStore>();
        services.AddScoped<IAiAgentSubAgentStore, AiAgentSubAgentStore>();
        // 技能：资产/版本仓储 + 引用关系 + 运行时目录（运行时按版本 ID 读取启用正文）
        services.TryAddScoped<ISysAiSkillRepository, SysAiSkillRepository>();
        services.TryAddScoped<ISysAiSkillVersionRepository, SysAiSkillVersionRepository>();
        services.RemoveAll<IAiAgentSkillStore>();
        services.AddScoped<IAiAgentSkillStore, AiAgentSkillStore>();
        services.TryAddScoped<IAiSkillCatalog, AiSkillCatalog>();
        // 参数化变量的登录态身份取值（昵称 / 部门名），未装配时技能占位符保留原样
        services.TryAddScoped<IAiSkillUserDirectory, AiSkillUserDirectory>();
        // 技能运行事件埋点（装载/裁剪/引导工具归因），写失败只告警
        services.TryAddScoped<IAiSkillEventRecorder, AiSkillEventStore>();
        services.TryAddScoped<IAiMcpServerDirectory, AiMcpServerDirectory>();
        services.TryAddScoped<IMcpServerProbe, UnavailableMcpServerProbe>();
        // 模型模板预设目录（模型页快速填充的后端真源）
        services.TryAddScoped<ISysAiProviderModelPresetRepository, SysAiProviderModelPresetRepository>();
        services.TryAddScoped<IAiAgentRuntimeReader, AiAgentRuntimeReader>();
        services.TryAddScoped<IAiAgentVersionDirectory, AiAgentVersionDirectory>();
        // 用户长期记忆（sys_ai_agent_memory）
        services.TryAddScoped<IAiAgentMemoryStore, AiAgentMemoryStore>();
        // Text2SQL 数据源与只读查询：实现位于本工程，Ai 适配器只消费端口
        services.TryAddScoped<IAiDataSourceRepository, AiDataSourceRepository>();
        services.TryAddScoped<IAiSqlQueryService, AiSqlQueryService>();
        services.TryAddScoped<AiAssetSeedService>();
        services.TryAddSingleton(builtInSeeds);
        return services;
    }

    private sealed class UnavailableMcpServerProbe : IMcpServerProbe
    {
        public ValueTask<SysAiMcpServerProbeVo> ProbeAsync(SysAiMcpServerProbeBo body,
            CancellationToken ct = default)
            => ValueTask.FromResult(new SysAiMcpServerProbeVo
            {
                Connected = false,
                ErrorMessage = "当前宿主未启用 MCP 连接探针"
            });
    }
}
