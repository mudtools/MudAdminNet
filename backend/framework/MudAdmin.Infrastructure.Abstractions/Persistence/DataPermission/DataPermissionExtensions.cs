using System.Linq.Expressions;

using FreeSql;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;

/// <summary>
/// 数据权限拦截（对应源 @DataPermission 拦截器 → ISelect 表达式树，docs/需求说明-01-系统基础设施.md）。
/// 多角色语义与源 PlusDataPermissionHandler 一致：逐角色生成条件后 OR 合成（并集），
/// 任一参与角色为 ALL 即整体放行；参与角色取自 LoginUser.DataScopeRoleMap[permissionKey]，
/// 无映射时回退全部角色。
/// 位于基础设施层：表达式树是 FreeSql ISelect 的产物，ORM 类型不得上浮到应用层。
/// 必须走 ISelect 表达式（全局过滤器/表达式对原生 SQL 旁路不生效）。
/// </summary>
public static class DataPermissionExtensions
{
    /// <summary>
    /// 对查询应用当前用户的数据权限（异步：自定义/部门树范围需要查库）。
    /// </summary>
    /// <param name="select">目标查询</param>
    /// <param name="currentUser">当前用户上下文</param>
    /// <param name="dataScopeService">数据范围解析服务</param>
    /// <param name="deptIdSelector">实体部门列（如 x =&gt; x.DeptId）</param>
    /// <param name="userIdSelector">实体用户列（如 x =&gt; x.UserId）</param>
    /// <param name="permissionKey">菜单权限码（如 system:user:list），用于从 LoginUser.DataScopeRoleMap 解析当前角色集合</param>
    /// <param name="ct">取消令牌</param>
    public static Task<ISelect<T>> ApplyDataPermissionAsync<T>(
        this ISelect<T> select,
        ICurrentUser currentUser,
        IDataScopeService dataScopeService,
        Expression<Func<T, long?>> deptIdSelector,
        Expression<Func<T, long?>> userIdSelector,
        string? permissionKey = null,
        CancellationToken ct = default) where T : class
        => ApplyCoreAsync(select, currentUser, dataScopeService, deptIdSelector, userIdSelector, permissionKey, ct);

    /// <summary>
    /// 仅部门列的查询（如 sys_dept 列表：源 @DataPermission 只声明 deptName 列）：
    /// 与源 PlusDataPermissionHandler 语义一致 —— 模板中不含用户列的 SELF（以及无 elseSql 的兜底）
    /// 一律退化为 <c>1 = 0</c>；DEPT_AND_CHILD_OR_SELF 退化为"部门及以下"（源端 SPEL 中 #userName 缺省为 -1，
    /// 实际只剩 dept_id IN (...) 生效）。多角色仍按 OR 合成。
    /// </summary>
    public static Task<ISelect<T>> ApplyDeptDataPermissionAsync<T>(
        this ISelect<T> select,
        ICurrentUser currentUser,
        IDataScopeService dataScopeService,
        Expression<Func<T, long?>> deptIdSelector,
        string? permissionKey = null,
        CancellationToken ct = default) where T : class
        => ApplyCoreAsync(select, currentUser, dataScopeService, deptIdSelector, null, permissionKey, ct);

    /// <summary>
    /// 构建数据权限谓词（不直接套用到查询）。返回 null 表示当前用户不受数据范围限制
    /// （超管 / 全部数据权限 / 无参与角色 / 未登录）。调用方可将其与所有者、授权 ID 集合做 OR 组合。
    /// </summary>
    public static async Task<Expression<Func<T, bool>>?> BuildAsync<T>(
        ICurrentUser currentUser,
        IDataScopeService dataScopeService,
        Expression<Func<T, long?>> deptIdSelector,
        Expression<Func<T, long?>> userIdSelector,
        string? permissionKey = null,
        CancellationToken ct = default) where T : class
        => await BuildPredicateAsync(currentUser, dataScopeService, deptIdSelector, userIdSelector, permissionKey, ct);

