using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using MudAdmin.Api.Contracts.Ai;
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
        services.TryAddScoped<ISysAiAgentRepository, SysAiAgentRepository>();
        services.TryAddScoped<IAiAgentKnowledgeStore, AiAgentKnowledgeStore>();
        services.TryAddScoped<IAiAgentRuntimeReader, AiAgentRuntimeReader>();
        services.TryAddScoped<IAiAgentVersionDirectory, AiAgentVersionDirectory>();
        services.TryAddScoped<AiAssetSeedService>();
        services.TryAddSingleton(builtInSeeds);
        return services;
    }
}
