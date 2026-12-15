using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Ai;

/// <summary>额度配置分页 Handler：读取走 <see cref="IAiQuotaStore"/>，目标名称由目录端口统一回填。</summary>
public sealed class GetAiQuotaPageQueryHandler(IAiQuotaStore store, ISystemDirectory directory)
    : IQueryHandler<GetAiQuotaPageQuery, PageResult<AiQuotaVo>>
{
    public async ValueTask<PageResult<AiQuotaVo>> Handle(GetAiQuotaPageQuery query, CancellationToken cancellationToken)
    {
        var page = await store.ListAsync(query.Query, cancellationToken);
        var rows = await AiQuotaMapper.ToVoListAsync(page.Rows, directory, cancellationToken);
        return PageResult.Build(rows, page.Total);
    }
}

/// <summary>额度配置详情 Handler：主键不存在返回 null（由控制器包装为 R）。</summary>
public sealed class GetAiQuotaQueryHandler(IAiQuotaStore store, ISystemDirectory directory)
    : IQueryHandler<GetAiQuotaQuery, AiQuotaVo?>
{
    public async ValueTask<AiQuotaVo?> Handle(GetAiQuotaQuery query, CancellationToken cancellationToken)
    {
        var record = await store.GetAsync(query.Id, cancellationToken);
        if (record is null)
        {
            return null;
        }

        var rows = await AiQuotaMapper.ToVoListAsync([record], directory, cancellationToken);
        return rows.Count == 0 ? null : rows[0];
    }
}

/// <summary>
/// 额度记录 → 视图的唯一映射点：目标名称/账号/所属部门与部门覆盖人数批量回填，
/// 避免每行一次查询，也避免列表与详情各写一份口径。
/// </summary>
internal static class AiQuotaMapper
{
    public static async Task<List<AiQuotaVo>> ToVoListAsync(ICollection<AiQuotaRecord> records,
        ISystemDirectory directory, CancellationToken cancellationToken)
    {
        var items = records.ToList();
        var userRows = items.Where(record => IsUser(record.TargetType)).ToList();
        var deptRows = items.Where(record => !IsUser(record.TargetType)).ToList();

        var userIds = userRows.Select(record => record.TargetId).Distinct().ToList();
        var userNames = await SafeGetAsync(directory.GetUserNamesAsync(userIds, cancellationToken));
        var userCodes = await SafeGetAsync(directory.GetUserCodesAsync(userIds, cancellationToken));
        var userDeptIds = await SafeGetAsync(directory.GetUserDeptIdMapAsync(userIds, cancellationToken));

        // 用户所属部门名 + 部门目标自身名称合并一次批量查询，避免两次问目录
        var deptNameIds = deptRows.Select(record => record.TargetId)
            .Concat(userDeptIds.Values.Distinct())
            .Distinct()
            .ToList();
        var deptNames = await SafeGetAsync(directory.GetDeptNamesAsync(deptNameIds, cancellationToken));

        // 覆盖人数按部门统计（页大小有限，避免把目录端口扩成聚合查询接口）
        var coverage = new Dictionary<long, int>();
        foreach (var record in deptRows)
        {
            var ids = await SafeGetAsync(
                directory.GetUserIdsByDeptIdsAsync([record.TargetId], true, cancellationToken));
            coverage[record.TargetId] = ids.Distinct().Count();
        }

        return items.Select(record =>
        {
            var isUser = IsUser(record.TargetType);
            return new AiQuotaVo
            {
                Id = record.Id,
                TargetType = record.TargetType,
                TargetId = record.TargetId,
                TargetName = isUser ? userNames.GetValueOrDefault(record.TargetId) : deptNames.GetValueOrDefault(record.TargetId),
                TargetCode = isUser ? userCodes.GetValueOrDefault(record.TargetId) : null,
                TargetDeptName = isUser && userDeptIds.TryGetValue(record.TargetId, out var deptId)
                    ? deptNames.GetValueOrDefault(deptId)
                    : null,
                CoveredUserCount = isUser ? 0 : coverage.GetValueOrDefault(record.TargetId),
                ModelKey = record.ModelKey,
                DailyCallLimit = record.DailyCallLimit,
                DailyTokenLimit = record.DailyTokenLimit,
                Remark = record.Remark,
                CreateTime = record.CreateTime,
                UpdateTime = record.UpdateTime
            };
        }).ToList();
    }

    private static bool IsUser(string targetType) =>
        string.Equals(targetType, SysAiQuota.UserTargetType, StringComparison.Ordinal);

    /// <summary>目录读取失败不应让整页额度配置不可用：降级为空翻译，其余字段照常展示（取消除外）。</summary>
    private static async Task<IReadOnlyDictionary<TKey, TValue>> SafeGetAsync<TKey, TValue>(
        Task<IReadOnlyDictionary<TKey, TValue>> task)
        where TKey : notnull
    {
        try
        {
            return await task;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return new Dictionary<TKey, TValue>();
        }
    }

    private static async Task<IReadOnlyList<T>> SafeGetAsync<T>(Task<IReadOnlyList<T>> task)
    {
        try
        {
            return await task;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return [];
        }
    }
}
