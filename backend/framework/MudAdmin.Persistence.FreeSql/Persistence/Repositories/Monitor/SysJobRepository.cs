using FreeSql;

using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 自定义定时任务定义仓储实现（sys_job；系统级调度资源，物理删除，审计列由统一 Aop 填充）。
/// </summary>
public sealed class SysJobRepository(IFreeSql fsql) : ISysJobRepository
{
    public async Task<SysJob?> GetAsync(long jobId, CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.JobId == jobId).FirstAsync(ct);

    public async Task<IReadOnlyList<SysJob>> ListByExecutorNameAsync(string executorName,
        CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.ExecutorName == executorName).ToListAsync(ct);

    public async Task<SysJob?> GetByKeyAsync(string jobKey, CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.JobKey == jobKey).FirstAsync(ct);

    public async Task<bool> ExistsByNameAsync(string jobName, long? excludeJobId, CancellationToken ct = default)
    {
        var select = ScopedSelect().Where(a => a.JobName == jobName);
        if (excludeJobId is { } excludeId)
        {
            select = select.Where(a => a.JobId != excludeId);
        }

        return await select.AnyAsync(ct);
    }

    public async Task AddAsync(SysJob entity, CancellationToken ct = default)
    {
        await Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(SysJob entity, CancellationToken ct = default)
    {
        var affected = await Update()
            .Set(a => a.JobKey, entity.JobKey)
            .Set(a => a.JobName, entity.JobName)
            .Set(a => a.ExecutorName, entity.ExecutorName)
            .Set(a => a.JobGroup, entity.JobGroup)
            .Set(a => a.Description, entity.Description)
            .Set(a => a.TriggerType, entity.TriggerType)
            .Set(a => a.CronExpression, entity.CronExpression)
            .Set(a => a.IntervalSeconds, entity.IntervalSeconds)
            .Set(a => a.JobParams, entity.JobParams)
            .Set(a => a.MaxRetryTimes, entity.MaxRetryTimes)
            .Set(a => a.RetryInterval, entity.RetryInterval)
            .Set(a => a.Paused, entity.Paused)
            .Where(a => a.JobId == entity.JobId)
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public async Task<bool> DeleteAsync(long jobId, CancellationToken ct = default)
    {
        var affected = await Delete().Where(a => a.JobId == jobId).ExecuteAffrowsAsync(ct);
        return affected > 0;
    }

    private IInsert<SysJob> Insert(SysJob entity) => fsql.Insert(entity);

    private IUpdate<SysJob> Update() => fsql.Update<SysJob>();

    private IDelete<SysJob> Delete() => fsql.Delete<SysJob>();

    private ISelect<SysJob> ScopedSelect() => fsql.Select<SysJob>();
}
