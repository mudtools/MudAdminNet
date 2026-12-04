using System.Linq.Expressions;

namespace MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;

/// <summary>谓词组合助手：把两个不同参数实例的 lambda 合并为一个（参数经 ExpressionRebinder 统一）。</summary>
public static class PredicateCombinator
{
    public static Expression<Func<T, bool>> Or<T>(
        Expression<Func<T, bool>> left,
        Expression<Func<T, bool>> right)
    {
        var parameter = left.Parameters[0];
        var rightBody = ExpressionRebinder.ReplaceParameter(right.Body, right.Parameters[0], parameter);
        return Expression.Lambda<Func<T, bool>>(Expression.OrElse(left.Body, rightBody), parameter);
    }

    public static Expression<Func<T, bool>> And<T>(
        Expression<Func<T, bool>> left,
        Expression<Func<T, bool>> right)
    {
        var parameter = left.Parameters[0];
        var rightBody = ExpressionRebinder.ReplaceParameter(right.Body, right.Parameters[0], parameter);
        return Expression.Lambda<Func<T, bool>>(Expression.AndAlso(left.Body, rightBody), parameter);
    }
}
