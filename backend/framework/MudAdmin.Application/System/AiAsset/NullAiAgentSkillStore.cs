using MudAdmin.Application.System.Ports;

using MudAdmin.Application.Ai.Ports;
namespace MudAdmin.Application.System;

/// <summary>
/// 未装配 AI 资产持久化宿主（JobWorker、模块 DI 冒烟）的技能关系空实现：
/// 读取返回空绑定与零引用、写入无副作用，行为等价于旧版"端口未装配"分支。
/// </summary>
internal sealed class NullAiAgentSkillStore : IAiAgentSkillStore
{
    public Task EnsureSchemaAsync(CancellationToken ct = default) => Task.CompletedTask;

    public Task<IReadOnlyList<AiAgentSkillBinding>> GetBindingsAsync(long versionId, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<AiAgentSkillBinding>>([]);

    public Task<IReadOnlyDictionary<long, IReadOnlyList<AiAgentSkillBinding>>> GetBindingsByVersionsAsync(
        IReadOnlyCollection<long> versionIds, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyDictionary<long, IReadOnlyList<AiAgentSkillBinding>>>(
            new Dictionary<long, IReadOnlyList<AiAgentSkillBinding>>());

    public Task ReplaceRefsAsync(long versionId, IEnumerable<long> skillVersionIds, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task CopyRefsAsync(long sourceVersionId, long targetVersionId, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task<int> CountActiveReferencesAsync(long skillVersionId, CancellationToken ct = default)
        => Task.FromResult(0);

    public Task<IReadOnlyList<AiSkillReferenceItem>> ListReferencesAsync(long skillVersionId,
        CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<AiSkillReferenceItem>>([]);

    public Task<IReadOnlyList<AiSkillReferenceItem>> ListReferencesBySkillVersionIdsAsync(
        IReadOnlyCollection<long> skillVersionIds, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<AiSkillReferenceItem>>([]);

    public Task<IReadOnlyList<AiSkillReferenceItem>> ListActiveReferencesBySkillVersionIdsAsync(
        IReadOnlyCollection<long> skillVersionIds, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<AiSkillReferenceItem>>([]);
}
