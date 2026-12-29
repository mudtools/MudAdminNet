using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 自定义定时任务定义仓储端口（sys_job；系统级调度资源，物理删除，不分数据权限）。
/// </summary>
public interface ISysJobRepository
{
    /// <summary>按主键查询（不存在返回 null）</summary>
    Task<SysJob?> GetAsync(long jobId, CancellationToken ct = default);

    /// <summary>按执行器名列出全部任务定义（智能体删除引用保护用）</summary>
    Task<IReadOnlyList<SysJob>> ListByExecutorNameAsync(string executorName, CancellationToken ct = default);

    /// <summary>按稳定标识查询（custom-{JobId}；不存在返回 null）。暂停/恢复提案需要它把 JobKey 解析为定义</summary>
    Task<SysJob?> GetByKeyAsync(string jobKey, CancellationToken ct = default);

    /// <summary>任务名称是否已存在（excludeJobId 非空时排除自身，供修改重名校验）</summary>
    Task<bool> ExistsByNameAsync(string jobName, long? excludeJobId, CancellationToken ct = default);

    /// <summary>新增定义</summary>
    Task AddAsync(SysJob entity, CancellationToken ct = default);

    /// <summary>更新定义（受影响行数为 0 表示不存在或并发冲突）</summary>
    Task<bool> UpdateAsync(SysJob entity, CancellationToken ct = default);

    /// <summary>硬删除定义（历史日志保留）</summary>
    Task<bool> DeleteAsync(long jobId, CancellationToken ct = default);
}
