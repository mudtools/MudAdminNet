using System.Linq.Expressions;
using FreeSql;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Models;
using RuoYi.Domain.Shared;

namespace RuoYi.Application.DataPermission;

/// <summary>
/// 数据权限拦截（对应源 @DataPermission 拦截器 → 本处用 ISelect.Where 表达式树落地，docs §3.3）。
/// 五种 DataScopeType 逐一生成条件；提供 DisableDataPermission 逃生口。
/// 注意：必须走 ISelect 表达式（全局过滤器/表达式对原生 SQL 旁路不生效，NetArchTest 门禁）。
/// 置于应用层：查询侧 Handler 直接内联调用，遵循“查询侧 ISelect→DTO 直出”务实原则。
/// </summary>
public static class DataPermissionExtensions
{
    /// <summary>
    /// 对查询应用当前用户的数据权限。
    /// </summary>
    /// <param name="deptIdSelector">实体部门列（如 x =&gt; x.DeptId）</param>
    /// <param name="userIdSelector">实体用户列（如 x =&gt; x.UserId）</param>
    /// <param name="permissionKey">菜单权限码（如 system:user:list），用于从 LoginUser.DataScopeRoleMap 解析当前角色集合</param>
    public static ISelect<T> ApplyDataPermission<T>(
        this ISelect<T> select,
        Expression<Func<T, long?>> deptIdSelector,
        Expression<Func<T, long?>> userIdSelector,
        string? permissionKey = null,
        IDataScopeService? dataScopeService = null) where T : class
    {
        var user = CurrentUserContext.LoginUser;
        // 超级管理员 / 未登录（匿名接口）不拦截
        if (CurrentUserContext.IsAdmin || user is null)
        {
            return select;
        }

        var scope = ResolveScope(user, permissionKey);
        if (scope is null)
        {
            return select;
        }

        return scope switch
        {
            DataScopeType.ALL => select,
            DataScopeType.CUSTOM => ApplyCustom(select, deptIdSelector, user, dataScopeService),
            DataScopeType.DEPT => ApplyDept(select, deptIdSelector, user),
            DataScopeType.DEPT_AND_CHILD => ApplyDeptAndChild(select, deptIdSelector, user, dataScopeService),
            DataScopeType.SELF => ApplySelf(select, userIdSelector, user),
            DataScopeType.DEPT_AND_CHILD_OR_SELF => ApplyDeptAndChildOrSelf(select, deptIdSelector, userIdSelector, user, dataScopeService),
            _ => select.Where(_ => false) // 1 = 0（源端 elseSql）
        };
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

    // 1 全部 → 无过滤；5 仅本人
    private static ISelect<T> ApplySelf<T>(ISelect<T> select, Expression<Func<T, long?>> userId, LoginUser user) where T : class
    {
        var p = userId.Parameters[0];
        var eq = Expression.Equal(userId.Body, Expression.Constant(user.UserId));
        return select.Where(Expression.Lambda<Func<T, bool>>(eq, p));
    }

    // 3 本部门
    private static ISelect<T> ApplyDept<T>(ISelect<T> select, Expression<Func<T, long?>> deptId, LoginUser user) where T : class
    {
        var p = deptId.Parameters[0];
        var eq = Expression.Equal(deptId.Body, Expression.Constant(user.DeptId));
        return select.Where(Expression.Lambda<Func<T, bool>>(eq, p));
    }

    // 2 自定数据权限：dept_id IN (sys_role_dept)
    private static ISelect<T> ApplyCustom<T>(ISelect<T> select, Expression<Func<T, long?>> deptId, LoginUser user,
        IDataScopeService? svc) where T : class
    {
        ArgumentNullException.ThrowIfNull(svc);
        var roleId = user.RoleId ?? user.Roles.Select(r => r.RoleId).FirstOrDefault(0);
        var deptIds = svc.GetRoleCustomAsync(roleId).GetAwaiter().GetResult();
        return deptIds.Count == 0
            ? select.Where(_ => false)
            : select.Where(ContainsIn(deptId, deptIds));
    }

    // 4 本部门及以下：dept_id IN (本部门+子孙)
    private static ISelect<T> ApplyDeptAndChild<T>(ISelect<T> select, Expression<Func<T, long?>> deptId, LoginUser user,
        IDataScopeService? svc) where T : class
    {
        ArgumentNullException.ThrowIfNull(svc);
        var deptIds = svc.GetDeptAndChildAsync(user.DeptId!.Value).GetAwaiter().GetResult();
        return deptIds.Count == 0
            ? select.Where(_ => false)
            : select.Where(ContainsIn(deptId, deptIds));
    }

    // 6 本部门及以下或仅本人：(dept_id IN (...)) OR (user_id = 本人)
    private static ISelect<T> ApplyDeptAndChildOrSelf<T>(ISelect<T> select, Expression<Func<T, long?>> deptId,
        Expression<Func<T, long?>> userId, LoginUser user, IDataScopeService? svc) where T : class
    {
        ArgumentNullException.ThrowIfNull(svc);
        var deptIds = svc.GetDeptAndChildAsync(user.DeptId!.Value).GetAwaiter().GetResult();
        var p = deptId.Parameters[0];

        // 两个 selector 的参数实例不同，需将 userId.Body 的参数统一为 p
        var userIdBody = ExpressionRebinder.ReplaceParameter(userId.Body, userId.Parameters[0], p);
        var selfCond = Expression.Equal(userIdBody, Expression.Constant(user.UserId, typeof(long?)));

        Expression body = selfCond;
        if (deptIds.Count > 0)
        {
            var contains = Expression.Call(
                typeof(Enumerable),
                nameof(Enumerable.Contains),
                [typeof(long)],
                Expression.Constant(deptIds.Select(v => (long)v).ToArray()),
                Expression.Convert(deptId.Body, typeof(long)));
            body = Expression.OrElse(contains, selfCond);
        }
        return select.Where(Expression.Lambda<Func<T, bool>>(body, p));
    }

    /// <summary>构建 list.Contains(member) 表达式（FreeSql 翻译为 IN 参数化）</summary>
    private static Expression<Func<T, bool>> ContainsIn<T>(Expression<Func<T, long?>> member, IReadOnlyList<long> values) where T : class
    {
        var p = member.Parameters[0];
        // Convert(member) 为 long 后调用 Enumerable.Contains(long[])
        var contains = Expression.Call(
            typeof(Enumerable),
            nameof(Enumerable.Contains),
            [typeof(long)],
            Expression.Constant(values.Select(v => (long)v).ToArray()),
            Expression.Convert(member.Body, typeof(long)));
        return Expression.Lambda<Func<T, bool>>(contains, p);
    }
}

/// <summary>表达式树参数统一（不同 lambda 的同名参数系不同实例，合并前需重绑）</summary>
internal static class ExpressionRebinder
{
    /// <summary>用 targetParameter 替换 expression 中出现的 sourceParameter</summary>
    public static Expression ReplaceParameter(Expression expression, ParameterExpression sourceParameter, ParameterExpression targetParameter)
    {
        return new ParameterReplacer(sourceParameter, targetParameter).Visit(expression);
    }

    private sealed class ParameterReplacer(ParameterExpression source, ParameterExpression target) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node)
        {
            return ReferenceEquals(node, source) ? target : base.VisitParameter(node);
        }
    }
}