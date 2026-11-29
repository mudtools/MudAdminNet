using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Domain.Conditions;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>
/// 办理人解析（对应源 FlwTaskServiceImpl.convertPermissions + warm-flow ExpressionUtil）：
/// 把节点 permissionFlag 解析为实际用户 id，支持纯用户 id、"role:/dept:/post:" 前缀、
/// 组织类标识 <c>manager</c>（直属上级，空回退部门负责人）、<c>deptLeader</c>（发起人部门负责人）、
/// <c>level:dept:1..3|*</c>（部门逐级负责人）与 <c>level:manager:1..3|*</c>（汇报线逐级上级），
/// <c>formUser:formData.*</c> / <c>formDept:formData.*</c>（表单人员/部门字段，支持多值），
/// <c>${变量}</c> 变量取值（源 DefaultHandlerStrategy）与 <c>#{@bean.method(...)}</c>
/// SpEL Bean 调用（如 <c>#{@spelRuleComponent.selectDeptLeaderById(#initiatorDeptId)}</c>）。
/// 分隔符为 "," 与源端 "@@"，括号/表达式内部的逗号不拆分。
/// </summary>
public sealed class WorkflowAssigneeService
{
    private readonly ISystemDirectory _directory;
    private readonly IWorkflowSpelBeanResolver? _beans;

    /// <summary>无 SpEL Bean 解析器（测试/裁剪场景）：遇到 #{} 表达式会明确报错</summary>
    public WorkflowAssigneeService(ISystemDirectory directory)
        : this(directory, null)
    {
    }

    public WorkflowAssigneeService(ISystemDirectory directory, IWorkflowSpelBeanResolver? beans)
    {
        _directory = directory;
        _beans = beans;
    }

    /// <summary>解析节点办理人；解析为空或遇到无法求值的表达式时抛业务异常</summary>
    public Task<IReadOnlyList<long>> ResolveAsync(string? permissionFlag, long initiatorId,
        CancellationToken ct = default)
        => ResolveAsync(permissionFlag, initiatorId, null, ct);

    /// <summary>解析节点办理人（variables 供 ${变量}/#{} 表达式取流程变量）</summary>
    public Task<IReadOnlyList<long>> ResolveAsync(string? permissionFlag, long initiatorId,
        IReadOnlyDictionary<string, object?>? variables, CancellationToken ct = default)
        => ResolveAsync(permissionFlag, initiatorId, variables, allowSelf: false, ct);

    /// <summary>
    /// 解析节点办理人；<paramref name="allowSelf"/> 为节点「允许自审」：
    /// 组织类标识（manager/deptLeader/level:*）默认剔除发起人本人，开启后保留。
    /// </summary>
    public async Task<IReadOnlyList<long>> ResolveAsync(string? permissionFlag, long initiatorId,
        IReadOnlyDictionary<string, object?>? variables, bool allowSelf, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(permissionFlag))
        {
            throw new DomainException("节点未配置办理人，无法流转!");
        }

