using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Ai;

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
