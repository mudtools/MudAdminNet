using MudAdmin.Modules.AiOrchestration.Domain;

namespace MudAdmin.Modules.AiOrchestration.Application.Ports;

/// <summary>
/// 评测用例持久化端口（FR-F.4）：实现位于模块 Persistence，模块外只依赖本接口。
/// </summary>
public interface IAiEvalCaseStore
{
    /// <summary>按主键读取；不存在返回 null。</summary>
    Task<SysAiEvalCase?> GetAsync(long caseId, CancellationToken ct = default);

    /// <summary>创建用例：主键由 <c>IIdGenerator</c> 预生成。</summary>
    Task<SysAiEvalCase> CreateAsync(SysAiEvalCase evalCase, CancellationToken ct = default);

    /// <summary>按评测集读取全部用例（按主键升序，执行顺序稳定）。</summary>
    Task<IReadOnlyList<SysAiEvalCase>> ListBySetAsync(long setId, CancellationToken ct = default);
}