    private static async Task<ISelect<T>> ApplyCoreAsync<T>(
        ISelect<T> select,
        ICurrentUser currentUser,
        IDataScopeService dataScopeService,
        Expression<Func<T, long?>> deptIdSelector,
        Expression<Func<T, long?>>? userIdSelector,
        string? permissionKey,
        CancellationToken ct) where T : class
    {
        var predicate = await BuildPredicateAsync(currentUser, dataScopeService, deptIdSelector, userIdSelector,
            permissionKey, ct);
        return predicate is null ? select : select.Where(predicate);
    }

    private static async Task<Expression<Func<T, bool>>?> BuildPredicateAsync<T>(
        ICurrentUser currentUser,
        IDataScopeService dataScopeService,
        Expression<Func<T, long?>> deptIdSelector,
        Expression<Func<T, long?>>? userIdSelector,
        string? permissionKey,
        CancellationToken ct) where T : class
    {
        var user = currentUser.LoginUser;
        // 超级管理员 / 未登录（匿名接口）不拦截
        if (user is null || currentUser.IsAdmin)
        {
            return null;
        }

        var roles = ParticipatingRoles(user, permissionKey);
        if (roles.Count == 0)
        {
            return null;
        }

        var conditions = new List<Expression<Func<T, bool>>>();
        var deptChildrenCache = new Dictionary<long, IReadOnlyList<long>>();
        foreach (var role in roles)
        {
            switch (DataScopeTypeExtensions.FindByCode(role.DataScope))
            {
                case DataScopeType.All:
                    // 任一参与角色为全部数据权限：OR 并集即全集，直接放行
                    return null;

                case DataScopeType.Custom:
                    {
                        var deptIds = await dataScopeService.GetRoleCustomAsync(role.RoleId, ct);
                        conditions.Add(deptIds.Count == 0 ? False<T>() : ContainsIn(deptIdSelector, deptIds));
                        break;
                    }

                case DataScopeType.Dept:
                    conditions.Add(user.DeptId is null ? False<T>() : Equal(deptIdSelector, user.DeptId));
                    break;

                case DataScopeType.DeptAndChild:
                    conditions.Add(await DeptSubtreeConditionAsync(dataScopeService, deptIdSelector, user.DeptId,
                        deptChildrenCache, ct));
                    break;

                case DataScopeType.Self:
                    // 仅部门列的模板无法解析用户列 → 该角色条件为 1 = 0（源端 elseSql）
                    conditions.Add(userIdSelector is null ? False<T>() : Equal(userIdSelector, user.UserId));
                    break;

                case DataScopeType.DeptAndChildOrSelf:
                    {
                        if (userIdSelector is null)
                        {
                            // 仅部门列：退化为"部门及以下"（源端 #userName 缺省 -1，本人条件不生效）
                            conditions.Add(await DeptSubtreeConditionAsync(dataScopeService, deptIdSelector,
                                user.DeptId, deptChildrenCache, ct));
                        }
                        else if (user.DeptId is not { } deptId)
                        {
                            conditions.Add(Equal(userIdSelector, user.UserId));
                        }
                        else
                        {
                            if (!deptChildrenCache.TryGetValue(deptId, out var deptIds))
                            {
                                deptIds = await dataScopeService.GetDeptAndChildAsync(deptId, ct);
                                deptChildrenCache[deptId] = deptIds;
                            }
                            conditions.Add(DeptAndChildOrSelf(deptIdSelector, userIdSelector, user.UserId, deptIds));
                        }
                        break;
                    }

                default:
                    // 未知/空白编码：该角色不贡献可见行（源端 elseSql "1 = 0"）
                    conditions.Add(False<T>());
                    break;
            }
        }

        return Or(conditions);
    }

    /// <summary>参与数据权限计算的角色：权限码映射子集优先，无映射回退全部角色</summary>
    private static List<RoleDto> ParticipatingRoles(LoginUser user, string? permissionKey)
    {
        if (!string.IsNullOrEmpty(permissionKey)
            && user.DataScopeRoleMap.TryGetValue(permissionKey, out var ids) && ids is { Count: > 0 })
        {
            var idSet = ids.ToHashSet();
            var matched = user.Roles.Where(r => idSet.Contains(r.RoleId)).ToList();
            if (matched.Count > 0)
            {
                return matched;
            }
        }
        return user.Roles.ToList();
    }

