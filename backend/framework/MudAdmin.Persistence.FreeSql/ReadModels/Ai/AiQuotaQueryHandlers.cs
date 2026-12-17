using FreeSql;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Ai;

/// <summary>额度绑定分页 Handler：读取走 <see cref="IAiQuotaStore"/>，主体名称由目录端口批量回填。</summary>
public sealed class GetAiQuotaPageQueryHandler(IAiQuotaStore store, ISystemDirectory directory)
    : IQueryHandler<GetAiQuotaPageQuery, PageResult<AiQuotaAssignmentVo>>
{
    public async ValueTask<PageResult<AiQuotaAssignmentVo>> Handle(GetAiQuotaPageQuery query,
        CancellationToken cancellationToken)
    {
        var page = await store.ListAsync(query.Query, cancellationToken);
        var rows = await AiQuotaAssignmentMapper.ToVoListAsync(page.Rows, directory, cancellationToken);
        return PageResult.Build(rows, page.Total);
    }
}

/// <summary>额度绑定详情 Handler：主键不存在返回 null（由控制器包装为 R）。</summary>
public sealed class GetAiQuotaQueryHandler(IAiQuotaStore store, ISystemDirectory directory)
    : IQueryHandler<GetAiQuotaQuery, AiQuotaAssignmentVo?>
{
    public async ValueTask<AiQuotaAssignmentVo?> Handle(GetAiQuotaQuery query, CancellationToken cancellationToken)
    {
        var entry = await store.GetAsync(query.Id, cancellationToken);
        if (entry is null)
        {
            return null;
        }

        var rows = await AiQuotaAssignmentMapper.ToVoListAsync([entry], directory, cancellationToken);
        return rows.Count == 0 ? null : rows[0];
    }
}

/// <summary>额度策略分页 Handler：绑定引用数一次批量统计，避免逐行计数。</summary>
public sealed class GetAiQuotaPolicyPageQueryHandler(
    IFreeSql fsql,
    ISysAiQuotaAssignmentRepository assignmentRepository)
    : IQueryHandler<GetAiQuotaPolicyPageQuery, PageResult<AiQuotaPolicyVo>>
{
    public async ValueTask<PageResult<AiQuotaPolicyVo>> Handle(GetAiQuotaPolicyPageQuery query,
        CancellationToken cancellationToken)
    {
        var filter = query.Query;
        var keyword = string.IsNullOrWhiteSpace(filter.Keyword) ? null : filter.Keyword.Trim();
        var select = fsql.Select<SysAiQuotaPolicy>()
            .WhereIf(keyword is not null, a => a.Name.Contains(keyword!) || a.Remark!.Contains(keyword!));

        var total = await select.CountAsync(cancellationToken);
        var policies = await select
            .OrderBy(a => a.Name)
            .OrderBy(a => a.Id)
            .Page(Math.Max(1, filter.PageNum), Math.Clamp(filter.PageSize, 1, 200))
            .ToListAsync(cancellationToken);
        var counts = await assignmentRepository.CountByPolicyIdsAsync(
            policies.Select(policy => policy.Id).ToArray(), cancellationToken);

        var rows = policies.Select(policy => new AiQuotaPolicyVo
        {
            Id = policy.Id,
            Name = policy.Name,
            DailyCallLimit = policy.DailyCallLimit,
            DailyTokenLimit = policy.DailyTokenLimit,
            Remark = policy.Remark,
            BoundCount = counts.GetValueOrDefault(policy.Id),
            UpdateTime = policy.UpdateTime
        }).ToList();

        return PageResult.Build(rows, total);
    }
}

