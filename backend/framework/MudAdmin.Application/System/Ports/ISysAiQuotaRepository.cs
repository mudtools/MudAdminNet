using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// AI 额度配置仓储端口（sys_ai_quota；逻辑删除由 del_flag 全局过滤器承载）。
/// 唯一性（目标类型 + 目标 ID + 模型标识）由用例在事务内校验。
/// </summary>
public interface ISysAiQuotaRepository
{
    /// <summary>按主键加载</summary>
    Task<SysAiQuota?> GetAsync(long id, CancellationToken ct = default);

    /// <summary>按「目标类型 + 目标 ID + 模型标识」精确读取（通配存储为空串）</summary>
    Task<SysAiQuota?> FindAsync(string targetType, long targetId, string modelKey,
        CancellationToken ct = default);

    /// <summary>同一「目标 + 模型」组合是否已存在（排除 excludeId，用于修改时唯一性校验）</summary>
    Task<bool> ExistsAsync(string targetType, long targetId, string modelKey, long? excludeId = null,
        CancellationToken ct = default);

    /// <summary>新增额度配置（雪花主键由持久化 AOP 回填）</summary>
    Task AddAsync(SysAiQuota entity, CancellationToken ct = default);

    /// <summary>修改额度配置（0 行受影响表示目标不存在）</summary>
    Task<bool> UpdateAsync(SysAiQuota entity, CancellationToken ct = default);

    /// <summary>批量逻辑删除</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default);
}
