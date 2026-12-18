using FreeSql;

using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Directories;

/// <summary>
/// 系统目录的岗位类读取：岗位分页与名称回填。
/// 逻辑删除由 del_flag 全局过滤器自动排除。
/// </summary>
public sealed class PostDirectory(IFreeSql fsql)
{
    public async Task<DirectoryPage> ListPostsAsync(string? code, string? name, long? deptId, int pageNum,
        int pageSize, CancellationToken ct = default)
    {
        var select = fsql.Select<SysPost>()
            .WhereIf(!string.IsNullOrWhiteSpace(code), a => a.PostCode.Contains(code!))
            .WhereIf(!string.IsNullOrWhiteSpace(name), a => a.PostName.Contains(name!))
            .WhereIf(deptId.HasValue, a => a.DeptId == deptId!.Value);

        var total = await select.CountAsync(ct);
        var items = await select.OrderBy(a => a.PostSort)
            .Skip(Math.Max(pageNum - 1, 0) * pageSize)
            .Take(pageSize)
            .ToListAsync(a => new DirectoryItem(a.PostId, a.PostCode, a.PostName, a.DeptId, a.CreateTime), ct);
        return new DirectoryPage(total, items);
    }

    public async Task<IReadOnlyDictionary<long, string>> GetPostNamesAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var idArray = ids.Normalize();
        if (idArray.Length == 0)
        {
            return new Dictionary<long, string>();
        }

        var rows = await fsql.Select<SysPost>()
            .Where(a => idArray.Contains(a.PostId))
            .ToListAsync(a => new { a.PostId, a.PostName }, ct);
        return rows.ToDictionary(row => row.PostId, row => row.PostName);
    }
}
