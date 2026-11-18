namespace RuoYi.Api.Contracts.Querying;

/// <summary>分页请求（不依赖 ORM 的中性分页模型，供数据访问层适配）</summary>
public sealed record PageRequest(int PageNum, int PageSize, IReadOnlyList<OrderByItem>? OrderBy = null)
{
    public static PageRequest Of(PageQuery query)
    {
        var pageNum = query.PageNum ?? PageQuery.DEFAULT_PAGE_NUM;
        var pageSize = query.PageSize ?? PageQuery.DEFAULT_PAGE_SIZE;
        if (pageNum <= 0)
        {
            pageNum = PageQuery.DEFAULT_PAGE_NUM;
        }
        return new PageRequest(pageNum, pageSize, query.BuildOrderItems());
    }
}
