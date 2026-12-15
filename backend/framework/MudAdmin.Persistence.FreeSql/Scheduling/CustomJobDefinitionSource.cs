using FreeSql;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Scheduling;

/// <summary>
/// 自定义任务定义源（执行端同步器的只读输入）：从业务库 sys_job 读取全量快照。
/// 读取异常向上抛出，由同步器按「本轮跳过、保留现有拓扑」处理，绝不降级为空集合。
/// 走主库而不是只读库：同步器以 15 秒为周期做收敛，读到旧快照会被误判成孤儿并误删运行态。
/// </summary>
public sealed class CustomJobDefinitionSource(IFreeSql fsql) : ICustomJobDefinitionSource
{
    public async Task<IReadOnlyList<CustomJobDefinitionSnapshot>> LoadAllAsync(CancellationToken ct = default)
    {
        var jobs = await fsql.Select<SysJob>()
            .OrderByDescending(static job => job.CreateTime)
            .ToListAsync(ct);

        return jobs
            .Select(static job => new CustomJobDefinitionSnapshot(
                job.JobId,
                job.JobKey,
                job.JobName,
                job.ExecutorName,
                job.TriggerType,
                job.CronExpression,
                job.IntervalSeconds,
                job.JobParams,
                job.MaxRetryTimes,
                job.RetryInterval,
                job.Paused))
            .ToList();
    }
}
