using FreeSql;
using RuoYi.Api.Contracts.Persistence;
using RuoYi.Application.System.Ports;
using RuoYi.Domain.System;

namespace RuoYi.Infrastructure.Persistence.Repositories;

/// <summary>
/// 站内消息仓储实现（对应源 SysMessageMapper；sys_message 无 del_flag，物理插入）。
/// 消息表按"记录型"实体维护，不承载领域事件；事务经 <see cref="DbSession"/> 显式传递。
/// </summary>
public sealed class SysMessageRepository(IFreeSql fsql, DbSession session) : ISysMessageRepository
{
    public async Task AddAsync(SysMessage entity, CancellationToken ct = default)
    {
        // 雪花主键 message_id 由 AuditAop 在 Insert 时填充；FreeSql 插入后回填实体
        await (session.Transaction is null ? fsql.Insert(entity) : session.Transaction.Insert(entity))
            .ExecuteAffrowsAsync(ct);
    }
}