using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge;

public sealed class AiVectorStoreHealthCheck(
    IServiceScopeFactory scopeFactory,
    IOptions<AiVectorStoreOptions> options) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var provider = options.Value.Provider.ToUpperInvariant() switch
            {
                "BUILTIN" => AiVectorStoreOptions.BuiltIn,
                "PGVECTOR" => AiVectorStoreOptions.PgVector,
                "QDRANT" => AiVectorStoreOptions.Qdrant,
                _ => throw new InvalidOperationException("当前向量提供程序尚未装配")
            };
            using var scope = scopeFactory.CreateScope();
            var store = scope.ServiceProvider.GetRequiredKeyedService<IVectorStore>(provider);
            return await store.IsHealthyAsync(cancellationToken)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("向量存储不可用");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return HealthCheckResult.Unhealthy("向量存储不可用");
        }
    }
}
