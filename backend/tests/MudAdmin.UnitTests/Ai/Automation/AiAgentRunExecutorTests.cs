using System.Text.Json;

using NSubstitute;

using Quartz;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.Ai.Automation;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Ai.Automation;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;
using MudAdmin.Domain.AI;

namespace MudAdmin.UnitTests.Ai.Automation;

/// <summary>
/// AI 自动运行触发器测试（docs/PRD/AI智能体自动任务运行时方案.md）：
/// 验证「校验 → 幂等落一行 Pending」的边界——总开关、任务/归属人失效、system 白名单拒绝、
/// 同秒重复归并与补跑后缀递增；本执行器不得执行任何 AI 逻辑。
/// </summary>
public sealed class AiAgentRunExecutorTests
{
    private const long JobId = 42;
    private const string JobKey = "custom-42";
    private const long OwnerUserId = 7;
    private static readonly DateTimeOffset FireTime = new(2026, 12, 16, 9, 30, 0, TimeSpan.Zero);

    /// <summary>总开关关闭：整体静默停摆，不落任何运行记录。</summary>
    [Fact]
    public async Task 总开关关闭应跳过且不落行()
    {
        var harness = Build(enabled: false);
        harness.JobParams = Serialize(new AiAgentRunTaskOptions(7, "巡检"));

        var result = await harness.ExecuteAsync();

        Assert.True(result.IsSkipped);
        Assert.Contains("未启用", result.Message);
        Assert.Empty(harness.Store.Inserts);
    }

    /// <summary>任务定义不存在：不投递（调度侧无行可跑）。</summary>
    [Fact]
    public async Task 任务键不存在应未投递()
    {
        var harness = Build(jobExists: false);
        harness.JobParams = Serialize(new AiAgentRunTaskOptions(7, "巡检"));

        var result = await harness.ExecuteAsync();

        Assert.True(result.IsSuccess);
        Assert.Contains("任务定义不存在", result.Message);
        Assert.Empty(harness.Store.Inserts);
    }

    /// <summary>创建者不存在或已停用：权限可能已被收回，不得无人值守继续执行。</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("1")]
    public async Task 创建者失效应未投递(string? ownerStatus)
    {
        var harness = Build(ownerStatus: ownerStatus);
        harness.JobParams = Serialize(new AiAgentRunTaskOptions(7, "巡检"));

        var result = await harness.ExecuteAsync();

        Assert.True(result.IsSuccess);
        Assert.Contains("创建者已失效", result.Message);
        Assert.Empty(harness.Store.Inserts);
    }

    /// <summary>system 模式声明写工具白名单：直接拒绝落库（而不是静默清空后按只读跑）。</summary>
    [Fact]
    public async Task system模式带写白名单应拒绝投递()
    {
        var harness = Build();
        harness.JobParams = Serialize(new AiAgentRunTaskOptions(7, "巡检",
            RunIdentity: SysAiAgentRun.IdentitySystem, WriteToolWhitelist: ["start_process"]));

        var result = await harness.ExecuteAsync();

        Assert.True(result.IsSuccess);
        Assert.Contains("system 模式不允许声明写工具白名单", result.Message);
        Assert.Empty(harness.Store.Inserts);
    }

    /// <summary>正常触发：落一行 Pending，预算/身份/归属与任务策略一致。</summary>
    [Fact]
    public async Task 正常触发应落待运行行()
    {
        var harness = Build();
        harness.JobParams = Serialize(new AiAgentRunTaskOptions(7, "每日巡检",
            MaxTurns: 8, BudgetTokens: 500, RecipientUserIds: [OwnerUserId]));

        var result = await harness.ExecuteAsync();

        Assert.True(result.IsSuccess);
        var create = Assert.Single(harness.Store.Inserts);
        Assert.Equal($"{JobId}:20261216093000", create.RunKey);
        Assert.Equal(JobId, create.JobId);
        Assert.Equal(OwnerUserId, create.OwnerUserId);
        Assert.Equal(SysAiAgentRun.IdentityCreator, create.RunIdentity);
        Assert.Equal(OwnerUserId, create.ExecutedUserId);
        Assert.Equal(create.RunKey, create.SessionId);
        Assert.Equal(7, create.AgentId);
        Assert.Equal(8, create.MaxTurns);
        Assert.Equal(500, create.BudgetTokens);
    }

    /// <summary>system 模式无写白名单可投递，归因系统身份（executedUserId=0）。</summary>
    [Fact]
    public async Task system模式无写白名单应以系统身份投递()
    {
        var harness = Build();
        harness.JobParams = Serialize(new AiAgentRunTaskOptions(7, "公共巡检",
            RunIdentity: SysAiAgentRun.IdentitySystem));

        var result = await harness.ExecuteAsync();

        Assert.True(result.IsSuccess);
        var create = Assert.Single(harness.Store.Inserts);
        Assert.Equal(SysAiAgentRun.IdentitySystem, create.RunIdentity);
        Assert.Equal(0, create.ExecutedUserId);
    }

