using FreeSql;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 日志仓储实现（sys_oper_log / sys_login_info 的删除与清空）。
/// 写入侧由通知消费者负责；此处只服务运维清理，不涉及业务事务编排。
/// </summary>
public sealed class SysLogRepository(IFreeSql fsql) : ISysLogRepository
{
    public async Task<int> DeleteOperLogsAsync(IReadOnlyCollection<long> operIds, CancellationToken ct = default)
    {
        var idArray = operIds as long[] ?? operIds.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        return await OperLogDelete().Where(a => idArray.Contains(a.OperId)).ExecuteAffrowsAsync(ct);
    }

    public async Task<int> CleanOperLogsAsync(CancellationToken ct = default)
        => await OperLogDelete().Where(a => a.OperId > 0).ExecuteAffrowsAsync(ct);

    public async Task<int> DeleteLoginInfosAsync(IReadOnlyCollection<long> infoIds, CancellationToken ct = default)
    {
        var idArray = infoIds as long[] ?? infoIds.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        return await LoginInfoDelete().Where(a => idArray.Contains(a.InfoId)).ExecuteAffrowsAsync(ct);
    }

    public async Task<int> CleanLoginInfosAsync(CancellationToken ct = default)
        => await LoginInfoDelete().Where(a => a.InfoId > 0).ExecuteAffrowsAsync(ct);

    public async Task<int> DeleteJobLogsAsync(IReadOnlyCollection<long> jobLogIds, CancellationToken ct = default)
    {
        var idArray = jobLogIds as long[] ?? jobLogIds.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        return await fsql.Delete<SysJobLog>().Where(a => idArray.Contains(a.JobLogId)).ExecuteAffrowsAsync(ct);
    }

    public async Task<int> CleanJobLogsAsync(CancellationToken ct = default)
        => await fsql.Delete<SysJobLog>().Where(a => a.JobLogId > 0).ExecuteAffrowsAsync(ct);

    private IDelete<SysOperLog> OperLogDelete()
        => fsql.Delete<SysOperLog>();

    private IDelete<SysLoginInfo> LoginInfoDelete()
        => fsql.Delete<SysLoginInfo>();
}
