using System.Globalization;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Application.System;

/// <summary>新增公告（对应源 POST /system/notice）</summary>
public sealed record AddSysNoticeCommand(SysNoticeBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改公告（对应源 PUT /system/notice）</summary>
public sealed record UpdateSysNoticeCommand(SysNoticeBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>删除公告（对应源 DELETE /system/notice/{noticeIds}）</summary>
public sealed record DeleteSysNoticeCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>
/// 新增公告 Handler：保存公告后向在线用户广播公告摘要（对应源 SysNoticeController.add 的
/// messageService.publishAll —— 落库消息盒子 + SSE/WebSocket /resource/message 推送）。
/// </summary>
public sealed class AddSysNoticeCommandHandler(
    ISysNoticeRepository repository,
    IDictService dictService,
    IMessageService messageService)
    : ICommandHandler<AddSysNoticeCommand, object?>
{
    public async ValueTask<object?> Handle(AddSysNoticeCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var entity = SysNotice.Create(body.NoticeTitle, body.NoticeType, body.NoticeContent, body.Status,
            body.Remark);
        await repository.AddAsync(entity, cancellationToken);

        // 源端语义：字典标签 + 公告摘要 → publishAll（通知类型 → sys_message.notice 分组 + 全局主题广播）
        var typeLabel = await dictService.GetDictLabelAsync("sys_notice_type", entity.NoticeType, null, cancellationToken);
        var data = new Dictionary<string, object?>
        {
            ["noticeType"] = entity.NoticeType,
            ["noticeTypeLabel"] = typeLabel,
            ["noticeTitle"] = entity.NoticeTitle,
            // 扩展数据中的雪花 ID 必须给字符串（SSE 序列化不注册 long→string 转换器，数字会丢精度）
            ["noticeId"] = entity.NoticeId.ToString(CultureInfo.InvariantCulture),
            ["noticeContent"] = entity.NoticeContent,
            ["status"] = entity.Status
        };
        await messageService.PublishAllAsync(PushPayload.Of(PushType.Notice, PushSource.Notice,
            $"[{typeLabel}] {entity.NoticeTitle}", data, $"/system/notice?noticeId={entity.NoticeId}"), cancellationToken);

        return null;
    }
}

/// <summary>修改公告 Handler</summary>
public sealed class UpdateSysNoticeCommandHandler(ISysNoticeRepository repository)
    : ICommandHandler<UpdateSysNoticeCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateSysNoticeCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.NoticeId is not { } noticeId)
        {
            throw new ServiceException("公告主键不能为空");
        }

        var entity = await repository.GetAsync(noticeId, cancellationToken) ?? throw new ServiceException("公告不存在，无法修改");
        entity.UpdateDetails(body.NoticeTitle, body.NoticeType, body.NoticeContent, body.Status, body.Remark);

        if (!await repository.UpdateAsync(entity, cancellationToken))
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
    public async ValueTask<object?> Handle(DeleteSysNoticeCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length > 0)
        {
            await repository.DeleteAsync(command.Ids, cancellationToken);
        }
        return null;
    }
}
