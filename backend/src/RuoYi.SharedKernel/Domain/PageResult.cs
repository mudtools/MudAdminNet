namespace RuoYi.SharedKernel.Domain;

/// <summary>
/// 表格分页数据对象，与源端 PageResult 契约对齐：total:long / rows:Collection&lt;T&gt;。
/// </summary>
public class PageResult<T>
{
    /// <summary>总记录数</summary>
    public long Total { get; set; }

    /// <summary>列表数据（序列化字段名 rows）</summary>
    public ICollection<T> Rows { get; set; }

    public PageResult(ICollection<T>? rows, long total)
    {
        Rows = rows ?? [];
        Total = total;
    }

    private PageResult() : this([], 0) { }

    public static PageResult<T> Build(ICollection<T>? list, long total) => new(list, total);

    public static PageResult<T> Build(ICollection<T>? list) => new(list, list?.Count ?? 0);

    public static PageResult<T> Build() => new();
}