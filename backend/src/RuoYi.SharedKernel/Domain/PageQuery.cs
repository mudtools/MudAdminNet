using RuoYi.SharedKernel.Exceptions;
using RuoYi.SharedKernel.Utils;

namespace RuoYi.SharedKernel.Domain;

/// <summary>
/// 分页查询实体类，与源端 PageQuery 契约对齐。
/// 入参（Query 绑定，snake_case→camelCase）：pageNum / pageSize / orderByColumn / isAsc。
/// </summary>
public class PageQuery
{
    /// <summary>分页大小（默认查全部）</summary>
    public int? PageSize { get; set; }

    /// <summary>当前页数</summary>
    public int? PageNum { get; set; }

    /// <summary>排序列（逗号分隔，驼峰自动转下划线）</summary>
    public string? OrderByColumn { get; set; }

    /// <summary>排序方向 asc/desc（逗号分隔，兼容 ascending/descending）</summary>
    public string? IsAsc { get; set; }

    public const int DEFAULT_PAGE_NUM = 1;

    /// <summary>每页显示记录数 默认值 默认查全部</summary>
    public const int DEFAULT_PAGE_SIZE = int.MaxValue;

    /// <summary>
    /// 解析为排序描述列表（SqlUtil.escapeOrderBySql 白名单安全过滤）。
    /// 用法与源端一致：
    /// {isAsc:"asc",orderByColumn:"id"} → id asc
    /// {isAsc:"asc",orderByColumn:"id,createTime"} → id asc, create_time asc
    /// {isAsc:"asc,desc",orderByColumn:"id,createTime"} → id asc, create_time desc
    /// </summary>
    public IReadOnlyList<OrderByItem> BuildOrderItems()
    {
        if (StringUtils.IsBlank(OrderByColumn) || StringUtils.IsBlank(IsAsc))
        {
            return [];
        }

        var orderBy = SqlUtil.EscapeOrderBySql(OrderByColumn!);
        orderBy = StringUtils.ToUnderScoreCase(orderBy);

        // 兼容前端排序类型
        var orderDirection = StringUtils.ReplaceEach(IsAsc!, ["ascending", "descending"], ["asc", "desc"]);

        var orderByArr = orderBy.Split(StringUtils.SEPARATOR, StringSplitOptions.TrimEntries);
        var isAscArr = orderDirection.Split(StringUtils.SEPARATOR, StringSplitOptions.TrimEntries);
        if (isAscArr.Length != 1 && isAscArr.Length != orderByArr.Length)
        {
            throw new ServiceException("排序参数有误");
        }

        var list = new List<OrderByItem>(orderByArr.Length);
        for (var i = 0; i < orderByArr.Length; i++)
        {
            var orderByStr = orderByArr[i];
            var isAscStr = isAscArr.Length == 1 ? isAscArr[0] : isAscArr[i];
            switch (isAscStr)
            {
                case "asc":
                    list.Add(new OrderByItem(orderByStr, Ascending: true));
                    break;
                case "desc":
                    list.Add(new OrderByItem(orderByStr, Ascending: false));
                    break;
                default:
                    throw new ServiceException("排序参数有误");
            }
        }
        return list;
    }
}

/// <summary>排序项</summary>
public sealed record OrderByItem(string Column, bool Ascending);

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