using NSubstitute;

using Quartz;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Platform.Scheduling.Execution;
using MudAdmin.Platform.Scheduling.Jobs;
using MudAdmin.Platform.Scheduling.Persistence;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Ai.Automation;

/// <summary>
/// 自动运行记录保留期清理（P3）：仅删终态超期行；≤0 不清理；分批循环直到清空。
/// </summary>
public sealed class AiAgentRunCleanJobTests
{
    [Fact]
    public async Task 保留期非正应跳过()
    {
        var store = Substitute.For<IAiAgentRunStore>();

        await CreateJob(store, retentionDays: 0).Execute(CreateContext());

        // 保留期 ≤0：完全不触碰存储，避免误删全部运行记录
        await store.DidNotReceiveWithAnyArgs().PurgeExpiredTerminalAsync(default, default, default);
    }

    /// <summary>单批清完即停；仍有剩余时循环继续，避免一次拉全表。</summary>
    [Fact]
    public async Task 分批循环直到清空()
    {
        var store = Substitute.For<IAiAgentRunStore>();
        store.PurgeExpiredTerminalAsync(Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(400, 400, 0);

        var job = CreateJob(store, retentionDays: 90);
        await job.Execute(CreateContext());

        await store.Received(3).PurgeExpiredTerminalAsync(
            Arg.Is<DateTime>(cutoff => cutoff == new DateTime(2026, 12, 16, 1, 2, 3, DateTimeKind.Utc).AddDays(-90)),
            400, Arg.Any<CancellationToken>());
    }

    /// <summary>首批即空：只调用一次，不做无谓循环。</summary>
    [Fact]
    public async Task 无到期数据时只调用一次()
    {
        var store = Substitute.For<IAiAgentRunStore>();
        store.PurgeExpiredTerminalAsync(Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(0);

        await CreateJob(store, retentionDays: 30).Execute(CreateContext());

        await store.Received(1).PurgeExpiredTerminalAsync(Arg.Any<DateTime>(), 400, Arg.Any<CancellationToken>());
    }

    private static AiAgentRunCleanJob CreateJob(IAiAgentRunStore store, int retentionDays) => new(
        NullLogger<AiAgentRunCleanJob>.Instance,
        new ExponentialBackoffJobRetryPolicy(),
        Substitute.For<IJobLogWriter>(),
        store,
        Options.Create(new RetentionOptions { AiAgentRunDays = retentionDays }),
        new FixedClock());

    private static IJobExecutionContext CreateContext()
    {
        var context = Substitute.For<IJobExecutionContext>();
        context.JobDetail.Returns(JobBuilder.Create<AiAgentRunCleanJob>()
            .WithIdentity("aiAgentRunClean", "mudadmin").Build());
        context.MergedJobDataMap.Returns([]);
        return context;
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() =>
            new(2026, 12, 16, 1, 2, 3, TimeSpan.Zero);
    }
}
