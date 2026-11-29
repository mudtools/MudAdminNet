using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Ports;

/// <summary>发起范围仓储：直接配置、有效规则投影与事务内全量替换。</summary>
public interface IFlowStartScopeRepository
{
    Task<IReadOnlyList<FlowStartScope>> GetDirectAsync(int targetType, long targetId,
        CancellationToken ct = default);

    /// <summary>候选定义的有效规则；分类继承行保留来源分类，供配置回显。</summary>
    Task<IReadOnlyList<FlowStartScopeRow>> GetEffectiveForDefinitionsAsync(
        IReadOnlyCollection<long> definitionIds, CancellationToken ct = default);

    /// <summary>在事务内先于目标存在性检查获取写入互斥锁，避免与删除交错留下孤立范围。</summary>
    Task AcquireTargetLockAsync(int targetType, long targetId, CancellationToken ct = default);

    Task ReplaceAsync(int targetType, long targetId, IReadOnlyList<FlowStartScope> scopes,
        CancellationToken ct = default);

    Task DeleteByDefinitionsAsync(IReadOnlyCollection<long> definitionIds, CancellationToken ct = default);

    Task DeleteByCategoryAsync(long categoryId, CancellationToken ct = default);

    Task CopyForDefinitionAsync(long sourceDefinitionId, long targetDefinitionId,
        CancellationToken ct = default);
}

/// <summary>定义的有效发起规则；SourceCategoryId 为空表示定义直接配置。</summary>
public sealed record FlowStartScopeRow(
    long DefinitionId,
    long? SourceCategoryId,
    string? SourceCategoryName,
    int SubjectType,
    long SubjectId);
