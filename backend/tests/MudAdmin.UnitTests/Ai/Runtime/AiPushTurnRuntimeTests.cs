using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using MudAdmin.AI.Runtime;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.UnitTests.Ai.Runtime;

/// <summary>
/// Push 运行运行时单元测试：关闭拒绝、轮次号解析、preempt 消费/超时降级、stop 单飞与分级、
/// 归属判定、重启归位（复用活动行并恢复纠偏信号）、收尾释放。
/// </summary>
public sealed class AiPushTurnRuntimeTests
{
    private const long UserId = 7;
    private const string SessionId = "s1";

    [Fact]
    public async Task 关闭时_preempt与stop一律not_running且不落库()
    {
        var (runtime, store, _) = Create(enabled: false);

        var preempt = await runtime.PreemptAsync(900, "请聚焦成本");
        var stop = await runtime.StopAsync(900, AiPushStopModes.Graceful);

        Assert.False(preempt.Applied);
        Assert.Equal(AiPushErrorCodes.NotRunning, preempt.ErrorCode);
        Assert.Equal(SysAiPushTurn.StatusIdle, preempt.Status);
        Assert.False(stop.Applied);
        Assert.Equal(AiPushErrorCodes.NotRunning, stop.ErrorCode);
        Assert.Empty(store.Rows);
    }

    [Fact]
    public async Task AttachNew_按会话已完成轮数取下一轮并挂到当前流()
    {
        var brief = Brief(SessionId, turnCount: 3);
        var (runtime, store, _) = Create(brief: brief);

        var handle = await runtime.AttachNewAsync(SessionId);

        var row = store.Require(handle.RunId);
        Assert.Equal(4, row.TurnNo);
        Assert.Equal(SessionId, row.SessionId);
        Assert.Equal(SysAiPushTurn.StatusPlanning, row.Status);
    }

    [Fact]
    public async Task AttachNew_未登录或无会话时轮次按首轮()
    {
        var (runtime, store, _) = Create(userId: null);

        var handle = await runtime.AttachNewAsync(SessionId);

        Assert.Equal(1, store.Require(handle.RunId).TurnNo);
    }

    [Fact]
    public async Task preempt写入后安全边界消费返回消息并清空载荷()
    {
        var (runtime, store, _) = Create();
        var handle = await runtime.AttachAsync(501, SessionId, 2);
        var result = await runtime.PreemptAsync(handle.RunId, "请聚焦成本");

        Assert.True(result.Applied);
        Assert.Null(result.ErrorCode);
        Assert.NotNull(store.Require(handle.RunId).PreemptPayloadJson);

        var (applied, message, timedOut) = await runtime.ConsumePreemptAsync(handle.RunId);

        Assert.True(applied);
        Assert.Equal("请聚焦成本", message);
        Assert.False(timedOut);
        Assert.Null(store.Require(handle.RunId).PreemptPayloadJson);
    }

    [Fact]
    public async Task preempt超时未应用按未应用降级但仍清空载荷()
    {
        var (runtime, store, clock) = Create(preemptTimeoutMs: 500);
        var handle = await runtime.AttachAsync(502, SessionId, 2);
        await runtime.PreemptAsync(handle.RunId, "请聚焦成本");

        clock.Advance(TimeSpan.FromMilliseconds(600));
        var (applied, message, timedOut) = await runtime.ConsumePreemptAsync(handle.RunId);

        Assert.False(applied);
        Assert.Null(message);
        Assert.True(timedOut);
        Assert.Null(store.Require(handle.RunId).PreemptPayloadJson);
    }

    [Fact]
    public async Task graceful停止只生效一次且句柄记录模式()
    {
        var (runtime, store, _) = Create();
        var handle = await runtime.AttachAsync(503, SessionId, 2);
        await runtime.MarkActiveAsync(handle.RunId);
        var first = await runtime.StopAsync(handle.RunId, AiPushStopModes.Graceful);
        var second = await runtime.StopAsync(handle.RunId, AiPushStopModes.Graceful);

        Assert.True(first.Applied);
        Assert.Equal(SysAiPushTurn.StatusStopping, first.Status);
        Assert.False(second.Applied);
        Assert.Equal(AiPushErrorCodes.NotRunning, second.ErrorCode);
        Assert.Equal(SysAiPushTurn.StatusStopping, store.Require(handle.RunId).Status);

        Assert.True(handle.IsStopRequested);
        Assert.Equal(AiPushStopModes.Graceful, handle.StopMode);
    }

