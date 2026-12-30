using System.Text.Json;

using Mediator;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.AI.Automation;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Application.AI;
using MudAdmin.Application.AI.Automation;
using MudAdmin.Application.AI.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Identity;
using MudAdmin.SharedKernel.Domain;

using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;
using MudAdmin.Domain.AI;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Runtime;

namespace MudAdmin.IntegrationTests.AI;

/// <summary>
/// 自动运行运行时（docs/需求说明-05-AI.md）：
/// 用确定性假件验证「轮询回收 → 领取 → 作用域内执行引擎 → 终态与投递」的端到端接线，
/// 以及总开关关闭时完全不启动轮询；不依赖真实大模型与外部调度。
/// </summary>
[Trait("Category", "Component")]
public sealed class AiAgentRuntimeTests
{
    private const long OwnerUserId = 42;

    [Fact]
    public async Task 轮询应先回收再领取并驱动记录到终态()
    {
        var store = new InMemoryRunStore();
        store.SeedPending(NewSnapshot());
        var (runtime, _, chat, messages, _) = Build(store);

        await runtime.TickAsync(AutomationOptions(), CancellationToken.None);
        await WaitUntilTerminalAsync(store);

        Assert.True(store.ReclaimCalled, "回收必须先于领取");
        var row = await store.FindByIdAsync(1);
        Assert.Equal(SysAiAgentRun.StatusSucceeded, row!.Status);
        Assert.Equal(1, row.Attempts);
        Assert.NotNull(row.StartedAt);
        Assert.Equal(SysAiAgentRun.DeliveryDelivered, row.DeliveryStatus);
        Assert.True(chat.Called);
        Assert.Equal(new long[] { OwnerUserId }, messages.Recipients);
        Assert.Contains("AI 自动任务完成", messages.Payload!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 无待运行记录时不应调用执行引擎()
    {
        var store = new InMemoryRunStore();
        var (runtime, _, chat, _, _) = Build(store);

        await runtime.TickAsync(AutomationOptions(), CancellationToken.None);

        Assert.False(chat.Called);
    }

    /// <summary>回收逐行裁决：任务声明 retryOnFailure=true 才允许回到待运行，未声明按不可重试处理。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public async Task 回收应按任务自身声明的重试策略裁决(bool? retryOnFailure)
    {
        var store = new InMemoryRunStore();
        store.ExpiredToReturn = [NewSnapshot()];
        var (runtime, _, _, messages, _) = Build(store, retryOnFailure: retryOnFailure);

        await runtime.TickAsync(AutomationOptions(), CancellationToken.None);

        var reclaim = Assert.Single(store.Reclaims);
        Assert.Equal(1, reclaim.Id);
        Assert.Equal(retryOnFailure == true, reclaim.RetryOnFailure);
        Assert.Equal(3, reclaim.MaxAttempts);

        // 回到 Pending 的重试不投递；转 Failed 的终态必须投递失败告警
        if (retryOnFailure == true)
        {
            Assert.Null(messages.Recipients);
        }
        else
        {
            Assert.Equal(new long[] { OwnerUserId }, messages.Recipients);
            Assert.Contains("AI 自动任务失败", messages.Payload!.Message, StringComparison.Ordinal);
            Assert.Contains("lease_lost", messages.Payload.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>总开关关闭时 ExecuteAsync 直接返回：不注册任何领取动作，既有 Pending 原样保留。</summary>
    [Fact]
    public async Task 总开关关闭时不应启动轮询()
    {
        var store = new InMemoryRunStore();
        store.SeedPending(NewSnapshot());
        var (runtime, _, chat, _, _) = Build(store, enabled: false);

        // StartAsync 在 ExecuteAsync 同步完成时返回其任务本身，可据此断言「开关关闭即不轮询」
        await runtime.StartAsync(CancellationToken.None);

        Assert.False(store.ReclaimCalled);
        Assert.False(chat.Called);
        Assert.Equal(SysAiAgentRun.StatusPending, (await store.FindByIdAsync(1))!.Status);
    }

    /// <summary>过期 Running 编排运行回收：归位 Failed(LEASE_EXPIRED)，不回 Pending、不重跑。</summary>
    [Fact]
    public async Task 过期_Running_编排运行应归位_租约过期失败()
    {
        var store = new InMemoryRunStore();
        var workflowStore = new InMemoryWorkflowRunStore();
        workflowStore.ExpiredRunning.Add(new SysAiWorkflowRun
        {
            Id = 77,
            RunKey = "run-77",
            UsedNodes = 3,
            UsedTokens = 9
        });
        var (runtime, _, _, _, _) = Build(store, workflowStore: workflowStore);

        await runtime.TickAsync(AutomationOptions(), CancellationToken.None);

        var completion = Assert.Single(workflowStore.Completions);
        Assert.Equal(77, completion.RunId);
        Assert.Equal(AiWorkflowRunStatuses.Failed, completion.Status);
        Assert.Equal(AiOrchestrationRunCodes.LeaseExpired, completion.ErrorCode);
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

    private static AiAutomationOptions AutomationOptions() => new()
    {
        Enabled = true,
        MaxConcurrentRuns = 1,
        PickupDelaySeconds = 0,
        LeaseSeconds = 30,
        MaxAttempts = 3
    };

    private static async Task WaitUntilTerminalAsync(InMemoryRunStore store)
    {
        // 运行在 Task.Run 中执行，等它收敛到终态且投递回写完成（有超时保护，失败会显式断言而不是挂起）
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            var row = await store.FindByIdAsync(1);
            if (row?.Status is SysAiAgentRun.StatusSucceeded or SysAiAgentRun.StatusFailed
                or SysAiAgentRun.StatusNeedsAttention)
            {
                if (row.DeliveryStatus is SysAiAgentRun.DeliveryDelivered
                    or SysAiAgentRun.DeliveryFailed or SysAiAgentRun.DeliverySkipped)
                {
                    return;
                }
            }
            await Task.Delay(20);
        }

        Assert.Fail("运行时未在预期时间内把记录推进到终态");
    }

    private static (AiAgentRuntime Runtime, InMemoryRunStore Store, FakeChatClient Chat,
        RecordingMessageService Messages, InMemoryWorkflowRunStore WorkflowStore) Build(
        InMemoryRunStore store, bool enabled = true, bool? retryOnFailure = null,
        InMemoryWorkflowRunStore? workflowStore = null)
    {
        var jobRepository = Substitute.For<ISysJobRepository>();
        jobRepository.GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(new SysJob
            {
                JobId = 42,
                JobName = "每日巡检",
                JobParams = JsonSerializer.Serialize(
                    new AiAgentRunTaskOptions(7, "每日巡检", RetryOnFailure: retryOnFailure),
                    JsonDefaults.Storage)
            });

        var agentReader = Substitute.For<IAiAgentRuntimeReader>();
        agentReader.GetAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new AiPublishedAgent(7, 70, "agent-7", "巡检助手", "负责每日巡检",
                1, "hash", new AiAgentSnapshot("single", "chat-main",
                    new AiAgentPromptSnapshot("system.assistant", 1, "正文"),
                    new AiAgentModelParameters(), new AiAgentKnowledgeConfig(),
                    new AiAgentSkillsConfig(), new AiAgentOrchestrationConfig(), new AiAgentBasicConfig()),
                []));

        var loginUsers = Substitute.For<ILoginUserStore>();
        loginUsers.GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(new LoginAccount(OwnerUserId, "owner", "任务归属人", 1, "0", "x", "0"));

        var loginUserBuilder = Substitute.For<ILoginUserBuilder>();
        loginUserBuilder.BuildAsync(Arg.Any<LoginAccount>(), Arg.Any<string?>(), Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(new LoginUser
            {
                UserId = OwnerUserId,
                Username = "owner",
                Nickname = "任务归属人",
                ClientId = "mud-admin-2026",
                DeviceType = "pc"
            });

        var chat = new FakeChatClient(() => new AiChatReply("s-1", "结论：一切正常", "m1",
            InputTokens: 5, OutputTokens: 5, ToolCalls: 1));
        var recorder = new RecordingMessageService();

        var deliverer = new AiAgentRunDeliverer(NullLogger<AiAgentRunDeliverer>.Instance,
            store, jobRepository, recorder, CreateDictService());
        var toolCatalog = Substitute.For<IAiToolCatalog>();
        toolCatalog.ListAsync(Arg.Any<CancellationToken>()).Returns([]);
        var engine = new AiAgentRunEngine(
            NullLogger<AiAgentRunEngine>.Instance,
            chat,
            loginUserBuilder,
            loginUsers,
            jobRepository,
            agentReader,
            store,
            deliverer,
            Substitute.For<IMediator>(),
            toolCatalog,
            new FixedTimeProvider(new DateTimeOffset(2026, 12, 16, 1, 2, 3, TimeSpan.Zero)),
            Options.Create(new AiOptions { Automation = AutomationOptions() }));

        var services = new ServiceCollection();
        services.AddSingleton<IAiAgentRunStore>(store);
        services.AddSingleton<ISysJobRepository>(jobRepository);
        services.AddSingleton(deliverer);
        services.AddSingleton(engine);
        var effectiveWorkflowStore = workflowStore ?? new InMemoryWorkflowRunStore();
        services.AddSingleton<IAiWorkflowRunStore>(effectiveWorkflowStore);
        services.AddSingleton<TimeProvider>(
            new FixedTimeProvider(new DateTimeOffset(2026, 12, 16, 1, 2, 3, TimeSpan.Zero)));
        services.AddSingleton<IOptions<AiOptions>>(Options.Create(new AiOptions { Automation = AutomationOptions() }));
        var provider = services.BuildServiceProvider();

        var runtime = new AiAgentRuntime(
            provider.GetRequiredService<IServiceScopeFactory>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<IOptions<AiOptions>>(),
            NullLogger<AiAgentRuntime>.Instance);
        return (runtime, store, chat, recorder, effectiveWorkflowStore);
    }

    private static AiAgentRunSnapshot NewSnapshot() => new(1, "42:20261216010203", 42, OwnerUserId,
        SysAiAgentRun.IdentityCreator, OwnerUserId, "42:20261216010203", 7, null,
        SysAiAgentRun.StatusPending, 0, 10, 0, 0, 0, null, null, null, null, null, null,
        SysAiAgentRun.DeliveryPending, new DateTime(2026, 12, 16, 1, 2, 3, DateTimeKind.Utc));

    private sealed class FakeChatClient(Func<AiChatReply> reply) : IAiChatClient
    {
        public bool Called { get; private set; }

        public Task<AiChatReply> ChatAsync(AiChatRequest request, CancellationToken ct = default)
        {
            Called = true;
            return Task.FromResult(reply());
        }
    }

    private sealed class RecordingMessageService : IMessageService
    {
        public IReadOnlyList<long>? Recipients { get; private set; }
        public PushPayload? Payload { get; private set; }

        public Task SendMessageAsync(long userId, string message, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task SendMessageAsync(long userId, PushPayload payload, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task SendMessageAsync(PushPayload payload, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishMessageAsync(IReadOnlyList<long> userIds, PushPayload payload,
            CancellationToken ct = default)
        {
            Recipients = userIds;
            Payload = payload;
            return Task.CompletedTask;
        }

        public Task PublishAllAsync(PushPayload payload, CancellationToken ct = default) => Task.CompletedTask;
    }

    /// <summary>内存运行态存储：只实现运行时与引擎实际调用的方法，其余迁移本用例不涉及。</summary>
    private sealed class InMemoryRunStore : IAiAgentRunStore
    {
        private readonly Dictionary<long, AiAgentRunSnapshot> _rows = [];

        public bool ReclaimCalled { get; private set; }

        /// <summary>回收调用参数记录（Id / 是否可重试 / 上限），供逐行裁决断言。</summary>
        public List<(long Id, bool RetryOnFailure, int MaxAttempts)> Reclaims { get; } = [];

        /// <summary>本伪实现返回的过期租约行。</summary>
        public IReadOnlyList<AiAgentRunSnapshot> ExpiredToReturn { get; set; } = [];

        public void SeedPending(AiAgentRunSnapshot row) => _rows[row.Id] = row;

        public Task<AiAgentRunSnapshot?> FindByIdAsync(long id, CancellationToken ct = default)
            => Task.FromResult(_rows.GetValueOrDefault(id));

        public Task<AiAgentRunSnapshot?> FindByRunKeyAsync(string runKey, CancellationToken ct = default)
            => Task.FromResult(_rows.Values.FirstOrDefault(run => run.RunKey == runKey));

        public Task<AiAgentRunDetails?> GetDetailsAsync(long id, CancellationToken ct = default)
            => throw new NotSupportedException("本用例不读取详情");

        public Task<bool> TryInsertPendingAsync(AiAgentRunCreate create, CancellationToken ct = default)
            => throw new NotSupportedException("本用例不经触发器入队");

        public Task<IReadOnlyList<AiAgentRunSnapshot>> TakePendingAsync(DateTime nowUtc,
            int pickupDelaySeconds, int leaseSeconds, int limit, CancellationToken ct = default)
        {
            var taken = _rows.Values
                .Where(row => row.Status == SysAiAgentRun.StatusPending)
                .Take(limit)
                .Select(row => _rows[row.Id] = row with
                {
                    Status = SysAiAgentRun.StatusRunning,
                    Attempts = row.Attempts + 1,
                    StartedAt = nowUtc,
                    LeaseExpireAt = nowUtc.AddSeconds(leaseSeconds)
                })
                .ToList();
            return Task.FromResult<IReadOnlyList<AiAgentRunSnapshot>>(taken);
        }

        public Task<bool> RenewLeaseAsync(long id, int attempts, DateTime nowUtc, int leaseSeconds,
            CancellationToken ct = default)
            => Task.FromResult(_rows.TryGetValue(id, out var row) && row.Attempts == attempts);

        public Task<IReadOnlyList<AiAgentRunSnapshot>> ListExpiredLeasesAsync(DateTime nowUtc, int limit,
            CancellationToken ct = default)
        {
            ReclaimCalled = true;
            return Task.FromResult(ExpiredToReturn);
        }

        public Task<bool> ReclaimExpiredLeaseAsync(long id, bool retryOnFailure, int maxAttempts,
            DateTime nowUtc, CancellationToken ct = default)
        {
            Reclaims.Add((id, retryOnFailure, maxAttempts));
            return Task.FromResult(true);
        }

        public Task<bool> UpdateProgressAsync(long id, int usedTurns, int usedTokens, DateTime nowUtc,
            long? agentVersionId = null, IReadOnlyList<AiToolCallTrace>? toolCalls = null,
            CancellationToken ct = default)
        {
            if (!_rows.TryGetValue(id, out var row))
            {
                return Task.FromResult(false);
            }

            _rows[id] = row with { UsedTurns = usedTurns, UsedTokens = usedTokens };
            return Task.FromResult(true);
        }

        public Task<int> PurgeExpiredTerminalAsync(DateTime cutoffUtc, int batchSize,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> SetFinishedAsync(long id, string status, string? errorCode,
            string? errorMessage, string? resultSummary, DateTime finishedAt, CancellationToken ct = default)
        {
            if (!_rows.TryGetValue(id, out var row)
                || row.Status is SysAiAgentRun.StatusSucceeded or SysAiAgentRun.StatusFailed
                    or SysAiAgentRun.StatusNeedsAttention or SysAiAgentRun.StatusCancelled)
            {
                return Task.FromResult(false);
            }

            _rows[id] = row with
            {
                Status = status,
                ErrorCode = errorCode,
                ErrorMessage = errorMessage,
                ResultSummary = resultSummary,
                FinishedAt = finishedAt,
                LeaseExpireAt = null
            };
            return Task.FromResult(true);
        }

        public Task<bool> MarkDeliveryAsync(long id, string deliveryStatus, CancellationToken ct = default)
        {
            if (!_rows.TryGetValue(id, out var row))
            {
                return Task.FromResult(false);
            }

            _rows[id] = row with { DeliveryStatus = deliveryStatus };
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

    /// <summary>内存编排运行存储：只实现租约回收与终态收口，其余方法不在本用例链路。</summary>
    private sealed class InMemoryWorkflowRunStore : IAiWorkflowRunStore
    {
        public List<SysAiWorkflowRun> ExpiredRunning { get; } = [];

        public List<(long RunId, string Status, string? ErrorCode, string? ErrorMessage)> Completions { get; } = [];

        public Task<IReadOnlyList<SysAiWorkflowRun>> ListExpiredRunningAsync(DateTime nowUtc, int limit,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<SysAiWorkflowRun>>(ExpiredRunning);

        public Task<bool> CompleteAsync(long runId, string status, string? errorCode, string? errorMessage,
            int usedNodes, int usedTokens, string? failedNodesJson, DateTime finishedAtUtc,
            CancellationToken ct = default)
        {
            Completions.Add((runId, status, errorCode, errorMessage));
            return Task.FromResult(true);
        }

        public Task<SysAiWorkflowRun?> GetAsync(long runId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<SysAiWorkflowRun?> GetByRunKeyAsync(string runKey, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<SysAiWorkflowRun> CreateAsync(SysAiWorkflowRun run, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> TryStartAsync(long runId, DateTime nowUtc, TimeSpan lease, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> TryResumeAsync(long runId, DateTime nowUtc, TimeSpan lease, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> TryCancelAsync(long runId, DateTime nowUtc, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task RenewLeaseAsync(long runId, DateTime nowUtc, TimeSpan lease, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> SuspendAsync(long runId, string nodeId, long checkpointId, int usedNodes, int usedTokens,
            string? failedNodesJson, DateTime nowUtc, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<SysAiWorkflowRun>> ListBySessionIdAsync(string sessionId, int limit,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<SysAiWorkflowRun>> ListByAgentAsync(long agentId, int limit,
            CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class FixedTimeProvider(DateTimeOffset utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utc;
    }
}
