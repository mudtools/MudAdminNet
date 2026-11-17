using System.Text.RegularExpressions;
using RuoYi.SharedKernel.Exceptions;
using RuoYi.SharedKernel.Utils;

namespace RuoYi.Api.Contracts.Querying;

/// <summary>
/// 分页查询契约（与源端 PageQuery 对齐）：pageNum / pageSize / orderByColumn / isAsc。
/// 属于接口层契约（Controller 绑定 + Query 入参），不含任何 SQL 语义：
/// 列名合法性由使用方（Infrastructure.ReadModels.OrderByMapper）按实体元数据校验，
/// 契约层只做参数形态检查。
/// </summary>
public partial class PageQuery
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

    /// <summary>排序字段长度上限（参数形态检查）</summary>
    private const int MAX_ORDER_BY_LENGTH = 100;

    /// <summary>允许的排序参数形态：字母/数字/下划线/空格/逗号（不含括号、引号、分号等）</summary>
    [GeneratedRegex("[^a-zA-Z0-9_ ,]")]
    private static partial Regex OrderByShapeRegex();

    /// <summary>
    /// 解析为排序描述列表。
    /// 用法：{isAsc:"asc,desc",orderByColumn:"id,createTime"} → id asc, create_time desc
    /// </summary>
    public IReadOnlyList<OrderByItem> BuildOrderItems()
    {
        if (StringUtils.IsBlank(OrderByColumn) || StringUtils.IsBlank(IsAsc))
        {
            return [];
        }

        var orderBy = OrderByColumn!.Trim();
        if (orderBy.Length > MAX_ORDER_BY_LENGTH)
        {
            throw new ServiceException("排序参数有误");
        }
        orderBy = OrderByShapeRegex().Replace(orderBy, string.Empty);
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
            list.Add(isAscStr switch
            {
                "asc" => new OrderByItem(orderByStr, Ascending: true),
                "desc" => new OrderByItem(orderByStr, Ascending: false),
                _ => throw new ServiceException("排序参数有误")
            });
        }
        return list;
    }
}

/// <summary>排序项（中性描述，不绑定 ORM）</summary>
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