    /// <summary>续跑：来源运行存在且属于本任务/归属人时复用其会话标识（多轮累积）。</summary>
    [Fact]
    public async Task 续跑来源合法应复用来源会话()
    {
        var harness = Build();
        harness.Store.ResumeSource = new AiAgentRunSnapshot(9L, "42:20261215093000", JobId, OwnerUserId,
            SysAiAgentRun.IdentityCreator, OwnerUserId, "session-from-source", 7, null,
            SysAiAgentRun.StatusSucceeded, 2, 10, 3, 200, 400, null,
            new DateTime(2026, 12, 15, 9, 30, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 15, 9, 32, 0, DateTimeKind.Utc), null, null, "结论",
            SysAiAgentRun.DeliveryDelivered, new DateTime(2026, 12, 15, 9, 30, 0, DateTimeKind.Utc));
        harness.JobParams = Serialize(new AiAgentRunTaskOptions(7, "巡检", ResumeRunId: 9));

        var result = await harness.ExecuteAsync();

        Assert.True(result.IsSuccess);
        var create = Assert.Single(harness.Store.Inserts);
        Assert.Equal("session-from-source", create.SessionId);
        Assert.NotEqual(create.RunKey, create.SessionId);
    }

    /// <summary>续跑来源不存在 / 跨任务 / 越权：拒绝投递，避免把别人的会话接进本次运行。</summary>
    [Fact]
    public async Task 续跑来源不存在应未投递()
    {
        var harness = Build();
        harness.JobParams = Serialize(new AiAgentRunTaskOptions(7, "巡检", ResumeRunId: 9));

        var result = await harness.ExecuteAsync();

        Assert.True(result.IsSuccess);
        Assert.Contains("续跑来源运行不存在", result.Message);
        Assert.Empty(harness.Store.Inserts);
    }

    /// <summary>续跑来源跨任务或跨归属人：同样按不可见拒绝，防止越权拼接会话。</summary>
    [Fact]
    public async Task 续跑来源跨任务应未投递()
    {
        var harness = Build();
        harness.Store.ResumeSource = new AiAgentRunSnapshot(9L, "43:20261215093000", 43L, OwnerUserId,
            SysAiAgentRun.IdentityCreator, OwnerUserId, "session-from-source", 7, null,
            SysAiAgentRun.StatusSucceeded, 2, 10, 3, 200, 400, null,
            new DateTime(2026, 12, 15, 9, 30, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 15, 9, 32, 0, DateTimeKind.Utc), null, null, "结论",
            SysAiAgentRun.DeliveryDelivered, new DateTime(2026, 12, 15, 9, 30, 0, DateTimeKind.Utc));
        harness.JobParams = Serialize(new AiAgentRunTaskOptions(7, "巡检", ResumeRunId: 9));

        var result = await harness.ExecuteAsync();

        Assert.Contains("续跑来源运行不存在", result.Message);
        Assert.Empty(harness.Store.Inserts);
    }

    /// <summary>同一触发秒重复投递：基础键冲突后依次追加后缀，保证「同一时刻只跑一份」可区分。</summary>
    [Fact]
    public async Task 同秒重复触发应改用后缀键投递()
    {
        var harness = Build();
        harness.Store.InsertResults.Enqueue(true);
        harness.Store.InsertResults.Enqueue(false);
        harness.Store.InsertResults.Enqueue(true);
        harness.JobParams = Serialize(new AiAgentRunTaskOptions(7, "巡检"));

        await harness.ExecuteAsync();
        var firstKey = Assert.Single(harness.Store.Inserts).RunKey;
        await harness.ExecuteAsync();

        Assert.Equal(3, harness.Store.Inserts.Count);
        Assert.Equal($"{JobId}:20261216093000", firstKey);
        Assert.EndsWith("-m1", harness.Store.Inserts[^1].RunKey);
    }

    /// <summary>同秒冲突次数超过上限：不再投递，返回可读的归并消息。</summary>
    [Fact]
    public async Task 冲突超过上限应未投递()
    {
        var harness = Build();
        // 基础键 + 9 个补跑后缀共 10 次尝试；再冲突即按投递失败处理
        for (var i = 0; i < 10; i++)
        {
            harness.Store.InsertResults.Enqueue(false);
        }
        harness.JobParams = Serialize(new AiAgentRunTaskOptions(7, "巡检"));

        var result = await harness.ExecuteAsync();

        Assert.Contains("已存在", result.Message);
        Assert.Equal(10, harness.Store.Inserts.Count);
    }

