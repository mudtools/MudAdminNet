using FreeSql;
using RuoYi.Api.Contracts.Excel;
using RuoYi.Api.Contracts.Notifications;
using RuoYi.Api.Contracts.Persistence;
using RuoYi.Application.System.Ports;
using RuoYi.Domain.System;

namespace RuoYi.Infrastructure.Persistence.Repositories;

/// <summary>通知公告仓储实现（对应源 SysNoticeMapper；sys_notice 无 del_flag，物理删除）</summary>
public sealed class SysNoticeRepository(IFreeSql fsql, DbSession session, IUnitOfWork unitOfWork)
    : ISysNoticeRepository
{
    public async Task<SysNotice?> GetAsync(long noticeId, CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.NoticeId == noticeId).FirstAsync(ct);

    public async Task AddAsync(SysNotice entity, CancellationToken ct = default)
    {
        await Insert(entity).ExecuteAffrowsAsync(ct);
        unitOfWork.Track(entity);
    }

    public async Task<bool> UpdateAsync(SysNotice entity, CancellationToken ct = default)
    {
        var affected = await Update()
            .Set(a => a.NoticeTitle, entity.NoticeTitle)
            .Set(a => a.NoticeType, entity.NoticeType)
            .Set(a => a.NoticeContent, entity.NoticeContent)
            .Set(a => a.Status, entity.Status)
            .Set(a => a.Remark, entity.Remark)
            .Where(a => a.NoticeId == entity.NoticeId)
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        unitOfWork.Track(entity);
        return true;
    }

    public async Task<int> DeleteAsync(IReadOnlyCollection<long> noticeIds, CancellationToken ct = default)
    {
        var idArray = noticeIds as long[] ?? noticeIds.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        return await Delete().Where(a => idArray.Contains(a.NoticeId)).ExecuteAffrowsAsync(ct);
    }

    private IInsert<SysNotice> Insert(SysNotice entity)
        => session.Transaction is null ? fsql.Insert(entity) : session.Transaction.Insert(entity);

    private IUpdate<SysNotice> Update()
        => session.Transaction is null ? fsql.Update<SysNotice>() : session.Transaction.Update<SysNotice>();

    private IDelete<SysNotice> Delete()
        => session.Transaction is null ? fsql.Delete<SysNotice>() : session.Transaction.Delete<SysNotice>();

    private ISelect<SysNotice> ScopedSelect()
        => session.Transaction is null ? fsql.Select<SysNotice>() : session.Transaction.Select<SysNotice>();
}
