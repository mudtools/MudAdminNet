using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>站内消息仓储端口（对应源 SysMessageMapper；sys_message 无 del_flag，物理插入）</summary>
public interface ISysMessageRepository
{
    /// <summary>新增消息（雪花主键由持久化 AOP 填充，插入后回填 MessageId）</summary>
    Task AddAsync(SysMessage entity, CancellationToken ct = default);

    /// <summary>将指定消息标记为当前用户已读；只处理接收范围内的消息，重复调用返回 0 且保留首次阅读时间</summary>
    Task<int> MarkReadAsync(long userId, IReadOnlyCollection<long> messageIds, DateTime readAt,
        CancellationToken ct = default);
}