/// <summary>额度策略下拉 Handler：只返回绑定表单所需字段（不含计数，避免无谓统计）。</summary>
public sealed class GetAiQuotaPolicyOptionsQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetAiQuotaPolicyOptionsQuery, IReadOnlyList<AiQuotaPolicyOptionVo>>
{
    public async ValueTask<IReadOnlyList<AiQuotaPolicyOptionVo>> Handle(GetAiQuotaPolicyOptionsQuery query,
        CancellationToken cancellationToken)
        => await fsql.Select<SysAiQuotaPolicy>()
            .OrderBy(a => a.Name)
            .ToListAsync(a => new AiQuotaPolicyOptionVo(a.Id, a.Name, a.DailyCallLimit, a.DailyTokenLimit),
                cancellationToken);
}

/// <summary>额度策略详情 Handler：附带被引用数量，供编辑弹窗提示「将影响 N 个绑定」。</summary>
public sealed class GetAiQuotaPolicyQueryHandler(
    IFreeSql fsql,
    ISysAiQuotaAssignmentRepository assignmentRepository)
    : IQueryHandler<GetAiQuotaPolicyQuery, AiQuotaPolicyVo?>
{
    public async ValueTask<AiQuotaPolicyVo?> Handle(GetAiQuotaPolicyQuery query, CancellationToken cancellationToken)
    {
        var policy = await fsql.Select<SysAiQuotaPolicy>()
            .Where(a => a.Id == query.Id)
            .FirstAsync(cancellationToken);
        if (policy is null)
        {
            return null;
        }

        var counts = await assignmentRepository.CountByPolicyIdsAsync([policy.Id], cancellationToken);
        return new AiQuotaPolicyVo
        {
            Id = policy.Id,
            Name = policy.Name,
            DailyCallLimit = policy.DailyCallLimit,
            DailyTokenLimit = policy.DailyTokenLimit,
            Remark = policy.Remark,
            BoundCount = counts.GetValueOrDefault(policy.Id),
            UpdateTime = policy.UpdateTime
        };
    }
}

