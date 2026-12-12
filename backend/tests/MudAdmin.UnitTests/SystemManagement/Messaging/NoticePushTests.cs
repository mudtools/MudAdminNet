using NSubstitute;

using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.UnitTests.SystemManagement.Messaging;

/// <summary>
/// 新增公告广播测试（对应源 SysNoticeController.add → messageService.publishAll，docs/需求说明-01-系统基础设施.md）：
/// 保存公告 → 字典标签 → 组装公告摘要 → PublishAll（落库消息盒子 + 全局主题广播）。
/// </summary>
public class NoticePushTests
{
    [Fact]
    public async Task 新增公告应保存并广播公告摘要()
    {
        var repository = Substitute.For<ISysNoticeRepository>();
        // 模拟持久化回填公告主键（AuditAop/Snowflake 在 AddAsync 时填充）
        await repository.AddAsync(Arg.Do<SysNotice>(n => n.NoticeId = 42L), Arg.Any<CancellationToken>());

        var dict = Substitute.For<IDictService>();
        dict.GetDictLabelAsync("sys_notice_type", "1", null, Arg.Any<CancellationToken>()).Returns("通知");

        var messageService = Substitute.For<IMessageService>();
        PushPayload? published = null;
        _ = messageService.PublishAllAsync(Arg.Do<PushPayload>(p => published = p), Arg.Any<CancellationToken>());
        var handler = new AddSysNoticeCommandHandler(repository, dict, messageService);

        await handler.Handle(new AddSysNoticeCommand(new SysNoticeBo
        {
            NoticeTitle = "系统升级公告",
            NoticeType = "1",
            NoticeContent = "今晚 22:00 停机维护",
            Status = "0"
        }), CancellationToken.None);

        await repository.Received(1).AddAsync(Arg.Is<SysNotice>(n =>
            n.NoticeTitle == "系统升级公告" &&
            n.NoticeType == "1" &&
            n.NoticeContent == "今晚 22:00 停机维护" &&
            n.Status == "0"), Arg.Any<CancellationToken>());

        await messageService.Received(1).PublishAllAsync(Arg.Any<PushPayload>(), Arg.Any<CancellationToken>());
        Assert.NotNull(published);
        Assert.Equal(PushType.Notice, published!.Type);
        Assert.Equal(PushSource.Notice, published.Source);
        Assert.Equal("[通知] 系统升级公告", published.Message);
        Assert.Equal("/system/notice?noticeId=42", published.Path);

        var data = Assert.IsAssignableFrom<IDictionary<string, object?>>(published.Data);
        Assert.Equal("1", data["noticeType"]!.ToString());
        Assert.Equal("通知", data["noticeTypeLabel"]!.ToString());
        Assert.Equal("系统升级公告", data["noticeTitle"]!.ToString());
        Assert.Equal("42", data["noticeId"]!.ToString());
        Assert.Equal("今晚 22:00 停机维护", data["noticeContent"]!.ToString());
        Assert.Equal("0", data["status"]!.ToString());
    }

    [Fact]
    public async Task 新增公告标题缺失应被领域校验拦截且不广播()
    {
        var repository = Substitute.For<ISysNoticeRepository>();
        var messageService = Substitute.For<IMessageService>();
        var handler = new AddSysNoticeCommandHandler(repository, Substitute.For<IDictService>(), messageService);

        var ex = await Assert.ThrowsAnyAsync<Exception>(async () =>
            await handler.Handle(new AddSysNoticeCommand(new SysNoticeBo
            {
                NoticeTitle = "  ",
                NoticeType = "1"
            }), CancellationToken.None));

        Assert.Contains("标题", ex.Message);
        await repository.DidNotReceive().AddAsync(Arg.Any<SysNotice>(), Arg.Any<CancellationToken>());
        await messageService.DidNotReceive().PublishAllAsync(Arg.Any<PushPayload>(), Arg.Any<CancellationToken>());
    }
}