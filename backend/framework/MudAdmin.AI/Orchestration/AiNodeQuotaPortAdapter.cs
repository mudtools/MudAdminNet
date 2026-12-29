using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.AI.Ports;
using MudAdmin.AI.Chat.Turns;

namespace MudAdmin.AI.Orchestration;

/// <summary>
/// 节点配额端口：一对一适配既有预扣/归还/结算三段式账本，禁止在节点侧另建本地预扣计数。
/// </summary>
internal sealed class AiNodeQuotaPortAdapter(
    IAiQuotaResolver quotaResolver,
    IAiQuotaReserver quotaReserver,
    IAiUsageStore usageStore,
    IAiModelRegistry modelRegistry,
    ICurrentUser currentUser) : IAiNodeQuotaPort
{
    private static int _sequence;

    /// <inheritdoc />
    public async Task<AiNodeQuotaLease?> ReserveAsync(AiNodeQuotaRequest request, CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? 0;
        var limit = await quotaResolver.ResolveAsync(Subject(userId), request.ModelKey, false, ct)
            .ConfigureAwait(false);
        var result = await quotaReserver.TryReserveAsync(userId, request.ModelKey, limit,
            request.EstimatedInputTokens, ct).ConfigureAwait(false);
        if (!result.Allowed)
        {
            return null;
        }

        var leaseId = $"{request.Call.RunId}:{request.Call.NodeId}:{Interlocked.Increment(ref _sequence)}";
        return new AiNodeQuotaLease(leaseId, request.ModelKey, request.EstimatedInputTokens);
    }

    /// <inheritdoc />
    public async Task ReleaseAsync(AiNodeQuotaLease lease, CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? 0;
        await quotaReserver.ReleaseAsync(userId, lease.ModelKey, lease.ReservedInputTokens, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task CommitAsync(AiNodeQuotaLease lease, int outputTokens, CancellationToken ct = default)
    {
        if (outputTokens <= 0)
        {
            return;
        }

        var userId = currentUser.UserId ?? 0;
        await quotaReserver.RecordOutputAsync(userId, lease.ModelKey, outputTokens, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<AiNodeQuotaSnapshot> SnapshotAsync(AiNodeCallContext context, CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? 0;
        var models = await modelRegistry.ListEnabledAsync(ct).ConfigureAwait(false);
        var model = PickDefault(models);
        if (model is null)
        {
            return new AiNodeQuotaSnapshot(0, 0, 0);
        }

        var limit = await quotaResolver.ResolveAsync(Subject(userId), model.ModelKey, false, ct).ConfigureAwait(false);
        var used = await usageStore.SumTodayTokensAsync(userId, model.ModelKey, ct).ConfigureAwait(false);
        var budget = Math.Max(0, limit.TokenLimit);
        return new AiNodeQuotaSnapshot(used, budget, Math.Max(0, budget - used));
    }

    private static AiModelDescriptor? PickDefault(IReadOnlyList<AiModelDescriptor> models)
    {
        for (var index = 0; index < models.Count; index++)
        {
            if (models[index].IsDefault)
            {
                return models[index];
            }
        }

        return models.Count == 0 ? null : models[0];
    }

    private AiQuotaSubject Subject(long userId)
        => new(userId, currentUser.DeptId, AiTurnToolsetBuilder.RoleIds(currentUser));
}
