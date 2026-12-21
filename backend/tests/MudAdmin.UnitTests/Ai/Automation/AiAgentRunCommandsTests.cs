using System.Text.Json;

using NSubstitute;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Application.Ai.Automation;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;
using MudAdmin.Domain.AI;

namespace MudAdmin.UnitTests.Ai.Automation;

/// <summary>
/// P3 命令测试：人工重跑与投递失败重投。
/// 重点验证「原记录不被覆盖、独立 run_key、终态/归属门槛」这三类最容易静默放水的约束。
/// </summary>
public sealed class AiAgentRunCommandsTests
{
    private const long OwnerUserId = 7;
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 9, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task 重跑声明合法续跑来源应复用来源会话()
    {
        var harness = Build(jobParams: JsonSerializer.Serialize(
            new AiAgentRunTaskOptions(7, "巡检", MaxTurns: 8, ResumeRunId: 9), JsonDefaults.Storage));
        harness.Store.ExtraRuns[9] = harness.Store.Source! with { Id = 9, SessionId = "session-from-source" };

        var id = await harness.Handler.Handle(new RetryAiAgentRunCommand(1), default);

        Assert.Equal(2, id);
        var create = Assert.Single(harness.Store.Inserts);
        Assert.Equal("session-from-source", create.SessionId);
        Assert.NotEqual(create.RunKey, create.SessionId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("cross-job")]
    [InlineData("cross-owner")]
    public async Task 重跑续跑来源非法应拒绝(string? kind)
    {
        var harness = Build(jobParams: JsonSerializer.Serialize(
            new AiAgentRunTaskOptions(7, "巡检", MaxTurns: 8, ResumeRunId: 9), JsonDefaults.Storage));
        if (kind == "cross-job")
        {
            harness.Store.ExtraRuns[9] = harness.Store.Source! with { Id = 9, JobId = 99 };
        }
        else if (kind == "cross-owner")
        {
            harness.Store.ExtraRuns[9] = harness.Store.Source! with { Id = 9, OwnerUserId = 99 };
        }

        await Assert.ThrowsAsync<ServiceException>(
            () => harness.Handler.Handle(new RetryAiAgentRunCommand(1), default).AsTask());
        Assert.Empty(harness.Store.Inserts);
    }

    [Fact]
    public async Task 重跑失败运行应新落独立待运行行()
    {
        var harness = Build();
        var id = await harness.Handler.Handle(new RetryAiAgentRunCommand(1), default);

        Assert.Equal(2, id);
        var create = Assert.Single(harness.Store.Inserts);
        Assert.EndsWith("-manual-1", create.RunKey, StringComparison.Ordinal);
        Assert.NotEqual(harness.Store.Source!.RunKey, create.RunKey);
        Assert.Equal(create.RunKey, create.SessionId);
        Assert.Equal(harness.Store.Source.JobId, create.JobId);
        Assert.Equal(harness.Store.Source.OwnerUserId, create.OwnerUserId);
        Assert.Equal(8, create.MaxTurns);
    }

    [Theory]
    [InlineData(SysAiAgentRun.StatusSucceeded)]
    [InlineData(SysAiAgentRun.StatusRunning)]
    [InlineData(SysAiAgentRun.StatusPending)]
    public async Task 非可重跑状态应拒绝(string status)
    {
        var harness = Build(status: status);

        await Assert.ThrowsAsync<ServiceException>(
            () => harness.Handler.Handle(new RetryAiAgentRunCommand(1), default).AsTask());
        Assert.Empty(harness.Store.Inserts);
    }

    [Fact]
    public async Task 越权重跑应返回零且不落行()
    {
        var harness = Build(currentUserId: 99);

        var id = await harness.Handler.Handle(new RetryAiAgentRunCommand(1), default);

        Assert.Equal(0, id);
        Assert.Empty(harness.Store.Inserts);
    }

    [Fact]
    public async Task 关联任务被删应拒绝重跑()
    {
        var harness = Build(jobExists: false);

        await Assert.ThrowsAsync<ServiceException>(
            () => harness.Handler.Handle(new RetryAiAgentRunCommand(1), default).AsTask());
    }

    [Fact]
    public async Task 任务参数非法应拒绝重跑()
    {
        var harness = Build(jobParams: "{ not json");

        await Assert.ThrowsAsync<ServiceException>(
            () => harness.Handler.Handle(new RetryAiAgentRunCommand(1), default).AsTask());
    }

    [Fact]
    public async Task system模式带写白名单应拒绝重跑()
    {
        var harness = Build(jobParams: JsonSerializer.Serialize(
            new AiAgentRunTaskOptions(7, "巡检",
                RunIdentity: SysAiAgentRun.IdentitySystem,
                WriteToolWhitelist: ["start_process"]), JsonDefaults.Storage));

        await Assert.ThrowsAsync<ServiceException>(
            () => harness.Handler.Handle(new RetryAiAgentRunCommand(1), default).AsTask());
    }

    /// <summary>同秒重复重跑：-manual-1 冲突时递增到 -manual-2，始终不覆盖既有键。</summary>
    [Fact]
    public async Task 同秒重复重跑应递增后缀()
    {
        var harness = Build();
        harness.Store.InsertResults.Enqueue(false);
        harness.Store.InsertResults.Enqueue(true);
        harness.Store.NewRunId = 5;

        var id = await harness.Handler.Handle(new RetryAiAgentRunCommand(1), default);

        Assert.Equal(5, id);
        Assert.Equal(2, harness.Store.Inserts.Count);
        Assert.EndsWith("-manual-2", harness.Store.Inserts[^1].RunKey, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 重投成功应回写已投递()
    {
        var harness = Build(deliveryStatus: SysAiAgentRun.DeliveryFailed);

        var result = await harness.RedeliverHandler.Handle(new RedeliverAiAgentRunCommand(1), default);

        Assert.True(result);
        await harness.Messages.Received(1).PublishMessageAsync(Arg.Any<IReadOnlyList<long>>(),
            Arg.Any<PushPayload>(), Arg.Any<CancellationToken>());
        Assert.Equal(SysAiAgentRun.DeliveryDelivered, harness.Store.LastDelivery);
    }

    [Fact]
    public async Task 未结束运行重投应拒绝()
    {
        var harness = Build(status: SysAiAgentRun.StatusRunning);

        await Assert.ThrowsAsync<ServiceException>(
            () => harness.RedeliverHandler.Handle(new RedeliverAiAgentRunCommand(1), default).AsTask());
    }

    [Fact]
    public async Task 非投递失败运行重投应拒绝()
    {
        var harness = Build(deliveryStatus: SysAiAgentRun.DeliveryDelivered);

        await Assert.ThrowsAsync<ServiceException>(
            () => harness.RedeliverHandler.Handle(new RedeliverAiAgentRunCommand(1), default).AsTask());
    }

    /// <summary>投递标题文案取自字典：用终态到中文标签的最小映射替身，保持既有标题断言口径。</summary>
    private static IDictService CreateDictService()
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Pending"] = "待运行",
            ["Running"] = "运行中",
            ["Succeeded"] = "成功",
            ["Failed"] = "失败",
            ["Cancelled"] = "已取消",
            ["Interrupted"] = "已中断",
            ["NeedsAttention"] = "需人工处理"
        };
        var service = Substitute.For<IDictService>();
        service.GetDictLabelAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<string?>(),
            Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var value = call.ArgAt<string?>(1);
                return Task.FromResult<string?>(value is null ? null : labels.GetValueOrDefault(value, value));
            });
        return service;
    }

    private static CommandHarness Build(
        string status = SysAiAgentRun.StatusFailed,
        string deliveryStatus = SysAiAgentRun.DeliveryFailed,
        long currentUserId = OwnerUserId,
        bool jobExists = true,
        string? jobParams = null)
    {
        var store = new RecordingRunStore
        {
            Source = new AiAgentRunSnapshot(1L, "42:20261216010203", 42L, OwnerUserId,
                SysAiAgentRun.IdentityCreator, OwnerUserId, "42:20261216010203", 7L, null,
                status, 1, 10, 2, 200, 400, null,
                new DateTime(2026, 12, 16, 1, 2, 0, DateTimeKind.Utc),
                new DateTime(2026, 12, 16, 1, 3, 0, DateTimeKind.Utc),
                null, "模型调用失败", null, deliveryStatus,
                new DateTime(2026, 12, 16, 1, 2, 3, DateTimeKind.Utc))
        };

        var jobRepository = Substitute.For<ISysJobRepository>();
        jobRepository.GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(_ => jobExists
                ? new SysJob
                {
                    JobId = 42,
                    JobName = "每日巡检",
                    JobParams = jobParams ?? JsonSerializer.Serialize(
                        new AiAgentRunTaskOptions(7, "每日巡检", MaxTurns: 8), JsonDefaults.Storage)
                }
                : null);

        var user = Substitute.For<ICurrentUser>();
        user.LoginUser.Returns(new LoginUser { UserId = currentUserId });
        // 默认接口实现不会被代理执行，需显式打桩
        user.UserId.Returns(currentUserId);

        var options = Options.Create(new AiOptions { Automation = new AiAutomationOptions() });
        var handler = new RetryAiAgentRunCommandHandler(store, jobRepository, user,
            new FixedClock(Now), options);

        var messages = Substitute.For<IMessageService>();
        var deliverer = new AiAgentRunDeliverer(NullLogger<AiAgentRunDeliverer>.Instance,
            store, jobRepository, messages, CreateDictService());
        var redeliverHandler = new RedeliverAiAgentRunCommandHandler(store, deliverer, user);

        return new CommandHarness(store, handler, redeliverHandler, messages);
    }

    private sealed class CommandHarness(
        RecordingRunStore store,
        RetryAiAgentRunCommandHandler handler,
        RedeliverAiAgentRunCommandHandler redeliverHandler,
        IMessageService messages)
    {
        public RecordingRunStore Store { get; } = store;

        public RetryAiAgentRunCommandHandler Handler { get; } = handler;

        public RedeliverAiAgentRunCommandHandler RedeliverHandler { get; } = redeliverHandler;

        public IMessageService Messages { get; } = messages;
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    /// <summary>只实现重跑/重投用到的成员，其余保持未支持。</summary>
    private sealed class RecordingRunStore : IAiAgentRunStore
    {
        public AiAgentRunSnapshot? Source { get; set; }

        public Dictionary<long, AiAgentRunSnapshot> ExtraRuns { get; } = [];

        public List<AiAgentRunCreate> Inserts { get; } = [];

        public Queue<bool> InsertResults { get; } = new();

        public long NewRunId { get; set; } = 2;

        public string? LastDelivery { get; private set; }

        public Task<AiAgentRunSnapshot?> FindByIdAsync(long id, CancellationToken ct = default)
            => Task.FromResult(id == Source?.Id ? Source : ExtraRuns.GetValueOrDefault(id));

        public Task<AiAgentRunSnapshot?> FindByRunKeyAsync(string runKey, CancellationToken ct = default)
            => Task.FromResult<AiAgentRunSnapshot?>(Source is { } source && source.RunKey == runKey
                ? Source with { Id = NewRunId, RunKey = runKey }
                : new AiAgentRunSnapshot(NewRunId, runKey, 42, OwnerUserId,
                    SysAiAgentRun.IdentityCreator, OwnerUserId, runKey, 7, null,
                    SysAiAgentRun.StatusPending, 0, 10, 0, 0, 0, null, null, null,
                    null, null, null, SysAiAgentRun.DeliveryPending, Now.UtcDateTime));

        public Task<AiAgentRunDetails?> GetDetailsAsync(long id, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> TryInsertPendingAsync(AiAgentRunCreate create, CancellationToken ct = default)
        {
            Inserts.Add(create);
            return Task.FromResult(InsertResults.Count > 0 ? InsertResults.Dequeue() : true);
        }

        public Task<IReadOnlyList<AiAgentRunSnapshot>> TakePendingAsync(DateTime nowUtc,
            int pickupDelaySeconds, int leaseSeconds, int limit, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> RenewLeaseAsync(long id, int attempts, DateTime nowUtc, int leaseSeconds,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<AiAgentRunSnapshot>> ListExpiredLeasesAsync(DateTime nowUtc, int limit,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> ReclaimExpiredLeaseAsync(long id, bool retryOnFailure, int maxAttempts,
            DateTime nowUtc, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> UpdateProgressAsync(long id, int usedTurns, int usedTokens, DateTime nowUtc,
            long? agentVersionId = null, IReadOnlyList<AiToolCallTrace>? toolCalls = null,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<int> PurgeExpiredTerminalAsync(DateTime cutoffUtc, int batchSize,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> SetFinishedAsync(long id, string status, string? errorCode, string? errorMessage,
            string? resultSummary, DateTime finishedAt, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> MarkDeliveryAsync(long id, string deliveryStatus, CancellationToken ct = default)
        {
            LastDelivery = deliveryStatus;
            return Task.FromResult(true);
        }

        public Task<bool> CancelAsync(long id, DateTime nowUtc, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> DeleteAsync(long id, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<PageResult<AiAgentRunListItem>> ListAsync(AiAgentRunListFilter filter,
            CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
