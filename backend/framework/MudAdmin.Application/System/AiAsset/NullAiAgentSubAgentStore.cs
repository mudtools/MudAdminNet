using MudAdmin.Application.System.Ports;

using MudAdmin.Application.AI.Ports;
namespace MudAdmin.Application.System;

/// <summary>
/// 未装配 AI 资产持久化宿主（JobWorker、模块 DI 冒烟）的子智能体关系空实现：
/// 读取返回空引用、写入与架构初始化无副作用，行为等价于旧版"端口未装配"分支。
/// </summary>
internal sealed class NullAiAgentSubAgentStore : IAiAgentSubAgentStore
{
    public Task EnsureSchemaAsync(CancellationToken ct = default) => Task.CompletedTask;

    public Task<IReadOnlyList<long>> GetSubAgentIdsAsync(long versionId, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<long>>([]);

    public Task<IReadOnlyDictionary<long, IReadOnlyList<long>>> GetSubAgentIdsByVersionsAsync(
        IReadOnlyCollection<long> versionIds, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyDictionary<long, IReadOnlyList<long>>>(new Dictionary<long, IReadOnlyList<long>>());

    public Task ReplaceRefsAsync(long versionId, IEnumerable<long> subAgentIds, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task CopyRefsAsync(long sourceVersionId, long targetVersionId, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task<bool> HasReferencesAsync(long subAgentId, CancellationToken ct = default)
        => Task.FromResult(false);

    public Task<IReadOnlyList<AiSubAgentReferenceItem>> ListActiveReferencesAsync(long subAgentId,
        CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<AiSubAgentReferenceItem>>([]);
}
