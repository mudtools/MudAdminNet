namespace MudAdmin.SharedKernel.Domain;

/// <summary>
/// 表格分页数据对象，与源端 PageResult 契约对齐：total:long / rows:Collection&lt;T&gt;。
/// 泛型类型只承载实例字段；构造入口统一放在非泛型 <see cref="PageResult"/> 上（泛型类型不声明静态成员，CA1000）。
/// </summary>
public class PageResult<T>(ICollection<T>? rows, long total)
{
    /// <summary>总记录数</summary>
    public long Total { get; set; } = total;

    /// <summary>列表数据（序列化字段名 rows）</summary>
    public ICollection<T> Rows { get; set; } = rows ?? [];
}

/// <summary>非泛型便捷入口：分页体构造（元素类型由实参推断）。</summary>
public static class PageResult
{
    /// <summary>按列表与总数构造</summary>
    public static PageResult<T> Build<T>(ICollection<T>? list, long total) => new(list, total);

    /// <summary>按列表构造（总数取列表长度）</summary>
    public static PageResult<T> Build<T>(ICollection<T>? list) => new(list, list?.Count ?? 0);

    /// <summary>空分页体</summary>
    public static PageResult<T> Build<T>() => new([], 0);
}
