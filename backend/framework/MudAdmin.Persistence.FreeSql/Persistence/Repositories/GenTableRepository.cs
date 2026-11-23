using FreeSql;

using MudAdmin.Application.Tool.Ports;
using MudAdmin.Domain.Tool;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 代码生成表仓储（gen_table + gen_table_column 随聚合维护）。
/// 列在主表插入后按 table_id 批量写入；删除同时清理列（源端 deleteTableByIds 语义）。
/// </summary>
public sealed class GenTableRepository(IFreeSql fsql) : IGenTableRepository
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

    public async Task<GenTable?> GetByTableNameAsync(string tableName, CancellationToken ct = default)
    {
        var table = await SelectTable().Where(a => a.TableName == tableName).FirstAsync(ct);
        if (table is null)
        {
            return null;
        }

        var columns = await SelectColumn().Where(a => a.TableId == table.TableId)
            .OrderBy(a => a.Sort)
            .ToListAsync(ct);
        table.SetColumns(columns);
        return table;
    }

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

        var insert = fsql.Insert(columns);
        await insert.ExecuteAffrowsAsync(ct);
    }

    public async Task<bool> UpdateAsync(GenTable entity, CancellationToken ct = default)
    {
        var update = fsql.Update<GenTable>();
        var affected = await update
            .Set(a => a.TableComment, entity.TableComment)
            .Set(a => a.ClassName, entity.ClassName)
            .Set(a => a.TplCategory, entity.TplCategory)
            .Set(a => a.FrontendType, entity.FrontendType)
            .Set(a => a.PackageName, entity.PackageName)
            .Set(a => a.ModuleName, entity.ModuleName)
            .Set(a => a.BusinessName, entity.BusinessName)
            .Set(a => a.FunctionName, entity.FunctionName)
            .Set(a => a.FunctionAuthor, entity.FunctionAuthor)
            .Set(a => a.GenType, entity.GenType)
            .Set(a => a.GenPath, entity.GenPath)
            .Set(a => a.Options, entity.Options)
            .Set(a => a.Remark, entity.Remark)
            .Where(a => a.TableId == entity.TableId)
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        // 列定义整体替换（保留 column_id 由调用方决定：更新时按 column_id 复用，新增时置 0 由雪花填充）
        var deleteColumns = fsql.Delete<GenTableColumn>();
        await deleteColumns.Where(a => a.TableId == entity.TableId).ExecuteAffrowsAsync(ct);

        var columns = entity.Columns.ToList();
        if (columns.Count > 0)
        {
            var insert = fsql.Insert(columns);
            await insert.ExecuteAffrowsAsync(ct);
        }

        return true;
    }

    public async Task<int> DeleteAsync(IReadOnlyCollection<long> tableIds, CancellationToken ct = default)
    {
        var idArray = tableIds as long[] ?? tableIds.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        var deleteColumns = fsql.Delete<GenTableColumn>();
        await deleteColumns.Where(a => idArray.Contains(a.TableId)).ExecuteAffrowsAsync(ct);

        var deleteTables = fsql.Delete<GenTable>();
        return await deleteTables.Where(a => idArray.Contains(a.TableId)).ExecuteAffrowsAsync(ct);
    }

    private IInsert<GenTable> Insert(GenTable entity)
        => fsql.Insert(entity);

    private ISelect<GenTable> SelectTable()
        => fsql.Select<GenTable>();

    private ISelect<GenTableColumn> SelectColumn()
        => fsql.Select<GenTableColumn>();
}