/// <summary>
/// 额度试算 Handler：由目录补齐部门与启用角色后，调用与对话链路同一个解析核心（explain 模式），
/// 再按候选来源回填主体名称。目录读取失败按「无部门/无角色」降级，不阻断试算。
/// </summary>
public sealed partial class GetAiQuotaEffectiveQueryHandler(
    IAiQuotaResolver resolver,
    ISystemDirectory directory,
    ILogger<GetAiQuotaEffectiveQueryHandler> logger) : IQueryHandler<GetAiQuotaEffectiveQuery, AiQuotaEffectiveVo>
{
    public async ValueTask<AiQuotaEffectiveVo> Handle(GetAiQuotaEffectiveQuery query,
        CancellationToken cancellationToken)
    {
        var deptId = await SafeDeptIdAsync(query.UserId, cancellationToken);
        var roleIds = await SafeRoleIdsAsync(query.UserId, cancellationToken);
        var modelKey = query.ModelKey.Trim();

        var limit = await resolver.ResolveAsync(new AiQuotaSubject(query.UserId, deptId, roleIds), modelKey,
            explain: true, cancellationToken);
        var contributors = await EnrichAsync(limit.Contributors, directory, cancellationToken);

        return new AiQuotaEffectiveVo
        {
            UserId = query.UserId,
            ModelKey = modelKey,
            CallLimit = limit.CallLimit,
            TokenLimit = limit.TokenLimit,
            Source = limit.SourceCode,
            SourceName = limit.SourceName,
            Contributors = contributors
        };
    }

    private async Task<long?> SafeDeptIdAsync(long userId, CancellationToken cancellationToken)
    {
        try
        {
            return await directory.GetUserDeptIdAsync(userId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogDirectoryFallback(logger, ex, userId);
            return null;
        }
    }

    private async Task<IReadOnlyCollection<long>> SafeRoleIdsAsync(long userId, CancellationToken cancellationToken)
    {
        try
        {
            return await directory.GetUserRoleIdsAsync(userId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogDirectoryFallback(logger, ex, userId);
            return [];
        }
    }

    /// <summary>候选来源的主体名称批量回填（每类一次查询）。</summary>
    private static async Task<IReadOnlyList<AiQuotaContributorVo>> EnrichAsync(
        IReadOnlyList<AiQuotaContributorVo> contributors, ISystemDirectory directory, CancellationToken ct)
    {
        var userIds = SubjectIds(contributors, AiQuotaSubjectType.User);
        var deptIds = SubjectIds(contributors, AiQuotaSubjectType.Dept);
        var roleIds = SubjectIds(contributors, AiQuotaSubjectType.Role);

        var userNames = await AiQuotaMapperSupport.SafeGetAsync(directory.GetUserNamesAsync(userIds, ct));
        var deptNames = await AiQuotaMapperSupport.SafeGetAsync(directory.GetDeptNamesAsync(deptIds, ct));
        var roleNames = await AiQuotaMapperSupport.SafeGetAsync(directory.GetRoleNamesAsync(roleIds, ct));

        foreach (var contributor in contributors)
        {
            if (string.Equals(contributor.SubjectType, nameof(AiQuotaSubjectType.User), StringComparison.Ordinal))
            {
                contributor.SubjectName = userNames.GetValueOrDefault(contributor.SubjectId);
            }
            else if (string.Equals(contributor.SubjectType, nameof(AiQuotaSubjectType.Dept), StringComparison.Ordinal))
            {
                contributor.SubjectName = deptNames.GetValueOrDefault(contributor.SubjectId);
            }
            else if (string.Equals(contributor.SubjectType, nameof(AiQuotaSubjectType.Role), StringComparison.Ordinal))
            {
                contributor.SubjectName = roleNames.GetValueOrDefault(contributor.SubjectId);
            }
        }

        return contributors;
    }

    private static IReadOnlyCollection<long> SubjectIds(IReadOnlyList<AiQuotaContributorVo> contributors,
        AiQuotaSubjectType subjectType)
        => contributors
            .Where(item => string.Equals(item.SubjectType, subjectType.ToString(), StringComparison.Ordinal))
            .Select(item => item.SubjectId)
            .Where(id => id > 0)
            .Distinct()
            .ToArray();

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "额度试算读取用户 {UserId} 的部门/角色失败，按无部门无角色降级")]
        public static partial void LogDirectoryFallback(ILogger logger, Exception exception, long userId);
    }
}

