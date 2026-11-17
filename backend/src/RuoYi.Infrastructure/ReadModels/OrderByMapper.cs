using System.Reflection;
using RuoYi.Api.Contracts.Querying;
using RuoYi.SharedKernel.Exceptions;
using RuoYi.SharedKernel.Utils;

namespace RuoYi.Infrastructure.ReadModels;

/// <summary>
/// 排序字段白名单映射：把前端传入的列名映射为实体属性名。
/// 取代共享内核里的 SqlUtil（正则转义）：只有真实存在的属性才能进入 FreeSql 的
/// <c>OrderByPropertyName</c>，非法输入返回业务错误而不是生成可疑 SQL 或 500。
/// </summary>
public static class OrderByMapper
{
    /// <summary>按实体元数据校验并规范化排序项</summary>
    public static IReadOnlyList<OrderByItem> Map<T>(PageRequest request) where T : class
    {
        var items = request.OrderBy;
        if (items is null || items.Count == 0)
        {
            return [];
        }

        var properties = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        var result = new List<OrderByItem>(items.Count);
        foreach (var item in items)
        {
            var column = item.Column.Trim();
            if (column.Length == 0)
            {
                throw new ServiceException("排序参数有误");
            }

            var property = properties.FirstOrDefault(p =>
                string.Equals(p.Name, column, StringComparison.OrdinalIgnoreCase)
                || string.Equals(StringUtils.ToUnderScoreCase(p.Name), column, StringComparison.OrdinalIgnoreCase));
            if (property is null)
            {
                throw new ServiceException("排序参数有误");
            }

            result.Add(new OrderByItem(property.Name, item.Ascending));
        }
        return result;
    }
}
