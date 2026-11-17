using FreeSql;
using RuoYi.Application.Tool.Ports;
using RuoYi.Domain.Tool;

namespace RuoYi.Infrastructure.Persistence.Repositories;

/// <summary>
/// 代码生成表仓储（gen_table + gen_table_column 随聚合维护）。
/// 列在主表插入后按 table_id 批量写入；删除同时清理列（源端 deleteTableByIds 语义）。
/// </summary>
public sealed class GenTableRepository(IFreeSql fsql, DbSession session) : IGenTableRepository
{
    public async Task<GenTable?> GetAsync(long tableId, CancellationToken ct = default)
    {
        var table = await SelectTable().Where(a => a.TableId == tableId).FirstAsync(ct);
        if (table is null)
        {
            return null;
        }

        var columns = await SelectColumn().Where(a => a.TableId == tableId)
            .OrderBy(a => a.Sort)
            .ToListAsync(ct);
        table.SetColumns(columns);
        return table;
    }

    public async Task<bool> ExistsByTableNameAsync(string tableName, CancellationToken ct = default)
        => await SelectTable().Where(a => a.TableName == tableName).AnyAsync(ct);

    public async Task AddAsync(GenTable entity, CancellationToken ct = default)
    {
        await Insert(entity).ExecuteAffrowsAsync(ct);

        var columns = entity.Columns.ToList();
        if (columns.Count == 0)
        {
            return;
        }

        foreach (var column in columns)
        {
            column.TableId = entity.TableId;
        }

        var insert = session.Transaction is null ? fsql.Insert(columns) : session.Transaction.Insert(columns);
        await insert.ExecuteAffrowsAsync(ct);
    }

    public async Task<int> DeleteAsync(IReadOnlyCollection<long> tableIds, CancellationToken ct = default)
    {
        var idArray = tableIds as long[] ?? tableIds.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        var deleteColumns = session.Transaction is null
            ? fsql.Delete<GenTableColumn>()
            : session.Transaction.Delete<GenTableColumn>();
        await deleteColumns.Where(a => idArray.Contains(a.TableId)).ExecuteAffrowsAsync(ct);

        var deleteTables = session.Transaction is null
            ? fsql.Delete<GenTable>()
            : session.Transaction.Delete<GenTable>();
        return await deleteTables.Where(a => idArray.Contains(a.TableId)).ExecuteAffrowsAsync(ct);
    }

    private IInsert<GenTable> Insert(GenTable entity)
        => session.Transaction is null ? fsql.Insert(entity) : session.Transaction.Insert(entity);

    private ISelect<GenTable> SelectTable()
        => session.Transaction is null ? fsql.Select<GenTable>() : session.Transaction.Select<GenTable>();

    private ISelect<GenTableColumn> SelectColumn()
        => session.Transaction is null ? fsql.Select<GenTableColumn>() : session.Transaction.Select<GenTableColumn>();
}
