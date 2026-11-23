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
    public async Task AddAsync(SysMessage entity, CancellationToken ct = default)
    {
        // 雪花主键 message_id 由 AuditAop 在 Insert 时填充；FreeSql 插入后回填实体
        await fsql.Insert(entity)
            .ExecuteAffrowsAsync(ct);
    }
}