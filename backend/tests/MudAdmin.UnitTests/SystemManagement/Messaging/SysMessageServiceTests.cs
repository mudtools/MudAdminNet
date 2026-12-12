using NSubstitute;

using MudAdmin.Api.Contracts.Push;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.UnitTests.SystemManagement.Messaging;

/// <summary>
/// 跨模块消息服务测试（对应源 MessageService / SysMessageServiceImpl，docs/需求说明-01-系统基础设施.md）：
/// Send* 不落库直发当前节点；Publish* 先落库 sys_message（消息盒子）→ 回填 MessageId → 主题广播；
/// LLM 消息排除消息盒子；分类/标题/内容解析与源端一致。
/// </summary>
public class SysMessageServiceTests
{
    private const long MessageIdBackfill = 42L;

    private sealed class StoredCapture
    {
        public SysMessage? Entity;
    }

    private static SysMessageService ForFresh(out ISysMessageRepository repository, out IPushSessionManager push,
        out StoredCapture stored)
    {
        var capture = new StoredCapture();
        repository = Substitute.For<ISysMessageRepository>();
        // 模拟持久化回填：AddAsync 时记录实体并将 MessageId 赋值为 Snowflake 主键
        repository.AddAsync(Arg.Do<SysMessage>(m =>
        {
            capture.Entity = m;
            m.MessageId = MessageIdBackfill;
        }), Arg.Any<CancellationToken>());
        push = Substitute.For<IPushSessionManager>();
        stored = capture;
        return new SysMessageService(repository, push);
    }

    private static PushPayload NoticePayload(string? content = null)
    {
        var data = new Dictionary<string, object?>
        {
            ["noticeType"] = "1",
            ["noticeTitle"] = "升级公告",
            ["noticeContent"] = content ?? "今晚维护"
        };
        return PushPayload.Of(PushType.Notice, PushSource.Notice, "[通知] 升级公告", data,
            "/system/notice?noticeId=9");
    }

    // —— PublishAll：落库 + 广播 ——

    [Fact]
    public async Task 全局发布应先落库再经主题广播且回填消息ID()
    {
        var service = ForFresh(out var repository, out var push, out var stored);

        await service.PublishAllAsync(NoticePayload(), CancellationToken.None);

        Assert.NotNull(stored.Entity);
        var storedEntity = stored.Entity!;
        Assert.Equal("notice", storedEntity.Category);
        Assert.Equal(PushType.Notice, storedEntity.Type);
        Assert.Equal(PushSource.Notice, storedEntity.Source);
        Assert.Equal("通知公告消息", storedEntity.Title);
        Assert.Equal("[通知] 升级公告", storedEntity.Message);
        Assert.Equal("今晚维护", storedEntity.Content);
        var dataJson = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object?>>(storedEntity.DataJson!);
        Assert.NotNull(dataJson);
        Assert.Equal("1", dataJson!["noticeType"]!.ToString());
        Assert.Equal("升级公告", dataJson["noticeTitle"]!.ToString());
        Assert.Equal("今晚维护", dataJson["noticeContent"]!.ToString());
        Assert.Equal("/system/notice?noticeId=9", storedEntity.Path);
        Assert.Equal("0", storedEntity.SendUserIds);

        await push.Received(1).PublishAllAsync(Arg.Is<PushPayload>(p =>
            p.MessageId == MessageIdBackfill && p.Type == PushType.Notice), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 指定用户发布应落库用户串并路由到对应UserIds()
    {
        var service = ForFresh(out var repository, out var push, out var stored);

        await service.PublishMessageAsync([1L, 2L], NoticePayload(), CancellationToken.None);

        Assert.Equal("1,2", stored.Entity!.SendUserIds);
        await push.Received(1).PublishMessageAsync(Arg.Is<PushDto>(d =>
            d.UserIds != null && d.UserIds.Count == 2 && d.UserIds[0] == 1L && d.UserIds[1] == 2L &&
            d.Payload.MessageId == MessageIdBackfill), Arg.Any<CancellationToken>());
    }

    // —— LLM 排除消息盒子 ——

    [Fact]
    public async Task LLM消息不落库且直推原始负载()
    {
        var service = ForFresh(out var repository, out var push, out var stored);
        var payload = PushPayload.Of(PushType.Llm, PushSource.Llm, "回答如下", data: new { answer = "42" });

        await service.PublishAllAsync(payload, CancellationToken.None);

        Assert.Null(stored.Entity);
        await push.Received(1).PublishAllAsync(Arg.Is<PushPayload>(p =>
            p.MessageId == null && p.Type == PushType.Llm), Arg.Any<CancellationToken>());
    }

    // —— Send：直发不落库 ——

    [Fact]
    public async Task 文本直发应补全类型来源且不触库()
    {
        var service = ForFresh(out var repository, out var push, out var stored);

        await service.SendMessageAsync(1L, "hello", CancellationToken.None);

        Assert.Null(stored.Entity);
        await push.Received(1).SendMessageAsync(1L, Arg.Is<PushPayload>(p =>
            p.Type == PushType.Message && p.Source == PushSource.Backend && p.Message == "hello"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 空负载应直接忽略()
    {
        var service = ForFresh(out var repository, out var push, out _);

        await service.PublishAllAsync(null!, CancellationToken.None);
        await service.SendMessageAsync(1L, (PushPayload)null!, CancellationToken.None);

        await repository.DidNotReceive().AddAsync(Arg.Any<SysMessage>(), Arg.Any<CancellationToken>());
        await push.DidNotReceive().PublishAllAsync(Arg.Any<PushPayload>(), Arg.Any<CancellationToken>());
        await push.DidNotReceive().SendMessageAsync(Arg.Any<long>(), Arg.Any<PushPayload>(),
            Arg.Any<CancellationToken>());
    }

    // —— 分类/标题解析 ——

    [Theory]
    [InlineData("notice", "notice", "notice", "通知公告消息")]
    [InlineData("message", "workflow", "workflow", "工作流消息")]
    [InlineData("message", "backend", "system", "系统消息")]
    public async Task 落库时应按类型来源解析分类与标题(string type, string source, string expectedCategory,
        string expectedTitle)
    {
        var service = ForFresh(out _, out var push, out var stored);
        // 仅 message/notice 会落库（workflow 分类只能经 message 类型 + workflow 来源产生）
        var payload = PushPayload.Of(type, source, "正文");

        await service.PublishAllAsync(payload, CancellationToken.None);

        Assert.NotNull(stored.Entity);
        Assert.Equal(expectedCategory, stored.Entity!.Category);
        Assert.Equal(expectedTitle, stored.Entity.Title);
        Assert.Null(stored.Entity.Content);
    }
}