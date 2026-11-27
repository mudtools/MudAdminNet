using System.Globalization;

using FreeSql;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 站内消息仓储实现（对应源 SysMessageMapper；sys_message 无 del_flag，物理插入）。
/// 消息表按"记录型"实体维护，不承载领域事件；事务由 Scoped IFreeSql（UnitOfWorkManager 代理）随当前工作单元自动传递。
/// </summary>
public sealed class SysMessageRepository(IFreeSql fsql) : ISysMessageRepository
{
    private const string GlobalUserIds = "0";

    public async Task AddAsync(SysMessage entity, CancellationToken ct = default)
    {
        // 雪花主键 message_id 由 AuditAop 在 Insert 时填充；FreeSql 插入后回填实体
        await fsql.Insert(entity)
            .ExecuteAffrowsAsync(ct);
    }

    public async Task<int> MarkReadAsync(long userId, IReadOnlyCollection<long> messageIds, DateTime readAt,
        CancellationToken ct = default)
    {
        if (messageIds.Count == 0)
        {
            return 0;
        }

        var ids = messageIds.Distinct().ToArray();
        var userText = userId.ToString(CultureInfo.InvariantCulture);
        var commaUser = "," + userText;

        // 接收范围校验必须发生在写入前，避免通过消息 ID 越权标记他人消息。
        var readableMessages = await fsql.Select<SysMessage>()
            .Where(a => ids.Contains(a.MessageId))
            .Where(a => a.SendUserIds == GlobalUserIds
                        || a.SendUserIds == userText
                        || a.SendUserIds!.StartsWith(userText + ",")
                        || a.SendUserIds!.EndsWith(commaUser)
                        || a.SendUserIds!.Contains(commaUser + ","))
            .ToListAsync(a => a.MessageId, ct);

        if (readableMessages.Count == 0)
        {
            return 0;
        }

        var readEntities = readableMessages
            .Select(messageId => SysMessageRead.Create(userId, messageId, readAt))
            .ToArray();

        // 使用数据库原生“存在即跳过”写入，避免先查后插的并发竞态；重复调用不会覆盖首次 ReadAt。
        return await fsql.InsertOrUpdate<SysMessageRead>()
            .SetSource(readEntities)
            .IfExistsDoNothing()
            .ExecuteAffrowsAsync(ct);
    }
}