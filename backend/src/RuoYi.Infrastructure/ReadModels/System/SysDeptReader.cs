using FreeSql;
using RuoYi.Application.System.Ports;
using RuoYi.Domain.System;
using RuoYi.Infrastructure.Persistence;

namespace RuoYi.Infrastructure.ReadModels.System;

/// <summary>
/// 部门读侧实现（只有计数类校验收口在这里）：
/// 1) 是否存下级（parent_id = deptId）；
/// 2) 正常状态后代数量（源 find_in_set + status 正常）。计数不带数据权限（源端 lambda 查询无注解）。
/// </summary>
public sealed class SysDeptReader(IFreeSql fsql, DbSession session) : ISysDeptReader
{
    public async Task<long> CountChildrenAsync(long deptId, CancellationToken ct = default)
        => await Select().Where(a => a.ParentId == deptId).CountAsync(ct);

    public async Task<long> CountNormalDescendantsAsync(long deptId, CancellationToken ct = default)
    {
        var token = deptId.ToString();
        var rows = await Select()
            .Where(a => a.Status == "0" && a.Ancestors!.Contains(token))
            .ToListAsync(a => a.Ancestors, ct);

        return rows.Count(ancestors => SysDept.ParseAncestors(ancestors).Contains(deptId));
    }

    public async Task<long?> GetIdByNameAsync(string deptName, CancellationToken ct = default)
        => await Select()
            .Where(a => a.DeptName == deptName)
            .OrderBy(a => a.DeptId)
            .ToOneAsync(a => (long?)a.DeptId, ct);

    private ISelect<SysDept> Select()
        => session.Transaction is null ? fsql.Select<SysDept>() : session.Transaction.Select<SysDept>();
}
