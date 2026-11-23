using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dtos.Tool;
using MudAdmin.Application.Tool.Ports;
using MudAdmin.Domain.Tool;

namespace MudAdmin.Application.Tool;

/// <summary>修改生成配置（对应源 PUT /tool/gen）：表配置 + 逐列勾选/字典/查询方式整体替换</summary>
public sealed record UpdateGenTableCommand(GenTableVo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>删除生成表（对应源 DELETE /tool/gen/{tableIds}）</summary>
public sealed record DeleteGenTableCommand(long[] TableIds) : ICommand<object?>, ITransactionalCommand;

/// <summary>同步表结构（对应源 GET /tool/gen/synchDb/{tableId}）：重读列，按列名保留既有配置，库中已删列随整体替换清理</summary>
public sealed record SyncGenTableCommand(long TableId) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改配置 Handler</summary>
public sealed class UpdateGenTableCommandHandler(IGenTableRepository repository)
    : ICommandHandler<UpdateGenTableCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateGenTableCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var entity = await repository.GetAsync(body.TableId, cancellationToken)
                     ?? throw new ServiceException("表不存在，无法修改");

        entity.UpdateConfig(body.TableComment, body.ClassName, body.TplCategory, body.PackageName,
            body.ModuleName, body.BusinessName, body.FunctionName, body.FunctionAuthor, body.GenType,
            body.GenPath, body.Remark);

        // 列配置整体替换：以提交的列集合为准（前端生成配置页每次提交全量列）
        entity.SetColumns(body.Columns.Select(c => new GenTableColumn
        {
            ColumnId = c.ColumnId,
            TableId = body.TableId,
            ColumnName = c.ColumnName,
            ColumnComment = c.ColumnComment,
            ColumnType = c.ColumnType,
            JavaType = c.JavaType,
            JavaField = c.JavaField,
            IsPk = c.IsPk,
            IsIncrement = c.IsIncrement,
            IsRequired = c.IsRequired,
            IsInsert = c.IsInsert,
            IsEdit = c.IsEdit,
            IsList = c.IsList,
            IsQuery = c.IsQuery,
            QueryType = c.QueryType,
            HtmlType = c.HtmlType,
            DictType = c.DictType,
            Sort = c.Sort
        }));

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ServiceException("操作失败");
        }
        return null;
    }
}

/// <summary>删除 Handler</summary>
public sealed class DeleteGenTableCommandHandler(IGenTableRepository repository)
    : ICommandHandler<DeleteGenTableCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteGenTableCommand command, CancellationToken cancellationToken)
    {
        if (command.TableIds.Length > 0)
        {
            await repository.DeleteAsync(command.TableIds, cancellationToken);
        }
        return null;
    }
}

/// <summary>
/// 同步结构 Handler（源 synchDb(tableId)）：按主键加载聚合，重新读取数据库列，
/// 同名列沿用已有「是否列表/是否查询/字典/查询方式」等人工配置，新列使用默认派生值；
/// 库中已删除的列随仓储的整体替换被清理（源端 deleteByIds 语义）。
/// </summary>
public sealed class SyncGenTableCommandHandler(IGenDbTableReader reader, IGenTableRepository repository)
    : ICommandHandler<SyncGenTableCommand, object?>
{
    public async ValueTask<object?> Handle(SyncGenTableCommand command, CancellationToken cancellationToken)
    {
        var existingTable = await repository.GetAsync(command.TableId, cancellationToken)
                            ?? throw new ServiceException("业务表不存在，无法同步");

        var dbTable = await reader.GetTableAsync(existingTable.TableName, cancellationToken)
                      ?? throw new ServiceException("同步数据失败，原表结构不存在");

        var oldColumns = existingTable.Columns.ToDictionary(a => a.ColumnName ?? string.Empty, StringComparer.OrdinalIgnoreCase);
        var synced = dbTable.Columns.Select(c =>
        {
            var fresh = GenTableColumn.FromDbColumn(c.Name, c.Comment, c.DbType, c.IsPrimaryKey, c.IsIncrement,
                c.IsRequired, c.Sort);

            if (oldColumns.TryGetValue(c.Name, out var old))
            {
                fresh.ColumnId = old.ColumnId;
                fresh.IsList = old.IsList;
                fresh.IsQuery = old.IsQuery;
                fresh.QueryType = old.QueryType;
                fresh.HtmlType = old.HtmlType;
                fresh.DictType = old.DictType;
                fresh.IsInsert = old.IsInsert;
                fresh.IsEdit = old.IsEdit;
            }
            return fresh;
        }).ToList();

        existingTable.SetColumns(synced);
        if (!await repository.UpdateAsync(existingTable, cancellationToken))
        {
            throw new ServiceException("同步失败");
        }
        return null;
    }
}
