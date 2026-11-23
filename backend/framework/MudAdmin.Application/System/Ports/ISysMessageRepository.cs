using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>站内消息仓储端口（对应源 SysMessageMapper；sys_message 无 del_flag，物理插入）</summary>
public interface ISysMessageRepository
{
    /// <summary>新增消息（雪花主键由持久化 AOP 填充，插入后回填 MessageId）</summary>
    Task AddAsync(SysMessage entity, CancellationToken ct = default);
}