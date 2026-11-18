using RuoYi.Api.Contracts.Commands;
using RuoYi.Api.Contracts.Context;
using RuoYi.Application.Behaviors;
using RuoYi.Application.Tool.Ports;
using RuoYi.Domain.Tool;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Application.Tool;

/// <summary>
/// 导入数据库表（对应源 POST /tool/gen/importTable?tables=a,b&dataName=master）：
/// 逐表读取结构 → 建聚合（配置默认值 + 列默认勾选）→ 落库；已导入的表跳过并汇总提示。
/// dataName 为空时落主数据源 master（当前单数据源实现）。
/// 返回提示消息（源端为「表已经存在，请勿重复导入」/「导入成功」）。
/// </summary>
public sealed record ImportGenTableCommand(string[] Tables, string? DataName) : ICommand<string>, ITransactionalCommand;

/// <summary>导入 Handler</summary>
public sealed class ImportGenTableCommandHandler(
    IGenDbTableReader reader,
    IGenTableRepository repository,
    ICurrentUser currentUser) : ICommandHandler<ImportGenTableCommand, string>
{
    public async ValueTask<string> Handle(ImportGenTableCommand command, CancellationToken ct)
    {
        var tables = command.Tables
            .Where(a => !string.IsNullOrWhiteSpace(a))
            .Select(a => a.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (tables.Count == 0)
        {
            throw new ServiceException("请选择要导入的表");
        }

        var author = currentUser.LoginUser?.Username;
        var dataName = string.IsNullOrWhiteSpace(command.DataName) ? "master" : command.DataName.Trim();
        var skipped = new List<string>();
        var imported = 0;

        foreach (var tableName in tables)
        {
            if (await repository.ExistsByTableNameAsync(tableName, ct))
            {
                skipped.Add(tableName);
                continue;
            }

            var dbTable = await reader.GetTableAsync(tableName, ct)
                          ?? throw new ServiceException($"表'{tableName}'不存在");

            var entity = GenTable.FromDbTable(dbTable.Name, dbTable.Comment, author);
            entity.DataName = dataName;
            entity.SetColumns(dbTable.Columns.Select(c => GenTableColumn.FromDbColumn(c.Name, c.Comment,
                c.DbType, c.IsPrimaryKey, c.IsIncrement, c.IsRequired, c.Sort)));

            await repository.AddAsync(entity, ct);
            imported++;
        }

        if (skipped.Count > 0)
        {
            throw new ServiceException($"以下表已经导入，请勿重复导入：{string.Join('、', skipped)}");
        }

        return $"已成功导入 {imported} 张表";
    }
}
