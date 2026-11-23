namespace MudAdmin.Api.Contracts.Querying;

/// <summary>分页请求（不依赖 ORM 的中性分页模型，供数据访问层适配）</summary>
public sealed record PageRequest(int PageNum, int PageSize, IReadOnlyList<OrderByItem>? OrderBy = null)
{
    public static PageRequest Of(PageQuery query)
    {
        var pageNum = query.PageNum ?? PageQuery.DefaultPageNum;
        var pageSize = query.PageSize ?? PageQuery.DefaultPageSize;
        if (pageNum <= 0)
        {
            pageNum = PageQuery.DefaultPageNum;
        }
        return new PageRequest(pageNum, pageSize, query.BuildOrderItems());
    }
}
