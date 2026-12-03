using FreeSql;

using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Directories;

/// <summary>
/// 翻译数据读取端口实现：批量按主键取账号/昵称/部门名/OSS URL。
/// 查询沿用 del_flag 全局过滤器，与原平台 Provider 行为保持一致。
/// </summary>
public sealed class TranslationLookupStore(IFreeSql fsql) : ITranslationLookupStore
{
    public async Task<IReadOnlyDictionary<long, string?>> GetUserNamesAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? [.. ids];
        var rows = await fsql.Select<SysUser>()
            .Where(a => idArray.Contains(a.UserId))
            .ToListAsync(a => new KeyValuePair<long, string?>(a.UserId, a.UserName), ct);
        return rows.ToDictionary(a => a.Key, a => a.Value);
    }

    public async Task<IReadOnlyDictionary<long, string?>> GetNickNamesAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? [.. ids];
        var rows = await fsql.Select<SysUser>()
            .Where(a => idArray.Contains(a.UserId))
            .ToListAsync(a => new KeyValuePair<long, string?>(a.UserId, a.NickName), ct);
        return rows.ToDictionary(a => a.Key, a => a.Value);
    }

    public async Task<IReadOnlyDictionary<long, string?>> GetDeptNamesAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? [.. ids];
        var rows = await fsql.Select<SysDept>()
            .Where(a => idArray.Contains(a.DeptId))
            .ToListAsync(a => new KeyValuePair<long, string?>(a.DeptId, a.DeptName), ct);
        return rows.ToDictionary(a => a.Key, a => a.Value);
    }

    public async Task<IReadOnlyDictionary<long, string?>> GetOssUrlsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? [.. ids];
        var rows = await fsql.Select<SysOss>()
            .Where(a => idArray.Contains(a.OssId))
            .ToListAsync(a => new KeyValuePair<long, string?>(a.OssId, a.Url), ct);
        return rows.ToDictionary(a => a.Key, a => a.Value);
    }
}
