using Mediator;

using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Application.Monitor;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Monitor;

/// <summary>
/// 自定义定时任务定义列表读模型（调度中心列表归并共用；只读库可接受复制延迟，
/// 定义刚保存的下一瞬列表可能迟一拍，页面刷新即恢复）。
/// </summary>
public sealed class GetCustomJobListQueryHandler(ReadOnlyDatabase db)
    : IQueryHandler<GetCustomJobListQuery, IReadOnlyList<CustomJobVo>>
{
    public async ValueTask<IReadOnlyList<CustomJobVo>> Handle(GetCustomJobListQuery query,
        CancellationToken cancellationToken)
    {
        var jobs = await db.Orm.Select<SysJob>()
            .OrderByDescending(static job => job.CreateTime)
            .OrderByDescending(static job => job.JobId)
            .ToListAsync(cancellationToken);
        return jobs.Select(SysJobVoMapper.ToVo).ToList();
    }
}
