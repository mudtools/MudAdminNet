using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Persistence.VectorStores;

public sealed class AiVectorStoreResolver(
    IOptions<AiVectorStoreOptions> options,
    IServiceProvider services) : IAiVectorStoreResolver
{
    public Task<IVectorStore> ResolveAsync(AiVectorTargetSnapshot target, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var provider = options.Value.Provider.ToUpperInvariant() switch
        {
            "BUILTIN" => AiVectorStoreOptions.BuiltIn,
            "PGVECTOR" => AiVectorStoreOptions.PgVector,
            "QDRANT" => AiVectorStoreOptions.Qdrant,
            _ => throw new InvalidOperationException("当前向量提供程序尚未装配")
        };
        if (!string.Equals(target.Provider, provider, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"向量提供程序 {target.Provider} 与部署配置不一致");
        }
        var store = services.GetRequiredKeyedService<IVectorStore>(provider);
        if (!string.Equals(store.Provider, target.Provider, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("向量提供程序装配结果与索引目标不一致");
        }
        return Task.FromResult(store);
    }
}
