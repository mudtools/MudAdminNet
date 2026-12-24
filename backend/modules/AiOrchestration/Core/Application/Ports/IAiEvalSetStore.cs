using MudAdmin.Modules.AiOrchestration.Domain;

namespace MudAdmin.Modules.AiOrchestration.Application.Ports;

/// <summary>
/// 评测集持久化端口（FR-F.4）：实现位于模块 Persistence，模块外只依赖本接口。
/// </summary>
public interface IAiEvalSetStore
{
    /// <summary>按主键读取；不存在返回 null。</summary>
    Task<SysAiEvalSet?> GetAsync(long setId, CancellationToken ct = default);

    /// <summary>创建评测集：主键由 <c>IIdGenerator</c> 预生成。</summary>
    Task<SysAiEvalSet> CreateAsync(SysAiEvalSet evalSet, CancellationToken ct = default);

    /// <summary>按归属人倒序读取（仅归属人与超管可见，FR-F.5）。</summary>
    Task<IReadOnlyList<SysAiEvalSet>> ListByOwnerAsync(long? ownerUserId, int limit,
        CancellationToken ct = default);

    /// <summary>同步用例数（用例写入后调用）。</summary>
    Task<bool> SetCasesCountAsync(long setId, int count, DateTime nowUtc, CancellationToken ct = default);
}
