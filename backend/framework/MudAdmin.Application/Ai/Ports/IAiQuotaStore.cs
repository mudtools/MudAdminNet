using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// AI 额度配置读取端口（sys_ai_quota；实现位于 Persistence.FreeSql/ReadModels/Ai）。
/// 查询实现只能落 <c>*ReadModels</c>，Application 内禁止查询逻辑。
/// </summary>
public interface IAiQuotaStore
{
    /// <summary>按「目标类型 + 目标 ID + 模型标识」精确读取；无记录返回 null（通配存储为空串）</summary>
    Task<AiQuotaRecord?> FindAsync(string targetType, long targetId, string modelKey,
        CancellationToken ct = default);

    /// <summary>分页列出额度配置（支持目标类型 / 目标 ID / 关键字过滤）</summary>
    Task<PageResult<AiQuotaRecord>> ListAsync(AiQuotaQueryFilter filter, CancellationToken ct = default);

    /// <summary>
    /// 全量读取有效额度配置（供 <c>AiQuotaResolver</c> 构建进程内快照；额度行数少，无需分页）。
    /// </summary>
    Task<IReadOnlyList<AiQuotaRecord>> ListAllAsync(CancellationToken ct = default);

    /// <summary>按主键读取</summary>
    Task<AiQuotaRecord?> GetAsync(long id, CancellationToken ct = default);
}
