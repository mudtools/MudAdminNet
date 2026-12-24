using MudAdmin.Modules.AiOrchestration.Domain;

namespace MudAdmin.Modules.AiOrchestration.Application.Ports;

/// <summary>
/// 评测运行持久化端口（FR-F.4）：状态迁移一律 CAS，终态不可逆。
/// </summary>
public interface IAiEvalRunStore
{
    /// <summary>按主键读取；不存在返回 null。</summary>
    Task<SysAiEvalRun?> GetAsync(long runId, CancellationToken ct = default);

    /// <summary>创建评测运行：主键由 <c>IIdGenerator</c> 预生成；初始状态 Pending。</summary>
    Task<SysAiEvalRun> CreateAsync(SysAiEvalRun evalRun, CancellationToken ct = default);

    /// <summary>按评测集读取运行记录（管理端「运行报告」列表），按创建时间倒序、限量。</summary>
    Task<IReadOnlyList<SysAiEvalRun>> ListBySetAsync(long evalSetId, int limit,
        CancellationToken ct = default);

    /// <summary>开跑 CAS：<c>Pending → Running</c>；返回 false 表示已被其他执行体接管。</summary>
    Task<bool> TryStartAsync(long runId, DateTime nowUtc, CancellationToken ct = default);

    /// <summary>
    /// 终态收口：<c>Running → Succeeded/Failed</c>，写入聚合指标与报告 JSON。
    /// </summary>
    Task<bool> CompleteAsync(long runId, string status, int totalCases, int passedCases, double avgScore,
        string? reportJson, string? errorCode, string? errorMessage, DateTime finishedAtUtc,
        CancellationToken ct = default);
}
