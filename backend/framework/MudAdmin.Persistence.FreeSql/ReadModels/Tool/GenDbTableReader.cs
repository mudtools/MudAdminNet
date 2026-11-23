using FreeSql;
using MudAdmin.Application.Tool.Ports;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Tool;

/// <summary>
/// 数据库表结构读取（FreeSql DbFirst）：跨 MySQL/SQLServer/PostgreSQL/Oracle 统一列元数据。
/// 主键/自增/必填通过 FreeSql 的列标记识别；排序取列在表中的定义顺序。
/// </summary>
public sealed class GenDbTableReader(IFreeSql fsql) : IGenDbTableReader
{
    public Task<GenDbTableInfo?> GetTableAsync(string tableName, CancellationToken ct = default)
    {
        var table = fsql.DbFirst.GetTablesByDatabase()
            .FirstOrDefault(a => string.Equals(a.Name, tableName, StringComparison.OrdinalIgnoreCase));
        if (table is null)
        {
            return Task.FromResult<GenDbTableInfo?>(null);
        }

        var columns = table.Columns
            .Select((column, index) => new GenDbColumnInfo(
                column.Name,
                column.Comment,
                column.CsType?.Name,
                column.IsPrimary,
                column.IsIdentity,
                !column.IsNullable,
                index + 1))
            .ToList();

        return Task.FromResult<GenDbTableInfo?>(new GenDbTableInfo(table.Name, table.Comment, columns));
    }
}
