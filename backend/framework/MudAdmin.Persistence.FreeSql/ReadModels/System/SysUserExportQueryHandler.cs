using FreeSql;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 用户导出 Handler
/// 与列表同筛选 + 数据权限，不分页；部门名/部门负责人在内存中补齐（避免多表 join 与数据权限列冲突）。
/// </summary>
public sealed class GetSysUserExportQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope) : IQueryHandler<GetSysUserExportQuery, IReadOnlyList<SysUserExportVo>>
{
    public async ValueTask<IReadOnlyList<SysUserExportVo>> Handle(GetSysUserExportQuery query, CancellationToken cancellationToken)
    {
        var filter = query.Filter;
        var criteria = new UserPageCriteria(UserName: filter.UserName, NickName: filter.NickName,
            Status: filter.Status, PhoneNumber: filter.PhoneNumber, Keyword: filter.Keyword,
            UserId: filter.UserId, BeginTime: filter.BeginTime, EndTime: filter.EndTime, DeptId: filter.DeptId,
            UserIds: UserQueries.ParseIds(filter.UserIds), ExcludeUserIds: UserQueries.ParseIds(filter.ExcludeUserIds));
        var select = await SysUserFilterAssembler.ApplyAsync(new ReadScope(fsql, currentUser, dataScope), criteria, cancellationToken);

        var users = await select.OrderBy(a => a.UserId).ToListAsync(cancellationToken);
        if (users.Count == 0)
        {
            return [];
        }

        var deptIdsOfUsers = users.Where(a => a.DeptId.HasValue).Select(a => a.DeptId!.Value).Distinct().ToArray();
        var depts = deptIdsOfUsers.Length == 0
            ? []
            : await fsql.Select<SysDept>().Where(a => deptIdsOfUsers.Contains(a.DeptId)).ToListAsync(cancellationToken);
        var deptMap = depts.ToDictionary(a => a.DeptId);

        var leaderIds = depts.Where(a => a.Leader.HasValue).Select(a => a.Leader!.Value).Distinct().ToArray();
        var leaderNames = leaderIds.Length == 0
            ? []
            : (await fsql.Select<SysUser>().Where(a => leaderIds.Contains(a.UserId))
                .ToListAsync(a => new { a.UserId, a.NickName }, cancellationToken))
              .ToDictionary(a => a.UserId, a => a.NickName);

        return users.Select(user =>
        {
            var dept = user.DeptId.HasValue && deptMap.TryGetValue(user.DeptId.Value, out var d) ? d : null;
            return new SysUserExportVo
            {
                UserId = user.UserId,
                UserName = user.UserName,
                DeptName = dept?.DeptName,
                NickName = user.NickName,
                Email = user.Email,
                PhoneNumber = user.PhoneNumber,
                Gender = user.Gender,
                Status = user.Status,
                LoginIp = user.LoginIp,
                LoginDate = user.LoginDate,
                LeaderName = dept?.Leader is { } leaderId && leaderNames.TryGetValue(leaderId, out var name)
                    ? name
                    : null
            };
        }).ToList();
    }
}
