using RuoYi.Api.Contracts.Directory;
using RuoYi.Modules.Workflow.Domain;

namespace RuoYi.Modules.Workflow.Application;

/// <summary>
/// 办理人解析（对应源 FlwTaskServiceImpl.convertPermissions + warm-flow ExpressionUtil）：
/// 把节点 permissionFlag 解析为实际用户 id，支持纯用户 id、"role:/dept:/post:" 前缀与 ${initiator} 表达式。
/// 裁剪说明：完整 SpEL 求值（#{@bean.method(...)}）随后续表达式引擎切片接入。
/// </summary>
public sealed class WorkflowAssigneeService(ISystemDirectory directory)
{
    private const string INITIATOR_EXPRESSION = "${initiator}";

    /// <summary>解析节点办理人；解析为空或遇到不支持的表达式时抛业务异常</summary>
    public async Task<IReadOnlyList<long>> ResolveAsync(string? permissionFlag, long initiatorId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(permissionFlag))
        {
            throw new DomainException("节点未配置办理人，无法流转!");
        }

        var users = new List<long>();
        foreach (var token in permissionFlag.Split([',', '@'], StringSplitOptions.RemoveEmptyEntries
                                                        | StringSplitOptions.TrimEntries))
        {
            var parsed = WorkflowAssigneeStorage.Parse(token);
            if (parsed is not { } assignee)
            {
                continue;
            }

            switch (assignee.Type)
            {
                case WorkflowAssigneeType.User:
                    if (long.TryParse(assignee.Key, out var userId))
                    {
                        users.Add(userId);
                    }
                    break;
                case WorkflowAssigneeType.Role:
                    if (long.TryParse(assignee.Key, out var roleId))
                    {
                        users.AddRange(await directory.GetUserIdsByRoleIdsAsync([roleId], ct));
                    }
                    break;
                case WorkflowAssigneeType.Dept:
                    if (long.TryParse(assignee.Key, out var deptId))
                    {
                        users.AddRange(await directory.GetUserIdsByDeptIdsAsync([deptId], true, ct));
                    }
                    break;
                case WorkflowAssigneeType.Post:
                    if (long.TryParse(assignee.Key, out var postId))
                    {
                        users.AddRange(await directory.GetUserIdsByPostIdsAsync([postId], ct));
                    }
                    break;
                case WorkflowAssigneeType.Spel:
                    if (string.Equals(assignee.Key, INITIATOR_EXPRESSION, StringComparison.OrdinalIgnoreCase))
                    {
                        users.Add(initiatorId);
                        break;
                    }
                    throw new DomainException($"暂不支持办理人表达式[{assignee.Key}]，请改用用户/角色/部门/岗位或 ${{initiator}}");
                default:
                    throw new DomainException($"未知的办理人类型[{token}]");
            }
        }

        var distinct = users.Distinct().ToArray();
        if (distinct.Length == 0)
        {
            throw new DomainException($"节点办理人解析为空[{permissionFlag}]，请检查办理人配置");
        }
        return distinct;
    }
}