/// <summary>
/// 绑定记录 → 视图的唯一映射点：主体名称/编码/所属部门、存在性、覆盖人数全部批量回填，
/// 避免每行一次查询，也避免列表与详情各写一份口径。
/// </summary>
internal static class AiQuotaAssignmentMapper
{
    public static async Task<List<AiQuotaAssignmentVo>> ToVoListAsync(ICollection<AiQuotaEntry> entries,
        ISystemDirectory directory, CancellationToken ct)
    {
        var items = entries.ToList();
        var userIds = SubjectIds(items, AiQuotaSubjectType.User);
        var deptIds = SubjectIds(items, AiQuotaSubjectType.Dept);
        var roleIds = SubjectIds(items, AiQuotaSubjectType.Role);

        var userNames = await AiQuotaMapperSupport.SafeGetAsync(directory.GetUserNamesAsync(userIds, ct));
        var userCodes = await AiQuotaMapperSupport.SafeGetAsync(directory.GetUserCodesAsync(userIds, ct));
        var userDeptIds = await AiQuotaMapperSupport.SafeGetAsync(directory.GetUserDeptIdMapAsync(userIds, ct));
        // 部门目标自身名称 + 用户所属部门名合并一次批量查询，避免两次问目录
        var deptNameIds = deptIds.Concat(userDeptIds.Values).Distinct().ToArray();
        var deptNames = await AiQuotaMapperSupport.SafeGetAsync(directory.GetDeptNamesAsync(deptNameIds, ct));
        var roleNames = await AiQuotaMapperSupport.SafeGetAsync(directory.GetRoleNamesAsync(roleIds, ct));

        var enabledUsers = (await AiQuotaMapperSupport.SafeGetAsync(
            directory.GetEnabledUserIdsAsync(userIds, ct))).ToHashSet();
        var enabledDepts = (await AiQuotaMapperSupport.SafeGetAsync(
            directory.GetEnabledDeptIdsAsync(deptIds, ct))).ToHashSet();
        var enabledRoles = (await AiQuotaMapperSupport.SafeGetAsync(
            directory.GetEnabledRoleIdsAsync(roleIds, ct))).ToHashSet();

        // 覆盖人数：部门按子树启用用户数、角色按成员数，各一次批量统计（禁止逐行查询）
        var deptCoverage = await AiQuotaMapperSupport.SafeGetAsync(
            directory.CountEnabledUsersByDeptIdsAsync(deptIds, ct));
        var roleCoverage = await AiQuotaMapperSupport.SafeGetAsync(
            directory.CountUsersByRoleIdsAsync(roleIds, ct));

        return items.Select(entry =>
        {
            var subjectType = entry.SubjectType;
            var isUser = string.Equals(subjectType, SysAiQuotaAssignment.UserSubjectType, StringComparison.Ordinal);
            var isDept = string.Equals(subjectType, SysAiQuotaAssignment.DeptSubjectType, StringComparison.Ordinal);
            var isRole = string.Equals(subjectType, SysAiQuotaAssignment.RoleSubjectType, StringComparison.Ordinal);

            return new AiQuotaAssignmentVo
            {
                Id = entry.Id,
                PolicyId = entry.PolicyId,
                PolicyName = entry.PolicyName,
                SubjectType = subjectType,
                SubjectId = entry.SubjectId,
                SubjectName = isUser
                    ? userNames.GetValueOrDefault(entry.SubjectId)
                    : isDept
                        ? deptNames.GetValueOrDefault(entry.SubjectId)
                        : isRole
                            ? roleNames.GetValueOrDefault(entry.SubjectId)
                            : null,
                SubjectCode = isUser ? userCodes.GetValueOrDefault(entry.SubjectId) : null,
                SubjectGroupName = isUser && userDeptIds.TryGetValue(entry.SubjectId, out var deptId)
                    ? deptNames.GetValueOrDefault(deptId)
                    : null,
                SubjectActive = isUser
                    ? enabledUsers.Contains(entry.SubjectId)
                    : isDept
                        ? enabledDepts.Contains(entry.SubjectId)
                        : !isRole || enabledRoles.Contains(entry.SubjectId),
                CoveredUserCount = isDept
                    ? deptCoverage.GetValueOrDefault(entry.SubjectId)
                    : isRole
                        ? roleCoverage.GetValueOrDefault(entry.SubjectId)
                        : null,
                ModelKey = entry.ModelKey,
                DailyCallLimit = entry.DailyCallLimit,
                DailyTokenLimit = entry.DailyTokenLimit,
                Remark = entry.Remark,
                UpdateTime = entry.UpdateTime
            };
        }).ToList();
    }

    private static long[] SubjectIds(IReadOnlyCollection<AiQuotaEntry> entries, AiQuotaSubjectType subjectType)
        => entries
            .Where(entry => string.Equals(entry.SubjectType, subjectType.ToString(), StringComparison.Ordinal))
            .Select(entry => entry.SubjectId)
            .Where(id => id > 0)
            .Distinct()
            .ToArray();
}

/// <summary>目录读取的统一降级：读不到名称不影响配置可用性（取消除外）。</summary>
internal static class AiQuotaMapperSupport
{
    public static async Task<IReadOnlyDictionary<TKey, TValue>> SafeGetAsync<TKey, TValue>(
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

    public static async Task<IReadOnlyList<T>> SafeGetAsync<T>(Task<IReadOnlyList<T>> task)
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