    /// <summary>部门及以下条件（部门为空或子树为空 → 1 = 0；同一部门子树查询按请求缓存）</summary>
    private static async Task<Expression<Func<T, bool>>> DeptSubtreeConditionAsync<T>(
        IDataScopeService dataScopeService,
        Expression<Func<T, long?>> deptIdSelector,
        long? deptId,
        Dictionary<long, IReadOnlyList<long>> cache,
        CancellationToken ct) where T : class
    {
        if (deptId is not { } id)
        {
            return False<T>();
        }
        if (!cache.TryGetValue(id, out var deptIds))
        {
            deptIds = await dataScopeService.GetDeptAndChildAsync(id, ct);
            cache[id] = deptIds;
        }
        return deptIds.Count == 0 ? False<T>() : ContainsIn(deptIdSelector, deptIds);
    }

    private static Expression<Func<T, bool>> False<T>() where T : class => _ => false;

    /// <summary>逐角色条件 OR 合成（参数统一后拼接，FreeSql 翻译为 OR 括号组）</summary>
    private static Expression<Func<T, bool>> Or<T>(List<Expression<Func<T, bool>>> conditions) where T : class
    {
        var parameter = conditions[0].Parameters[0];
        Expression? body = null;
        foreach (var condition in conditions)
        {
            var rebound = ExpressionRebinder.ReplaceParameter(condition.Body, condition.Parameters[0], parameter);
            body = body is null ? rebound : Expression.OrElse(body, rebound);
        }
        return Expression.Lambda<Func<T, bool>>(body!, parameter);
    }

    private static Expression<Func<T, bool>> Equal<T>(Expression<Func<T, long?>> member, long? value) where T : class
    {
        var parameter = member.Parameters[0];
        var equal = Expression.Equal(member.Body, Expression.Constant(value, typeof(long?)));
        return Expression.Lambda<Func<T, bool>>(equal, parameter);
    }

    private static Expression<Func<T, bool>> DeptAndChildOrSelf<T>(Expression<Func<T, long?>> deptId,
        Expression<Func<T, long?>> userId, long? currentUserId, IReadOnlyList<long> deptIds) where T : class
    {
        var parameter = deptId.Parameters[0];

        // 两个 selector 的参数实例不同，需将 userId.Body 的参数统一为 parameter
        var userIdBody = ExpressionRebinder.ReplaceParameter(userId.Body, userId.Parameters[0], parameter);
        var selfCondition = Expression.Equal(userIdBody, Expression.Constant(currentUserId, typeof(long?)));

        Expression body = selfCondition;
        if (deptIds.Count > 0)
        {
            var contains = Expression.Call(
                typeof(Enumerable),
                nameof(Enumerable.Contains),
                [typeof(long)],
                Expression.Constant(deptIds.Select(v => (long)v).ToArray()),
                Expression.Convert(deptId.Body, typeof(long)));
            body = Expression.OrElse(contains, selfCondition);
        }

        return Expression.Lambda<Func<T, bool>>(body, parameter);
    }

    /// <summary>构建 list.Contains(member) 表达式（FreeSql 翻译为 IN 参数化）</summary>
    private static Expression<Func<T, bool>> ContainsIn<T>(Expression<Func<T, long?>> member,
        IReadOnlyList<long> values) where T : class
    {
        var parameter = member.Parameters[0];
        // Convert(member) 为 long 后调用 Enumerable.Contains(long[])
        var contains = Expression.Call(
            typeof(Enumerable),
            nameof(Enumerable.Contains),
            [typeof(long)],
            Expression.Constant(values.Select(v => (long)v).ToArray()),
            Expression.Convert(member.Body, typeof(long)));
        return Expression.Lambda<Func<T, bool>>(contains, parameter);
    }
}

/// <summary>表达式树参数统一（不同 lambda 的同名参数系不同实例，合并前需重绑）</summary>
internal static class ExpressionRebinder
{
    /// <summary>用 targetParameter 替换 expression 中出现的 sourceParameter</summary>
    public static Expression ReplaceParameter(Expression expression, ParameterExpression sourceParameter,
        ParameterExpression targetParameter)
        => new ParameterReplacer(sourceParameter, targetParameter).Visit(expression);

    private sealed class ParameterReplacer(ParameterExpression source, ParameterExpression target) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node)
            => ReferenceEquals(node, source) ? target : base.VisitParameter(node);
    }
}