    [Fact]
    public async Task 非法停止模式直接拒绝()
    {
        var (runtime, _, _) = Create();

        var result = await runtime.StopAsync(504, "explode");

        Assert.False(result.Applied);
        Assert.Equal(AiPushErrorCodes.InvalidMode, result.ErrorCode);
        Assert.Equal(SysAiPushTurn.StatusIdle, result.Status);
    }

    [Fact]
    public async Task IsOwnerAsync_以会话可见性为准且不存在与越权同语义()
    {
        var (runtime, _, _) = Create(brief: Brief(SessionId, turnCount: 1));
        var handle = await runtime.AttachAsync(505, SessionId, 2);
        Assert.True(await runtime.IsOwnerAsync(handle.RunId, UserId));
        Assert.False(await runtime.IsOwnerAsync(handle.RunId, 8));
        Assert.False(await runtime.IsOwnerAsync(404_404, UserId));
        Assert.False(await runtime.IsOwnerAsync(handle.RunId, 0));
    }

    [Fact]
    public async Task 重启归位_复用活动行并恢复纠偏信号()
    {
        var (oldRuntime, store, _) = Create();
        var handle = await oldRuntime.AttachAsync(506, SessionId, 2);
        await oldRuntime.MarkActiveAsync(handle.RunId);
        await oldRuntime.PreemptAsync(handle.RunId, "重启前的纠偏");
        var leaseBefore = store.Require(handle.RunId).LeaseExpireAt;

        var (newRuntime, _, _) = Create(store: store);
        var recovered = await newRuntime.AttachAsync(handle.RunId, SessionId, 2);

        Assert.Equal(handle.RunId, recovered.RunId);
        var row = store.Require(handle.RunId);
        Assert.Equal(SysAiPushTurn.StatusActive, row.Status);
        Assert.NotNull(row.PreemptPayloadJson);
        Assert.NotNull(leaseBefore);

        var (applied, message, timedOut) = await newRuntime.ConsumePreemptAsync(handle.RunId);

        Assert.True(applied);
        Assert.Equal("重启前的纠偏", message);
        Assert.False(timedOut);
        Assert.Null(store.Require(handle.RunId).PreemptPayloadJson);
    }

    [Fact]
    public async Task 重启归位_停止中的行恢复graceful停止信号()
    {
        var (oldRuntime, store, _) = Create();
        var handle = await oldRuntime.AttachAsync(508, SessionId, 2);
        await oldRuntime.MarkActiveAsync(handle.RunId);
        await oldRuntime.StopAsync(handle.RunId, AiPushStopModes.Graceful);

        var (newRuntime, _, _) = Create(store: store);
        var recovered = await newRuntime.AttachAsync(handle.RunId, SessionId, 2);

        Assert.Equal(SysAiPushTurn.StatusStopping, recovered.Status);
        Assert.True(recovered.IsStopRequested);
        Assert.Equal(AiPushStopModes.Graceful, recovered.StopMode);
    }

    [Fact]
    public async Task 重启归位_停止中的行恢复immediate取消源()
    {
        var (oldRuntime, store, _) = Create();
        var handle = await oldRuntime.AttachAsync(509, SessionId, 2);
        await oldRuntime.MarkActiveAsync(handle.RunId);
        await oldRuntime.StopAsync(handle.RunId, AiPushStopModes.Immediate);

        var (newRuntime, _, _) = Create(store: store);
        var recovered = await newRuntime.AttachAsync(handle.RunId, SessionId, 2);

        Assert.True(recovered.IsStopRequested);
        Assert.Equal(AiPushStopModes.Immediate, recovered.StopMode);
        Assert.True(recovered.IsImmediateStop);
        Assert.True(recovered.ImmediateStopToken.IsCancellationRequested);
    }

    [Fact]
    public async Task Complete_归idle并释放句柄与当前流()
    {
        var (runtime, store, _) = Create();
        var handle = await runtime.AttachAsync(507, SessionId, 2);

        await runtime.CompleteAsync(handle.RunId);

        Assert.Equal(SysAiPushTurn.StatusIdle, store.Require(handle.RunId).Status);
        var (applied, message, timedOut) = await runtime.ConsumePreemptAsync(handle.RunId);
        Assert.False(applied);
        Assert.Null(message);
        Assert.False(timedOut);
    }

