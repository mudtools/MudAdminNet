using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using MudAdmin.Api.Contracts.Push;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.UnitTests.Platform.Notifications.Push;

public sealed class NativePushMessageServiceTests
{
    private static readonly long[] TargetUserIds = [100L];

    private readonly ISysMessageRepository _repository = Substitute.For<ISysMessageRepository>();
    private readonly IPushSessionManager _sessions = Substitute.For<IPushSessionManager>();
    private readonly IUserDeviceStore _devices = Substitute.For<IUserDeviceStore>();
    private readonly INativePushSender _sender = Substitute.For<INativePushSender>();
    private readonly NativePushMessageService _service;

    public NativePushMessageServiceTests()
    {
        _repository.AddAsync(Arg.Any<SysMessage>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                call.Arg<SysMessage>().MessageId = 42;
                return Task.CompletedTask;
            });
        _sender.SendAsync(Arg.Any<NativePushTarget>(), Arg.Any<NativePushMessage>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<NativePushTarget>());
        _service = new NativePushMessageService(new SysMessageService(_repository, _sessions), _devices,
            _sender, NullLogger<NativePushMessageService>.Instance);
    }

    [Fact]
    public async Task 站内消息成功后应旁路发送并清理供应商确认失效令牌()
    {
        var target = Target(100, "a");
        _devices.ListTargetsAsync(Arg.Any<IReadOnlyList<long>?>(), Arg.Any<CancellationToken>())
            .Returns(new[] { target });
        _sender.SendAsync(target, Arg.Any<NativePushMessage>(), Arg.Any<CancellationToken>())
            .Returns(new[] { target });

        await _service.PublishMessageAsync(TargetUserIds, Payload(), CancellationToken.None);

        await _repository.Received(1).AddAsync(Arg.Any<SysMessage>(), CancellationToken.None);
        await _sessions.Received(1).PublishMessageAsync(Arg.Any<PushDto>(), CancellationToken.None);
        await _sender.Received(1).SendAsync(target, Arg.Is<NativePushMessage>(message =>
            message.Title.Length > 0 && message.Body == "待办已更新"
            && message.Data["messageId"] == "42" && message.Data["path"] == "/app/task/9"),
            CancellationToken.None);
        await _devices.Received(1).DeleteAsync(100, "a", target.PushToken, CancellationToken.None);
    }

    [Fact]
    public async Task 单个设备发送失败不应阻断站内消息与后续设备()
    {
        var first = Target(100, "a");
        var second = Target(100, "b");
        _devices.ListTargetsAsync(Arg.Any<IReadOnlyList<long>?>(), Arg.Any<CancellationToken>())
            .Returns(new[] { first, second });
        _sender.SendAsync(first, Arg.Any<NativePushMessage>(), Arg.Any<CancellationToken>())
            .Returns<Task<IReadOnlyList<NativePushTarget>>>(_ => throw new InvalidOperationException("offline"));

        await _service.PublishMessageAsync(TargetUserIds, Payload(), CancellationToken.None);

        await _sender.Received(1).SendAsync(second, Arg.Any<NativePushMessage>(), CancellationToken.None);
        await _devices.DidNotReceive().DeleteAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<string?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 非消息类型或大模型来源不应发送原生通知()
    {
        await _service.PublishMessageAsync(TargetUserIds,
            Payload() with { Type = PushType.Custom }, CancellationToken.None);
        await _service.PublishMessageAsync(TargetUserIds,
            Payload() with { Source = PushSource.Llm }, CancellationToken.None);

        await _devices.DidNotReceive().ListTargetsAsync(Arg.Any<IReadOnlyList<long>?>(),
            Arg.Any<CancellationToken>());
        await _sender.DidNotReceive().SendAsync(Arg.Any<NativePushTarget>(), Arg.Any<NativePushMessage>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 广播应以空用户列表查询全部设备且只发送一次()
    {
        _devices.ListTargetsAsync(null, Arg.Any<CancellationToken>()).Returns(new[] { Target(100, "a") });

        await _service.PublishAllAsync(Payload(), CancellationToken.None);

        await _devices.Received(1).ListTargetsAsync(null, CancellationToken.None);
        await _sender.Received(1).SendAsync(Arg.Any<NativePushTarget>(), Arg.Any<NativePushMessage>(),
            CancellationToken.None);
    }

    private static PushPayload Payload() => PushPayload.Of(PushType.Message, PushSource.Workflow, "待办已更新",
        new { taskId = "9" }, "/app/task/9");

    private static NativePushTarget Target(long userId, string deviceId) =>
        new(userId, deviceId, "android", "token-" + deviceId);
}