        var deptId = ReadLong(variables, WorkflowConstants.InitiatorDeptId);
        var users = new List<long>();
        foreach (var token in WorkflowAssigneeStorage.Split(permissionFlag))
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
                        users.AddRange(await _directory.GetUserIdsByRoleIdsAsync([roleId], ct));
                    }
                    break;
                case WorkflowAssigneeType.Dept:
                    if (long.TryParse(assignee.Key, out var targetDeptId))
                    {
                        users.AddRange(await _directory.GetUserIdsByDeptIdsAsync([targetDeptId], true, ct));
                    }
                    break;
                case WorkflowAssigneeType.Post:
                    if (long.TryParse(assignee.Key, out var postId))
                    {
                        users.AddRange(await _directory.GetUserIdsByPostIdsAsync([postId], ct));
                    }
                    break;
                case WorkflowAssigneeType.Spel:
                    users.AddRange(ResolveExpression(assignee.Key, initiatorId, variables));
                    break;
                case WorkflowAssigneeType.Manager:
                    AddOrgUsers(users, await ResolveManagerAsync(initiatorId, deptId, ct), initiatorId, allowSelf);
                    break;
                case WorkflowAssigneeType.DeptLeader:
                    AddOrgUsers(users, await ResolveDeptLeadersAsync(deptId, 1, 1, ct), initiatorId, allowSelf);
                    break;
                case WorkflowAssigneeType.LevelDept:
                    var deptLevels = WorkflowAssigneeStorage.ParseLevel(assignee.Key);
                    AddOrgUsers(users,
                        await ResolveDeptLeadersAsync(deptId, deptLevels.Start, deptLevels.End, ct),
                        initiatorId, allowSelf);
                    break;
                case WorkflowAssigneeType.LevelManager:
                    var managerLevels = WorkflowAssigneeStorage.ParseLevel(assignee.Key);
                    AddOrgUsers(users,
                        await ResolveManagerChainAsync(initiatorId, managerLevels.Start, managerLevels.End, ct),
                        initiatorId, allowSelf);
                    break;
                case WorkflowAssigneeType.FormUser:
                    users.AddRange(ResolveFormIds(assignee.Key, variables, "人员"));
                    break;
                case WorkflowAssigneeType.FormDept:
                    var formDeptIds = ResolveFormIds(assignee.Key, variables, "部门");
                    users.AddRange(await _directory.GetUserIdsByDeptIdsAsync(formDeptIds, true, ct));
                    break;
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

    /// <summary>组织类标识并入结果：默认剔除发起人本人（节点开启「允许自审」时保留）</summary>
    private static void AddOrgUsers(List<long> users, IReadOnlyList<long> resolved, long initiatorId, bool allowSelf)
    {
        foreach (var id in resolved)
        {
            if (id <= 0 || (!allowSelf && id == initiatorId))
            {
                continue;
            }
            users.Add(id);
        }
    }

    /// <summary>直属上级：优先 manager_id，未配置回退发起人所属部门负责人</summary>
    private async Task<IReadOnlyList<long>> ResolveManagerAsync(long initiatorId, long? deptId,
        CancellationToken ct)
    {
        var managerId = await _directory.GetUserManagerIdAsync(initiatorId, ct);
        if (managerId is > 0)
        {
            return [managerId.Value];
        }
        return await ResolveDeptLeadersAsync(deptId, 1, 1, ct);
    }

    /// <summary>部门逐级负责人：链路自身 → 根，取 [start,end] 层级（1 基），未配置负责人的层级跳过</summary>
    private async Task<IReadOnlyList<long>> ResolveDeptLeadersAsync(long? deptId, int start, int? end,
        CancellationToken ct)
    {
        if (deptId is not { } id || id <= 0)
        {
            return [];
        }

        var chain = await _directory.GetDeptChainAsync(id, ct);
        if (chain.Count == 0)
        {
            return [];
        }
        var upper = Math.Min(end ?? chain.Count, chain.Count);
        if (start > upper)
        {
            return [];
        }
        var levels = chain.Skip(start - 1).Take(upper - start + 1).ToArray();
        return await _directory.GetDeptLeaderIdsAsync(levels, ct);
    }

    /// <summary>汇报线逐级上级：从发起人沿 manager_id 向上，取 [start,end] 层级，链路中断即停止</summary>
    private async Task<IReadOnlyList<long>> ResolveManagerChainAsync(long initiatorId, int start, int? end,
        CancellationToken ct)
    {
        var result = new List<long>();
        var visited = new HashSet<long> { initiatorId };
        var cursor = initiatorId;
        var upper = end ?? WorkflowAssigneeStorage.MaxLevel;
        for (var level = 1; level <= upper; level++)
        {
            var managerId = await _directory.GetUserManagerIdAsync(cursor, ct);
            if (managerId is not { } manager || manager <= 0 || !visited.Add(manager))
            {
                break;
            }
            if (level >= start)
            {
                result.Add(manager);
            }
            cursor = manager;
        }
        return result;
    }

    /// <summary>按 formData 路径读取办理人字段并展开单值/多值为 ID 集合</summary>
    private static List<long> ResolveFormIds(string path, IReadOnlyDictionary<string, object?>? variables,
        string label)
    {
        if (!WorkflowConditionPath.Parse(path).TryResolve(variables, out var value) || value is null)
        {
            throw new DomainException($"办理人表单{label}字段[{path}]未填写，无法解析办理人");
        }
        var ids = WorkflowAssigneeStorage.ToUserIds(value);
        if (ids.Count == 0)
        {
            throw new DomainException($"办理人表单{label}字段[{path}]未解析到有效{label}，请检查填写内容");
        }
        return ids;
    }

    /// <summary>读取流程变量中的长整型值（兼容 long/int/字符串/JsonElement）</summary>
    private static long? ReadLong(IReadOnlyDictionary<string, object?>? variables, string key)
    {
        if (variables is null || !variables.TryGetValue(key, out var value) || value is null)
        {
            return null;
        }
        return value switch
        {
            long typed => typed,
            int typed => typed,
            short typed => typed,
            decimal typed when typed == decimal.Truncate(typed) => (long)typed,
            double typed when typed == Math.Truncate(typed) => (long)typed,
            System.Text.Json.JsonElement element when element.ValueKind == System.Text.Json.JsonValueKind.Number
                => element.TryGetInt64(out var number) ? number : null,
            System.Text.Json.JsonElement element when element.ValueKind == System.Text.Json.JsonValueKind.String
                => long.TryParse(element.GetString(), out var parsed) ? parsed : null,
            string text => long.TryParse(text, out var parsed) ? parsed : null,
            _ => null
        };
    }

    /// <summary>
    /// 求值办理人表达式：<c>${变量}</c> 取变量、<c>#{@bean.method(...)}</c> 调 Bean，
    /// 结果按源 afterEval 语义转用户 id（数字/逗号串/集合均可）。
    /// </summary>
    private List<long> ResolveExpression(string expression, long initiatorId,
        IReadOnlyDictionary<string, object?>? variables)
    {
        var scope = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (variables is not null)
        {
            foreach (var (key, item) in variables)
            {
                scope[key] = item;
            }
        }
        scope.TryAdd(WorkflowConstants.Initiator, initiatorId);

        object? result;
        try
        {
            result = WorkflowCondition.EvaluateTemplate(expression, scope, _beans);
        }
        catch (DomainException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new DomainException($"办理人表达式[{expression}]求值失败：{ex.Message}");
        }

        var ids = WorkflowAssigneeStorage.ToUserIds(result);
        if (ids.Count == 0)
        {
            throw new DomainException($"办理人表达式[{expression}]未解析到用户，请检查表达式与流程变量");
        }
        return ids;
    }
}
