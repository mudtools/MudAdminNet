using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using MudAdmin.AI.Runtime;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.UnitTests.AI.Runtime;

/// <summary>
/// 交互运行态注册表单元测试：句柄闩锁（CAS 单飞、graceful 一次性收口、immediate 取消源）、
/// 追加入队上限/窗口/终态校验、登记/绑定/收尾生命周期、归属判定与总闸关闭行为。
/// </summary>
public sealed class AiPushChatRunRegistryTests
{
    private const long UserId = 7;
    private const string SessionId = "s1";

    [Fact]
    public void 句柄初始为running且时间戳与会话按登记时刻()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 3, 1, 8, 0, 0, TimeSpan.Zero));
        var handle = new AiChatRunHandle(500, string.Empty, UserId, Control(), clock);

        Assert.Equal(AiChatRunStatuses.Running, handle.Status);
        Assert.Null(handle.StopMode);
        Assert.False(handle.IsStopRequested);
        Assert.Equal(2026, handle.StartedAt.Year);
        Assert.Equal(handle.StartedAt, handle.LastActivityAt);
        Assert.Equal(0, handle.AppendedCount);
    }

    [Fact]
    public void 会话标识只回填一次且忽略空白()
    {
        var handle = new AiChatRunHandle(501, string.Empty, UserId, Control(), NewClock());

        handle.SetSessionId("first");
        handle.SetSessionId("second");
        handle.SetSessionId("   ");

        Assert.Equal("first", handle.SessionId);
    }

    [Fact]
    public void graceful停止CAS单飞且只允许收口一次()
    {
        var handle = new AiChatRunHandle(502, SessionId, UserId, Control(), NewClock());

        Assert.True(handle.RequestStop(AiPushStopModes.Graceful));
        Assert.False(handle.RequestStop(AiPushStopModes.Graceful));

        Assert.Equal(AiChatRunStatuses.Stopping, handle.Status);
        Assert.Equal(AiPushStopModes.Graceful, handle.StopMode);
        Assert.True(handle.IsStopRequested);
        Assert.False(handle.IsImmediateStop);

        Assert.True(handle.TryConsumeGracefulStop());
        Assert.False(handle.TryConsumeGracefulStop());
    }

    [Fact]
    public void immediate停止触发取消源且不再收口()
    {
        var handle = new AiChatRunHandle(503, SessionId, UserId, Control(), NewClock());

        Assert.True(handle.RequestStop(AiPushStopModes.Immediate));
        Assert.Equal(AiChatRunStatuses.Stopping, handle.Status);
        Assert.True(handle.IsImmediateStop);
        Assert.True(handle.ImmediateStopToken.IsCancellationRequested);
        Assert.False(handle.TryConsumeGracefulStop());
    }

    [Fact]
    public void 追加输入_空白与超字节按invalid_input拒绝()
    {
        var handle = new AiChatRunHandle(504, SessionId, UserId,
            Control(maxBytes: 16), NewClock());

        Assert.False(handle.TryEnqueueInput("   ", out var blankCode));
        Assert.Equal(AiChatRunErrorCodes.InvalidInput, blankCode);
        Assert.False(handle.TryEnqueueInput("超过十六字节的内容串", out var tooLongCode));
        Assert.Equal(AiChatRunErrorCodes.InvalidInput, tooLongCode);
        Assert.Equal(0, handle.AppendedCount);
    }

    [Fact]
    public async Task 追加输入_条数上限按input_rejected拒绝且终态按not_running拒绝()
    {
        var handle = new AiChatRunHandle(505, SessionId, UserId,
            Control(maxAppendInputs: 2), NewClock());

        Assert.True(handle.TryEnqueueInput("一", out _));
        Assert.True(handle.TryEnqueueInput("二", out _));
        Assert.False(handle.TryEnqueueInput("三", out var limitCode));
        Assert.Equal(AiChatRunErrorCodes.InputRejected, limitCode);
        Assert.Equal(2, handle.AppendedCount);

        // 队列未满但已进入终态时按 not_running 拒绝（上限判定先于状态，故用独立句柄验证）
        var doneHandle = new AiChatRunHandle(506, SessionId, UserId,
            Control(maxAppendInputs: 3), NewClock());
        Assert.True(doneHandle.TryEnqueueInput("甲", out _));
        await doneHandle.MarkActiveAsync(CancellationToken.None);
        doneHandle.SetStatus(AiChatRunStatuses.Completed);
        Assert.False(doneHandle.TryEnqueueInput("乙", out var doneCode));
        Assert.Equal(AiChatRunErrorCodes.NotRunning, doneCode);
        Assert.Equal(1, doneHandle.AppendedCount);
    }

    [Fact]
    public void 追加输入_窗口外的旧输入在入队时被清出()
    {
        var clock = NewClock();
        var handle = new AiChatRunHandle(506, SessionId, UserId,
            Control(appendWindowSeconds: 30), clock);

        Assert.True(handle.TryEnqueueInput("旧", out _));
        clock.Advance(TimeSpan.FromSeconds(31));
        Assert.True(handle.TryEnqueueInput("新", out _));

        Assert.True(handle.TryDequeuePendingInput(out var first));
        Assert.Equal("新", first);
        Assert.False(handle.TryDequeuePendingInput(out _));
    }

    [Fact]
    public void 待追加输入按FIFO取出()
    {
        var handle = new AiChatRunHandle(507, SessionId, UserId, Control(), NewClock());
        handle.TryEnqueueInput("甲", out _);
        handle.TryEnqueueInput("乙", out _);

        Assert.True(handle.TryDequeuePendingInput(out var a));
        Assert.Equal("甲", a);
        Assert.True(handle.TryDequeuePendingInput(out var b));
        Assert.Equal("乙", b);
    }

    [Fact]
    public async Task 心跳刷新活跃时刻且不影响停止信号()
    {
        var clock = NewClock();
        var handle = new AiChatRunHandle(508, SessionId, UserId, Control(), clock);
        var before = handle.LastActivityAt;
        clock.Advance(TimeSpan.FromMinutes(5));

        await handle.MarkActiveAsync(CancellationToken.None);
        handle.Heartbeat();

        Assert.True(handle.LastActivityAt > before);
        Assert.False(handle.IsStopRequested);
    }

    [Fact]
    public void 释放后取消源随之释放且不重复释放抛错()
    {
        var handle = new AiChatRunHandle(509, SessionId, UserId, Control(), NewClock());
        handle.RequestStop(AiPushStopModes.Immediate);
        var token = handle.ImmediateStopToken;
        handle.Dispose();
        handle.Dispose();
        Assert.True(token.IsCancellationRequested);
    }

    [Fact]
    public async Task 总闸关闭时_Begin返回null且控制端点一律not_running()
    {
        var registry = Create(enabled: false);

        var begun = await registry.BeginAsync(SessionId);
        var stop = await registry.StopAsync(1, AiPushStopModes.Graceful);
        var append = await registry.AppendAsync(1, "内容");

        Assert.Null(begun);
        Assert.False(stop.Applied);
        Assert.Equal(AiPushErrorCodes.NotRunning, stop.ErrorCode);
        Assert.False(append.Applied);
        Assert.Equal(AiChatRunErrorCodes.NotFound, append.ErrorCode);
    }

    [Fact]
    public async Task Begin登记生成runId捕获归属并支持快照查询()
    {
        var registry = Create(userId: UserId);

        var snapshot = await registry.BeginAsync(SessionId);

        Assert.NotNull(snapshot);
        Assert.True(snapshot!.RunId > 0);
        Assert.Equal(SessionId, snapshot.SessionId);
        Assert.Equal(AiChatRunStatuses.Running, snapshot.Status);

        var queried = await registry.GetAsync(snapshot.RunId);
        Assert.Equal(snapshot.RunId, queried!.RunId);
        Assert.True(await registry.IsOwnerAsync(snapshot.RunId, UserId));
        Assert.False(await registry.IsOwnerAsync(snapshot.RunId, UserId + 1));
        Assert.False(await registry.IsOwnerAsync(snapshot.RunId, 0));
        Assert.False(await registry.IsOwnerAsync(snapshot.RunId + 999, UserId));
    }

    [Fact]
    public async Task 停止幂等_首次applied后续conflict且非法模式拒绝()
    {
        var registry = Create(userId: UserId);
        var run = (await registry.BeginAsync(SessionId))!;

        // 未停止时非法模式按 invalid_mode 拒绝；此后同一运行的任何重复请求按幂等键冲突处理
        var invalid = await registry.StopAsync(run.RunId, "explode");
        Assert.False(invalid.Applied);
        Assert.Equal(AiChatRunErrorCodes.InvalidMode, invalid.ErrorCode);

        var first = await registry.StopAsync(run.RunId, AiPushStopModes.Graceful);
        var second = await registry.StopAsync(run.RunId, AiPushStopModes.Graceful);
        var repeatInvalid = await registry.StopAsync(run.RunId, "explode");

        Assert.True(first.Applied);
        Assert.Equal(AiChatRunStatuses.Stopping, first.Status);
        Assert.False(second.Applied);
        Assert.Equal(AiChatRunErrorCodes.Conflict, second.ErrorCode);
        Assert.False(repeatInvalid.Applied);
        Assert.Equal(AiChatRunErrorCodes.Conflict, repeatInvalid.ErrorCode);

        var snapshot = await registry.GetAsync(run.RunId);
        Assert.Equal(AiChatRunStatuses.Stopping, snapshot!.Status);
    }

    [Fact]
    public async Task 追加受条数上限与终态约束且上限内applied()
    {
        var registry = Create(userId: UserId, maxAppendInputs: 2);
        var run = (await registry.BeginAsync(SessionId))!;

        var first = await registry.AppendAsync(run.RunId, "一");
        var second = await registry.AppendAsync(run.RunId, "二");
        var third = await registry.AppendAsync(run.RunId, "三");
        var blank = await registry.AppendAsync(run.RunId, "  ");

        Assert.True(first.Applied);
        Assert.True(second.Applied);
        Assert.False(third.Applied);
        Assert.Equal(AiChatRunErrorCodes.InputRejected, third.ErrorCode);
        Assert.False(blank.Applied);
        Assert.Equal(AiChatRunErrorCodes.InvalidInput, blank.ErrorCode);

        var snapshot = await registry.GetAsync(run.RunId);
        Assert.Equal(2, snapshot!.AppendedCount);
    }

    [Fact]
    public async Task 收尾统一移除_重复收尾幂等且归属即刻失效()
    {
        var registry = Create(userId: UserId);
        var run = (await registry.BeginAsync(SessionId))!;

        await registry.FinishAsync(run.RunId, AiChatRunStatuses.Completed, CancellationToken.None);
        await registry.FinishAsync(run.RunId, AiChatRunStatuses.Completed, CancellationToken.None);

        Assert.Null(await registry.GetAsync(run.RunId));
        Assert.False(await registry.IsOwnerAsync(run.RunId, UserId));
        var stop = await registry.StopAsync(run.RunId, AiPushStopModes.Graceful);
        Assert.False(stop.Applied);
        Assert.Equal(AiChatRunErrorCodes.NotFound, stop.ErrorCode);
    }

    [Fact]
    public async Task Bind把句柄挂上异步流且作用域收尾还原()
    {
        var registry = Create(userId: UserId);
        var run = (await registry.BeginAsync(SessionId))!;
        Assert.Null(AiChatRunFlow.Current);

        using (registry.Bind(run.RunId))
        {
            var ambient = AiChatRunFlow.Current;
            Assert.NotNull(ambient);
            Assert.Equal(run.RunId, ambient!.RunId);

            // 嵌套绑定内层收尾后恢复外层句柄
            using (registry.Bind(run.RunId))
            {
                Assert.Equal(run.RunId, AiChatRunFlow.Current!.RunId);
            }
            Assert.Equal(run.RunId, AiChatRunFlow.Current!.RunId);
        }
        Assert.Null(AiChatRunFlow.Current);
    }

    [Fact]
    public async Task Bind不存在运行返回null且不进入异步流()
    {
        var registry = Create(userId: UserId);

        Assert.Null(registry.Bind(404_404));
        Assert.Null(AiChatRunFlow.Current);
    }

    [Fact]
    public async Task BindSessionAsync回填会话标识且幂等()
    {
        var registry = Create(userId: UserId);
        var run = (await registry.BeginAsync(null))!;

        await registry.BindSessionAsync(run.RunId, "generated-session");
        await registry.BindSessionAsync(run.RunId, "ignored");

        var snapshot = await registry.GetAsync(run.RunId);
        Assert.Equal("generated-session", snapshot!.SessionId);
    }

    [Fact]
    public async Task 其他用户与不存在运行同语义拒绝控制()
    {
        var registry = Create(userId: UserId);
        var run = (await registry.BeginAsync(SessionId))!;

        Assert.True(await registry.IsOwnerAsync(run.RunId, UserId));
        Assert.False(await registry.IsOwnerAsync(run.RunId, UserId + 1));
        Assert.False(await registry.IsOwnerAsync(run.RunId + 1, UserId));
    }

    private static FakeTimeProvider NewClock()
        => new(new DateTimeOffset(2026, 3, 1, 8, 0, 0, TimeSpan.Zero));

    private static AiChatRunControlOptions Control(
        int maxAppendInputs = 3, int appendWindowSeconds = 120, int maxBytes = 8_192)
        => new()
        {
            Enabled = true,
            StopGraceSeconds = 5,
            MaxAppendInputs = maxAppendInputs,
            AppendWindowSeconds = appendWindowSeconds,
            MaxPendingInputBytes = maxBytes
        };

    private static AiPushChatRunRegistry Create(
        bool enabled = true, long? userId = UserId, int maxAppendInputs = 3)
    {
        var options = Options.Create(new AiOptions
        {
            Chat = new AiChatRunControlOptions
            {
                Enabled = enabled,
                StopGraceSeconds = 5,
                MaxAppendInputs = maxAppendInputs,
                AppendWindowSeconds = 120,
                MaxPendingInputBytes = 8_192
            }
        });
        return new AiPushChatRunRegistry(new IncrementingIdGenerator(),
            new StubCurrentUser(userId), NewClock(), options,
            NullLogger<AiPushChatRunRegistry>.Instance);
    }

    private sealed class StubCurrentUser(long? userId) : ICurrentUser
    {
        public LoginUser? LoginUser { get; } = userId is null ? null : new LoginUser { UserId = userId };
    }

    private sealed class IncrementingIdGenerator : IIdGenerator
    {
        private long _next = 1;

        public long NextId() => _next++;
    }
}
