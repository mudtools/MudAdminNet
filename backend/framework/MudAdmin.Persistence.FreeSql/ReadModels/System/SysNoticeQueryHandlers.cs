using FreeSql;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 公告分页 Handler（对应源 selectPageNoticeList）：
/// 标题模糊、类型/状态/创建者等值；默认 create_time 降序 + 前端排序列。
/// </summary>
public sealed class GetSysNoticePageQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysNoticePageQuery, PageResult<SysNoticeVo>>
{
    public async ValueTask<PageResult<SysNoticeVo>> Handle(GetSysNoticePageQuery query, CancellationToken cancellationToken)
    {
        var select = fsql.Select<SysNotice>()
            .WhereIf(!string.IsNullOrEmpty(query.NoticeTitle), a => a.NoticeTitle.Contains(query.NoticeTitle!))
            .WhereIf(!string.IsNullOrEmpty(query.NoticeType), a => a.NoticeType == query.NoticeType)
            .WhereIf(!string.IsNullOrEmpty(query.Status), a => a.Status == query.Status)
            .WhereIf(query.CreateBy.HasValue, a => a.CreateBy == query.CreateBy)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.NoticeTitle.Contains(query.Keyword!) ||
                a.NoticeType!.Contains(query.Keyword!) ||
                a.Remark!.Contains(query.Keyword!));

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        select = select.OrderByDescending(a => a.CreateTime);
        foreach (var order in OrderByMapper.Map<SysNotice>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(a => new SysNoticeVo
            {
                NoticeId = a.NoticeId,
                NoticeTitle = a.NoticeTitle,
                NoticeType = a.NoticeType,
                NoticeContent = a.NoticeContent,
                Status = a.Status,
                Remark = a.Remark,
                CreateBy = a.CreateBy,
                CreateTime = a.CreateTime
            }, cancellationToken);

        return PageResult.Build(rows, total);
    }
}

/// <summary>公告详情 Handler（对应源 selectNoticeById）</summary>
public sealed class GetSysNoticeQueryHandler(IFreeSql fsql) : IQueryHandler<GetSysNoticeQuery, SysNoticeVo?>
{
    public async ValueTask<SysNoticeVo?> Handle(GetSysNoticeQuery query, CancellationToken cancellationToken)
        => await fsql.Select<SysNotice>()
            .Where(a => a.NoticeId == query.NoticeId)
            .FirstAsync(a => new SysNoticeVo
            {
                NoticeId = a.NoticeId,
                NoticeTitle = a.NoticeTitle,
                NoticeType = a.NoticeType,
                NoticeContent = a.NoticeContent,
                Status = a.Status,
                Remark = a.Remark,
                CreateBy = a.CreateBy,
                CreateTime = a.CreateTime
            }, cancellationToken);
}
