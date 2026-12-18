using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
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
        // AddScoped（而非 TryAdd）：Application 层可能已注册空实现，追加后单注入解析取本真实实现
        services.AddScoped<IAiAgentSubAgentStore, AiAgentSubAgentStore>();
        // 技能：资产/版本仓储 + 引用关系 + 运行时目录（运行时按版本 ID 读取启用正文）
        services.TryAddScoped<ISysAiSkillRepository, SysAiSkillRepository>();
        services.TryAddScoped<ISysAiSkillVersionRepository, SysAiSkillVersionRepository>();
        services.AddScoped<IAiAgentSkillStore, AiAgentSkillStore>();
        services.TryAddScoped<IAiSkillCatalog, AiSkillCatalog>();
        services.TryAddScoped<IAiMcpServerDirectory, AiMcpServerDirectory>();
        services.TryAddScoped<IMcpServerProbe, UnavailableMcpServerProbe>();
        // 模型模板预设目录（模型页快速填充的后端真源）
        services.TryAddScoped<ISysAiProviderModelPresetRepository, SysAiProviderModelPresetRepository>();
        services.TryAddScoped<IAiAgentRuntimeReader, AiAgentRuntimeReader>();
        services.TryAddScoped<IAiAgentVersionDirectory, AiAgentVersionDirectory>();
        // 用户长期记忆（sys_ai_agent_memory）
        services.TryAddScoped<IAiAgentMemoryStore, AiAgentMemoryStore>();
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
