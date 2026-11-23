using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>
/// 办理人解析（对应源 FlwTaskServiceImpl.convertPermissions + warm-flow ExpressionUtil）：
/// 把节点 permissionFlag 解析为实际用户 id，支持纯用户 id、"role:/dept:/post:" 前缀、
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
    public async Task<IReadOnlyList<long>> ResolveAsync(string? permissionFlag, long initiatorId,
        IReadOnlyDictionary<string, object?>? variables, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(permissionFlag))
        {
            throw new DomainException("节点未配置办理人，无法流转!");
        }

        var users = new List<long>();
        foreach (var token in SplitTokens(permissionFlag))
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
                    if (long.TryParse(assignee.Key, out var deptId))
                    {
                        users.AddRange(await _directory.GetUserIdsByDeptIdsAsync([deptId], true, ct));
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

    /// <summary>
    /// 求值办理人表达式：<c>${变量}</c> 取变量、<c>#{@bean.method(...)}</c> 调 Bean，
    /// 结果按源 afterEval 语义转用户 id（数字/逗号串/集合均可）。
    /// </summary>
    private IReadOnlyList<long> ResolveExpression(string expression, long initiatorId,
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

    /// <summary>
    /// 拆分办理人标识：逗号与源端 "@@" 为分隔符；<c>${...}</c>/<c>#{...}</c> 与括号内部不拆分。
    /// </summary>
    private static List<string> SplitTokens(string permissionFlag)
    {
        var tokens = new List<string>();
        var start = 0;
        var depth = 0;
        char quote = '\0';
        for (var index = 0; index < permissionFlag.Length; index++)
        {
            var current = permissionFlag[index];
            if (quote != '\0')
            {
                if (current == quote)
                {
                    quote = '\0';
                }
                continue;
            }
            if (current is '\'' or '"')
            {
                quote = current;
                continue;
            }
            if (current is '{' or '(')
            {
                depth++;
                continue;
            }
            if (current is '}' or ')')
            {
                if (depth > 0)
                {
                    depth--;
                }
                continue;
            }
            if (depth > 0)
            {
                continue;
            }
            if (current == ',')
            {
                AddToken(tokens, permissionFlag[start..index]);
                start = index + 1;
                continue;
            }
            if (current == '@' && index + 1 < permissionFlag.Length && permissionFlag[index + 1] == '@')
            {
                AddToken(tokens, permissionFlag[start..index]);
                index++;
                start = index + 1;
            }
        }
        AddToken(tokens, permissionFlag[start..]);
        return tokens;
    }

    private static void AddToken(List<string> tokens, string text)
    {
        var token = text.Trim();
        if (token.Length > 0)
        {
            tokens.Add(token);
        }
    }
}