    private static (AiPushTurnRuntime Runtime, FakePushTurnStore Store, FakeTimeProvider Clock) Create(
        bool enabled = true,
        int preemptTimeoutMs = 5_000,
        int leaseSeconds = 120,
        long? userId = UserId,
        AiChatSessionBrief? brief = null,
        FakePushTurnStore? store = null)
    {
        store ??= new FakePushTurnStore();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var options = Options.Create(new AiOptions
        {
            Push = new()
            {
                Enabled = enabled,
                PreemptTimeoutMs = preemptTimeoutMs,
                LeaseSeconds = leaseSeconds
            }
        });
        var sessionStore = Substitute.For<IAiChatSessionStore>();
        // 会话端口对「不存在 / 越权」同语义返回 null：仅本用户可见
        sessionStore.GetBriefAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => brief is not null && call.ArgAt<long>(0) == UserId ? brief with { } : null);
        var runtime = new AiPushTurnRuntime(store, new IncrementingIdGenerator(), sessionStore,
            new StubCurrentUser(userId), clock, options, NullLogger<AiPushTurnRuntime>.Instance);
        return (runtime, store, clock);
    }

    private static AiChatSessionBrief Brief(string sessionId, int turnCount)
        => new(sessionId, "gpt-test", null, null, "user", UserId, turnCount, null, DateTime.UtcNow);

    private sealed class StubCurrentUser(long? userId) : ICurrentUser
    {
        public LoginUser? LoginUser { get; } = userId is null ? null : new LoginUser { UserId = userId };
    }

    private sealed class IncrementingIdGenerator : IIdGenerator
    {
        private long _next = 1;

        public long NextId() => _next++;
    }

    /// <summary>内存版运行态存储：实现与 SQL 版一致的条件更新（CAS）语义，供运行时用例隔离数据库。</summary>
    private sealed class FakePushTurnStore : IAiPushTurnStore
    {
        private readonly object _gate = new();
        private readonly Dictionary<long, SysAiPushTurn> _rows = new();

        public IReadOnlyCollection<SysAiPushTurn> Rows
        {
            get { lock (_gate) { return _rows.Values.ToList(); } }
        }

        public SysAiPushTurn Require(long runId)
        {
            lock (_gate)
            {
                if (!_rows.TryGetValue(runId, out var row))
                {
                    throw new InvalidOperationException($"缺少 Push 运行行：runId={runId}");
                }

                return Clone(row);
            }
        }

        public Task<SysAiPushTurn?> FindByIdAsync(long id, CancellationToken ct = default)
        {
            lock (_gate)
            {
                var hit = _rows.Values.FirstOrDefault(a => a.Id == id);
                return Task.FromResult(hit is null ? null : Clone(hit));
            }
        }

        public Task<SysAiPushTurn?> FindByRunIdAsync(long runId, CancellationToken ct = default)
        {
            lock (_gate)
            {
                return Task.FromResult(_rows.TryGetValue(runId, out var row) ? Clone(row) : null);
            }
        }

        public Task<bool> TryStartAsync(SysAiPushTurn row, CancellationToken ct = default)
        {
            lock (_gate)
            {
                if (_rows.ContainsKey(row.RunId))
                {
                    return Task.FromResult(false);
                }

                _rows[row.RunId] = Clone(row);
                return Task.FromResult(true);
            }
        }

        public Task<AiPushSignalOutcome> TryApplyPreemptAsync(long runId, string payloadJson,
            DateTime nowUtc, CancellationToken ct = default)
        {
            lock (_gate)
            {
                if (!_rows.TryGetValue(runId, out var row)
                    || row.Status is not (SysAiPushTurn.StatusPlanning or SysAiPushTurn.StatusActive)
                    || !string.IsNullOrEmpty(row.PreemptPayloadJson))
                {
                    return Task.FromResult(Deny(runId));
                }

                row.PreemptPayloadJson = payloadJson;
                row.UpdateTime = nowUtc;
                return Task.FromResult(new AiPushSignalOutcome(true, row.Status, null));
            }
        }

        public Task<AiPushSignalOutcome> TryApplyStopAsync(long runId, string stopMode,
            DateTime nowUtc, CancellationToken ct = default)
        {
            lock (_gate)
            {
                if (!_rows.TryGetValue(runId, out var row)
                    || row.Status is not (SysAiPushTurn.StatusPlanning or SysAiPushTurn.StatusActive))
                {
                    return Task.FromResult(Deny(runId));
                }

                row.Status = SysAiPushTurn.StatusStopping;
                row.StopMode = stopMode;
                row.UpdateTime = nowUtc;
                return Task.FromResult(new AiPushSignalOutcome(true, row.Status, null));
            }
        }

        public Task<bool> MarkActiveAsync(long runId, DateTime nowUtc, CancellationToken ct = default)
        {
            lock (_gate)
            {
                if (!_rows.TryGetValue(runId, out var row) || row.Status != SysAiPushTurn.StatusPlanning)
                {
                    return Task.FromResult(false);
                }

                row.Status = SysAiPushTurn.StatusActive;
                row.UpdateTime = nowUtc;
                return Task.FromResult(true);
            }
        }

        public Task<bool> ClearPreemptAsync(long runId, DateTime nowUtc, CancellationToken ct = default)
        {
            lock (_gate)
            {
                if (!_rows.TryGetValue(runId, out var row) || row.PreemptPayloadJson is null)
                {
                    return Task.FromResult(false);
                }

                row.PreemptPayloadJson = null;
                row.UpdateTime = nowUtc;
                return Task.FromResult(true);
            }
        }

        public Task<bool> CompleteAsync(long runId, DateTime nowUtc, CancellationToken ct = default)
        {
            lock (_gate)
            {
                if (!_rows.TryGetValue(runId, out var row) || row.Status == SysAiPushTurn.StatusIdle)
                {
                    return Task.FromResult(false);
                }

                row.Status = SysAiPushTurn.StatusIdle;
                row.StopMode = null;
                row.LeaseExpireAt = null;
                row.UpdateTime = nowUtc;
                return Task.FromResult(true);
            }
        }

        public Task<bool> RenewLeaseAsync(long runId, DateTime nowUtc, int leaseSeconds,
            CancellationToken ct = default)
        {
            lock (_gate)
            {
                if (!_rows.TryGetValue(runId, out var row)
                    || row.Status is not (SysAiPushTurn.StatusPlanning or SysAiPushTurn.StatusActive))
                {
                    return Task.FromResult(false);
                }

                row.LeaseExpireAt = nowUtc.AddSeconds(Math.Max(1, leaseSeconds));
                row.UpdateTime = nowUtc;
                return Task.FromResult(true);
            }
        }

        public Task<int> ReclaimExpiredLeasesAsync(DateTime nowUtc, int batchSize,
            CancellationToken ct = default)
        {
            lock (_gate)
            {
                var ids = _rows.Values
                    .Where(a => a.Status != SysAiPushTurn.StatusIdle
                                && a.LeaseExpireAt is { } expire && expire <= nowUtc)
                    .Select(a => a.RunId)
                    .Take(Math.Clamp(batchSize, 1, 100))
                    .ToList();
                foreach (var id in ids)
                {
                    var row = _rows[id];
                    row.Status = SysAiPushTurn.StatusIdle;
                    row.PreemptPayloadJson = null;
                    row.StopMode = null;
                    row.LeaseExpireAt = null;
                    row.UpdateTime = nowUtc;
                }

                return Task.FromResult(ids.Count);
            }
        }

        private AiPushSignalOutcome Deny(long runId)
        {
            lock (_gate)
            {
                var status = _rows.TryGetValue(runId, out var row) ? row.Status : string.Empty;
                var code = string.IsNullOrEmpty(status) ? AiPushErrorCodes.NotFound : AiPushErrorCodes.NotRunning;
                return new AiPushSignalOutcome(false, status, code);
            }
        }

        private static SysAiPushTurn Clone(SysAiPushTurn row) => new()
        {
            Id = row.Id,
            RunId = row.RunId,
            SessionId = row.SessionId,
            TurnNo = row.TurnNo,
            Status = row.Status,
            PreemptPayloadJson = row.PreemptPayloadJson,
            StopMode = row.StopMode,
            LeaseExpireAt = row.LeaseExpireAt,
            CreateTime = row.CreateTime,
            UpdateTime = row.UpdateTime,
        };
    }
}
