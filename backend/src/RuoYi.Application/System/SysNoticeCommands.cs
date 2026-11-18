using RuoYi.Api.Contracts.Commands;
using RuoYi.Api.Contracts.Dtos.System;
using RuoYi.Application.Behaviors;
using RuoYi.Application.System.Ports;
using RuoYi.Domain.System;

namespace RuoYi.Application.System;

/// <summary>新增公告（对应源 POST /system/notice）</summary>
public sealed record AddSysNoticeCommand(SysNoticeBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改公告（对应源 PUT /system/notice）</summary>
public sealed record UpdateSysNoticeCommand(SysNoticeBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>删除公告（对应源 DELETE /system/notice/{noticeIds}）</summary>
public sealed record DeleteSysNoticeCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>
/// 新增公告 Handler。
/// TODO(push)：源端在此向在线用户广播公告摘要（PushService + SSE /resource/message），
/// 待 P1 推送通道（PushSessionManager + Redis pub/sub）落地后补入，不改变落库语义。
/// </summary>
public sealed class AddSysNoticeCommandHandler(ISysNoticeRepository repository)
    : ICommandHandler<AddSysNoticeCommand, object?>
{
    public async ValueTask<object?> Handle(AddSysNoticeCommand command, CancellationToken ct)
    {
        var body = command.Body;
        var entity = SysNotice.Create(body.NoticeTitle, body.NoticeType, body.NoticeContent, body.Status,
            body.Remark);
        await repository.AddAsync(entity, ct);
        return null;
    }
}

/// <summary>修改公告 Handler</summary>
public sealed class UpdateSysNoticeCommandHandler(ISysNoticeRepository repository)
    : ICommandHandler<UpdateSysNoticeCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateSysNoticeCommand command, CancellationToken ct)
    {
        var body = command.Body;
        if (body.NoticeId is not { } noticeId)
        {
            throw new ServiceException("公告主键不能为空");
        }

        var entity = await repository.GetAsync(noticeId, ct) ?? throw new ServiceException("公告不存在，无法修改");
        entity.UpdateDetails(body.NoticeTitle, body.NoticeType, body.NoticeContent, body.Status, body.Remark);

        if (!await repository.UpdateAsync(entity, ct))
        {
            throw new ServiceException("操作失败");
        }
        return null;
    }
}

/// <summary>删除公告 Handler</summary>
public sealed class DeleteSysNoticeCommandHandler(ISysNoticeRepository repository)
    : ICommandHandler<DeleteSysNoticeCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysNoticeCommand command, CancellationToken ct)
    {
        if (command.Ids.Length > 0)
        {
            await repository.DeleteAsync(command.Ids, ct);
        }
        return null;
    }
}
