using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// AI 额度读取端口（绑定 ⋈ 策略；实现位于 Persistence.FreeSql/ReadModels/Ai）。
/// 查询实现只能落 <c>*ReadModels</c>，Application 内禁止查询逻辑。
/// </summary>
public interface IAiQuotaStore
{
    /// <summary>分页列出额度绑定（支持主体 / 策略 / 模型 / 关键字过滤）</summary>
    Task<PageResult<AiQuotaEntry>> ListAsync(AiQuotaQueryFilter filter, CancellationToken ct = default);

    /// <summary>
    /// 全量读取绑定与策略投影（供 <c>AiQuotaResolver</c> 构建进程内快照；额度行数少，无需分页）。
    /// </summary>
    Task<IReadOnlyList<AiQuotaEntry>> ListAllAsync(CancellationToken ct = default);

    /// <summary>按绑定主键读取</summary>
    Task<AiQuotaEntry?> GetAsync(long id, CancellationToken ct = default);
}
