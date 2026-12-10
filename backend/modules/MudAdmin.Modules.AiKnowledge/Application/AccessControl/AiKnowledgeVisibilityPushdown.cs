using System.Linq.Expressions;
using System.Reflection;

using FreeSql;

using MudAdmin.Modules.AiKnowledge.Domain;
using AiKnowledgeEntity = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Application.AccessControl;

/// <summary>
/// 把知识库可见性谓词构造为跨库 <c>EXISTS</c> 下推表达式：
/// <code>child =&gt; fsql.Select&lt;AiKnowledge&gt;().Where(a =&gt; 可见性 &amp;&amp; a.Id == child.KnowledgeId).Any()</code>。
///
/// <para><b>为什么不用更自然的写法：</b>FreeSql 3.5.312 翻译「外部表达式对象」（捕获的
/// <see cref="ISelect{T}"/> 变量或 <see cref="Expression{Func{T,Boolean}}"/> 变量）嵌入另一个查询的
/// <c>Any()</c> 时，会把内部 Where 条件错误绑定到外层表别名，生成恒假条件并静默返回空集。只有当
/// 可见性条件与相关性条件出现在同一条内联 lambda 字面量中时才正确；而可见性由守卫异步构造，
/// 无法写成字面量，因此这里按 C# 编译器对内联 lambda 的产物同形手工组装表达式树（含参数重绑）。</para>
/// </summary>
public static class AiKnowledgeVisibilityPushdown
{
    private static readonly MethodInfo FsqlSelectMethod = typeof(IFreeSql).GetMethods()
        .Single(m => m.Name == nameof(IFreeSql.Select) && m.IsGenericMethodDefinition
                     && m.GetParameters().Length == 0);
    private static readonly MethodInfo SelectWhereMethod = typeof(ISelect<AiKnowledgeEntity>).GetMethods()
        .Single(m => m.Name == nameof(ISelect<AiKnowledgeEntity>.Where)
                     && m.GetParameters() is [var parameter]
                     && parameter.ParameterType == typeof(Expression<Func<AiKnowledgeEntity, bool>>));
    private static readonly MethodInfo SelectAnyMethod =
        typeof(ISelect0<ISelect<AiKnowledgeEntity>, AiKnowledgeEntity>).GetMethods()
            .Single(m => m.Name == nameof(ISelect0<ISelect<AiKnowledgeEntity>, AiKnowledgeEntity>.Any)
                         && m.GetParameters().Length == 0);

    /// <summary>构造 <paramref name="child"/> 行在指定 <paramref name="knowledgeId"/> 列上命中可见库的存在性谓词。</summary>
    public static Expression<Func<TChild, bool>> Exists<TChild>(IFreeSql fsql,
        Expression<Func<AiKnowledgeEntity, bool>> visibility,
        Expression<Func<TChild, long>> knowledgeId)
    {
        var child = Expression.Parameter(typeof(TChild), "doc");
        var row = Expression.Parameter(typeof(AiKnowledgeEntity), "a");
        var whereBody = Expression.AndAlso(
            RebindParameter(visibility.Body, visibility.Parameters[0], row),
            Expression.Equal(Expression.Property(row, nameof(AiKnowledgeEntity.Id)),
                RebindParameter(knowledgeId.Body, knowledgeId.Parameters[0], child)));
        var rowLambda = Expression.Lambda(whereBody, row);
        // Expression.Call(MethodInfo, ...) 只接受静态方法，实例方法必须用带 instance 的重载。
        var selectCall = Expression.Call(Expression.Constant(fsql, typeof(IFreeSql)),
            FsqlSelectMethod.MakeGenericMethod(typeof(AiKnowledgeEntity)));
        var whereCall = Expression.Call(selectCall, SelectWhereMethod, Expression.Quote(rowLambda));
        var anyCall = Expression.Call(whereCall, SelectAnyMethod);
        return Expression.Lambda<Func<TChild, bool>>(anyCall, child);
    }

    private static Expression RebindParameter(Expression expression, ParameterExpression from,
        ParameterExpression to)
        => new ParameterReplacer(from, to).Visit(expression);

    private sealed class ParameterReplacer(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node)
            => node == from ? to : base.VisitParameter(node);
    }
}
