using System.Linq.Expressions;

using FreeSql;

using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Models;
using RuoYi.Api.Contracts.Security;
using RuoYi.Domain.Shared;

namespace RuoYi.Infrastructure.Persistence.DataPermission;

/// <summary>
/// 数据权限拦截（对应源 @DataPermission 拦截器 → ISelect 表达式树，docs §3.3）。
/// 五种 DataScopeType 逐一生成条件；提供 DisableDataPermission 逃生口。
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
    public static async Task<ISelect<T>> ApplyDataPermissionAsync<T>(
        this ISelect<T> select,
        ICurrentUser currentUser,
        IDataScopeService dataScopeService,
        Expression<Func<T, long?>> deptIdSelector,
        Expression<Func<T, long?>> userIdSelector,
        string? permissionKey = null,
        CancellationToken ct = default) where T : class
    {
        var user = currentUser.LoginUser;
        // 超级管理员 / 未登录（匿名接口）不拦截
        if (user is null || currentUser.IsAdmin)
        {
            return select;
        }

        var scope = ResolveScope(user, permissionKey);
        if (scope is null)
        {
            return select;
        }

        switch (scope.Value)
        {
            case DataScopeType.ALL:
                return select;

            case DataScopeType.CUSTOM:
                {
                    var roleId = user.RoleId ?? user.Roles.Select(r => r.RoleId).FirstOrDefault(0);
                    var deptIds = await dataScopeService.GetRoleCustomAsync(roleId, ct);
                    return deptIds.Count == 0
                        ? select.Where(_ => false)
                        : select.Where(ContainsIn(deptIdSelector, deptIds));
                }

            case DataScopeType.DEPT:
                return select.Where(Equal(deptIdSelector, user.DeptId));

            case DataScopeType.SELF:
                return select.Where(Equal(userIdSelector, user.UserId));

            case DataScopeType.DEPT_AND_CHILD:
                {
                    var deptIds = await dataScopeService.GetDeptAndChildAsync(user.DeptId!.Value, ct);
                    return deptIds.Count == 0
                        ? select.Where(_ => false)
                        : select.Where(ContainsIn(deptIdSelector, deptIds));
                }

            case DataScopeType.DEPT_AND_CHILD_OR_SELF:
                {
                    var deptIds = await dataScopeService.GetDeptAndChildAsync(user.DeptId!.Value, ct);
                    return select.Where(DeptAndChildOrSelf(deptIdSelector, userIdSelector, user.UserId, deptIds));
                }

            default:
                return select.Where(_ => false); // 1 = 0（源端 elseSql）
        }
    }

    /// <summary>
    /// 仅部门列的查询（如 sys_dept 列表：源 @DataPermission 只声明 deptName 列）：
    /// 与源 PlusDataPermissionHandler 语义一致 —— 模板中不含用户列的 SELF（以及无 elseSql 的兜底）
    /// 一律退化为 <c>1 = 0</c>；DEPT_AND_CHILD_OR_SELF 退化为"部门及以下"（源端 SPEL 中 #userName 缺省为 -1，
    /// 实际只剩 dept_id IN (...) 生效）。
    /// </summary>
    public static async Task<ISelect<T>> ApplyDeptDataPermissionAsync<T>(
        this ISelect<T> select,
        ICurrentUser currentUser,
        IDataScopeService dataScopeService,
        Expression<Func<T, long?>> deptIdSelector,
        string? permissionKey = null,
        CancellationToken ct = default) where T : class
    {
        var user = currentUser.LoginUser;
        if (user is null || currentUser.IsAdmin)
        {
            return select;
        }

        var scope = ResolveScope(user, permissionKey);
        if (scope is null)
        {
            return select;
        }

        switch (scope.Value)
        {
            case DataScopeType.ALL:
                return select;

            case DataScopeType.CUSTOM:
                {
                    var roleId = user.RoleId ?? user.Roles.Select(r => r.RoleId).FirstOrDefault(0);
                    var deptIds = await dataScopeService.GetRoleCustomAsync(roleId, ct);
                    return deptIds.Count == 0
                        ? select.Where(_ => false)
                        : select.Where(ContainsIn(deptIdSelector, deptIds));
                }

            case DataScopeType.DEPT:
                return user.DeptId is null
                    ? select.Where(_ => false)
                    : select.Where(Equal(deptIdSelector, user.DeptId));

            case DataScopeType.DEPT_AND_CHILD:
            case DataScopeType.DEPT_AND_CHILD_OR_SELF:
                {
                    if (user.DeptId is not { } deptId)
                    {
                        return select.Where(_ => false);
                    }
                    var deptIds = await dataScopeService.GetDeptAndChildAsync(deptId, ct);
                    return deptIds.Count == 0
                        ? select.Where(_ => false)
                        : select.Where(ContainsIn(deptIdSelector, deptIds));
                }

            case DataScopeType.SELF:
            default:
                // 源端模板 #userName 在仅有部门列的注解下无法解析 → elseSql "1 = 0"
                return select.Where(_ => false);
        }
    }

    /// <summary>从 LoginUser 解析当前生效的数据范围（相关角色中取最严格范围：数值越大的 DataScope 越严格）</summary>
    public static DataScopeType? ResolveScope(LoginUser user, string? permissionKey)
    {
        IList<long>? roleIds = null;
        if (!string.IsNullOrEmpty(permissionKey) &&
            user.DataScopeRoleMap.TryGetValue(permissionKey, out var ids) && ids is { Count: > 0 })
        {
            roleIds = ids;
        }
        else if (user.Roles.Count > 0)
        {
            roleIds = user.Roles.Select(r => r.RoleId).ToList();
        }
        else
        {
            return null;
        }

        // 在有数据权限映射的角色中，取最严格的 data_scope（值越大越严格：1全部 … 6本人）
        var scope = DataScopeType.DEPT_AND_CHILD_OR_SELF;
        var minValue = int.MaxValue;
        foreach (var rid in roleIds)
        {
            var role = user.Roles.FirstOrDefault(r => r.RoleId == rid);
            var code = DataScopeTypeExtensions.FindByCode(role?.DataScope) ?? DataScopeType.DEPT_AND_CHILD_OR_SELF;
            var v = (int)code;
            if (v < minValue)
            {
                minValue = v;
                scope = code;
            }
        }
        return scope;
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
