using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>通知公告仓储端口（对应源 SysNoticeMapper；sys_notice 无 del_flag，物理删除）</summary>
public interface ISysNoticeRepository
{
    /// <summary>按主键加载</summary>
    Task<SysNotice?> GetAsync(long noticeId, CancellationToken ct = default);

    /// <summary>新增公告</summary>
    Task AddAsync(SysNotice entity, CancellationToken ct = default);

    /// <summary>修改公告（0 行受影响表示目标行已不存在）</summary>
    Task<bool> UpdateAsync(SysNotice entity, CancellationToken ct = default);

    /// <summary>批量物理删除</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> noticeIds, CancellationToken ct = default);
}