    /// <summary>同秒多次补跑：基础键与 -m1 已存在时依次递增到 -m2，直至上限内成功。</summary>
    [Fact]
    public async Task 补跑冲突应递增后缀投递()
    {
        var harness = Build();
        harness.Store.InsertResults.Enqueue(false);
        harness.Store.InsertResults.Enqueue(false);
        harness.Store.InsertResults.Enqueue(true);
        harness.JobParams = Serialize(new AiAgentRunTaskOptions(7, "巡检"));

        var result = await harness.ExecuteAsync();

        Assert.Equal(3, harness.Store.Inserts.Count);
        Assert.Contains(harness.Store.Inserts, c => c.RunKey.EndsWith("-m2", StringComparison.Ordinal));
        Assert.Contains("-m2", result.Message);
    }

    /// <summary>任务参数无法解析：不投递。</summary>
    [Fact]
    public async Task 参数非法应未投递()
    {
        var harness = Build();
        harness.JobParams = "{ not json";

        var result = await harness.ExecuteAsync();

        Assert.True(result.IsSuccess);
        Assert.Contains("无法解析", result.Message);
        Assert.Empty(harness.Store.Inserts);
    }

    private static string Serialize(AiAgentRunTaskOptions options)
        => JsonSerializer.Serialize(options, JsonDefaults.Storage);

    private static TriggerHarness Build(
        bool enabled = true,
        bool jobExists = true,
        string? ownerStatus = "0")
    {
        var store = new RecordingRunStore();
        var harness = new TriggerHarness(store);
        var jobRepository = Substitute.For<ISysJobRepository>();
        jobRepository.GetByKeyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => jobExists
                ? new SysJob
                {
                    JobId = JobId,
                    JobName = "每日巡检",
                    CreateBy = OwnerUserId,
                    JobParams = harness.JobParams
                }
                : null);

        var userRepository = Substitute.For<ISysUserRepository>();
        userRepository.GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(ownerStatus is null ? null : new SysUser { UserId = OwnerUserId, Status = ownerStatus });

        harness.Executor = new AiAgentRunExecutor(
            NullLogger<AiAgentRunExecutor>.Instance,
            harness.Retry,
            Substitute.For<IJobLogWriter>(),
            store,
            jobRepository,
            userRepository,
            new FixedClock(FireTime),
            Options.Create(new AiOptions
            {
                Automation = new AiAutomationOptions
                {
                    Enabled = enabled,
                    MaxTurnsDefault = 10
                }
            }));
        return harness;
    }

    private sealed class TriggerHarness(RecordingRunStore store)
    {
        public RecordingRunStore Store { get; } = store;

        public RecordingRetryPolicy Retry { get; } = new();

        public AiAgentRunExecutor Executor { get; set; } = null!;

        /// <summary>自定义任务的 job_params（构建后赋值，仓储在读取时才取值）</summary>
        public string? JobParams { get; set; }

        public async Task<JobExecutionResult> ExecuteAsync(CancellationToken ct = default)
        {
            var context = Substitute.For<IJobExecutionContext>();
            context.JobDetail.Returns(JobBuilder.Create<NoopJob>().WithIdentity(JobKey, "mudadmin").Build());
            context.FireInstanceId.Returns("fire-1");
            context.FireTimeUtc.Returns(FireTime);
            context.MergedJobDataMap.Returns(new JobDataMap { [MudAdminJob.RetryIntervalKey] = "0" });
            await Executor.Execute(context, ct);
            return Retry.Last;
        }
    }

    private sealed class NoopJob : IJob
    {
        public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
            => ValueTask.CompletedTask;
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class RecordingRetryPolicy : IJobRetryPolicy
    {
        public JobExecutionResult Last { get; private set; } = JobExecutionResult.Success();

        public Task<JobExecutionResult> ExecuteAsync(
            Func<CancellationToken, Task<JobExecutionResult>> action, int maxRetries, TimeSpan interval,
            CancellationToken ct)
        {
            Last = action(ct).GetAwaiter().GetResult();
            return Task.FromResult(Last);
        }
    }

    private sealed class RecordingRunStore : IAiAgentRunStore
    {
        public List<AiAgentRunCreate> Inserts { get; } = [];

        public Queue<bool> InsertResults { get; } = new();

        /// <summary>续跑来源运行（FindByIdAsync 返回值）</summary>
        public AiAgentRunSnapshot? ResumeSource { get; set; }

        public Task<AiAgentRunSnapshot?> FindByIdAsync(long id, CancellationToken ct = default)
            => Task.FromResult(ResumeSource);

        public Task<AiAgentRunSnapshot?> FindByRunKeyAsync(string runKey, CancellationToken ct = default)
            => throw new NotSupportedException();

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
            => throw new NotSupportedException();

        public Task<bool> CancelAsync(long id, DateTime nowUtc, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> DeleteAsync(long id, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<PageResult<AiAgentRunListItem>> ListAsync(AiAgentRunListFilter filter,
            CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
