using System.Globalization;

using Microsoft.Data.Sqlite;

using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Composition;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.AI.Automation;
using MudAdmin.Application.AI.Ports;
using MudAdmin.Application.Monitor;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Constants;

using NSubstitute;

using Xunit.Abstractions;

namespace MudAdmin.IntegrationTests.AI;

/// <summary>
/// AI 自动任务定义读模型（Sqlite 临时库）：任务归属过滤、智能体名称/可用性回填、
/// 最近一次运行摘要取值、运行态合并（syncState/nextFireTime）与接收人检索最小暴露。
/// </summary>
[Trait("Category", "Component")]
public sealed class AiAutoTaskQuerySqliteTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _output;
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"mudadmin_auto_task_{Guid.NewGuid():N}.db");
    private ServiceProvider? _provider;
    private IFreeSql _fsql = null!;

    private static readonly long JobA = 5001;
    private static readonly long JobB = 5002;

    public AiAutoTaskQuerySqliteTests(ITestOutputHelper output) => _output = output;

    public Task InitializeAsync()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FreeSql:Provider"] = "sqlite",
                ["FreeSql:ConnectionString"] = $"Data Source={_dbPath}",
                ["Encryption:Enabled"] = "false"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddMudAdminInfrastructure(configuration);

        _provider = services.BuildServiceProvider();
        _fsql = _provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        _fsql.CodeFirst.SyncStructure<SysJob>();
        _fsql.CodeFirst.SyncStructure<SysAiAgent>();
        _fsql.CodeFirst.SyncStructure<SysAiAgentRun>();
        _fsql.CodeFirst.SyncStructure<SysUser>();
        Seed();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }

        SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException ex)
        {
            _output.WriteLine($"临时库文件未能删除：{ex.Message}");
        }
    }

    [Fact]
    public async Task 列表按归属过滤并汇总最近运行与运行态()
    {
        var handler = Handler(Owner(7), admin: false);

        var rows = await handler.Handle(new GetAiAutoTaskListQuery(), CancellationToken.None);

        var row = Assert.Single(rows);
        Assert.Equal(Text(JobA), row.JobId);
        Assert.Equal("每日告警日报", row.JobName);
        Assert.Equal("巡检助手", row.AgentName);
        Assert.True(row.AgentAvailable);
        Assert.Equal("汇总昨日新增告警并生成日报", row.TaskPrompt);
        Assert.Equal("creator", row.RunIdentity);
        Assert.Equal(12, row.MaxTurns);
        Assert.Equal("0 0 9 * * ?", row.CronExpression);
        Assert.Equal("daily", row.Schedule.Kind);
        Assert.Equal("09:00", row.Schedule.Time);
        Assert.Equal(CustomJobSyncStates.Synced, row.SyncState);
        Assert.Equal("NORMAL", row.TriggerState);
        Assert.NotNull(row.NextFireTime);
        Assert.Equal(Text(7), row.OwnerUserId);
        Assert.Equal("Succeeded", row.LastRun?.Status);
        Assert.Equal("最新日报已生成", row.LastRun?.ResultSummary);
        Assert.Equal("Delivered", row.LastRun?.DeliveryStatus);
        Assert.Equal(Text(7002), row.LastRun?.Id);

        // 超管可见全部任务；智能体已删除的任务名称回退为空且标记不可用
        var adminRows = await Handler(Owner(1), admin: true)
            .Handle(new GetAiAutoTaskListQuery(), CancellationToken.None);
        Assert.Equal(2, adminRows.Count);
        var other = Assert.Single(adminRows, item => item.JobId == Text(JobB));
        Assert.Null(other.AgentName);
        Assert.False(other.AgentAvailable);
        Assert.Equal("他人结果", other.LastRun?.ResultSummary);
        Assert.Equal("manual", other.Schedule.Kind);
        Assert.Equal("manual", other.TriggerType);
    }

    [Fact]
    public async Task 接收人检索仅返回启用用户且硬限二十条()
    {
        var handler = new SearchAiAutoTaskRecipientsQueryHandler(_fsql);

        var all = await handler.Handle(new SearchAiAutoTaskRecipientsQuery(null), CancellationToken.None);
        Assert.Equal(20, all.Count);
        Assert.DoesNotContain(all, item => item.UserId == "999");

        var filtered = await handler.Handle(new SearchAiAutoTaskRecipientsQuery("张三"), CancellationToken.None);
        var one = Assert.Single(filtered);
        Assert.Equal("7", one.UserId);
        Assert.Equal("张三", one.NickName);
        Assert.Equal("zhangsan", one.UserName);
    }

    private GetAiAutoTaskListQueryHandler Handler(ICurrentUser currentUser, bool admin)
    {
        var runtime = new List<JobScheduleItem>
        {
            new(
                Name: $"custom-{JobA}",
                Group: SchedulingConstants.CustomGroup,
                ExecutorName: AiAgentRunTaskOptions.ExecutorName,
                Description: null,
                TriggerType: CustomJobTriggerTypes.Cron,
                Cron: "0 0 9 * * ?",
                IntervalSeconds: null,
                NextFireTimeUtc: new DateTimeOffset(2026, 12, 31, 1, 0, 0, TimeSpan.Zero),
                Paused: false,
                TriggerState: "NORMAL")
        };
        var scheduler = Substitute.For<IJobScheduler>();
        scheduler.Manageable.Returns(true);
        scheduler.GetJobsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<JobScheduleItem>>(runtime));

        var registry = Substitute.For<IJobExecutorRegistry>();
        registry.All.Returns(new Dictionary<string, JobExecutorDescriptor>(StringComparer.Ordinal)
        {
            [AiAgentRunTaskOptions.ExecutorName] = new(
                AiAgentRunTaskOptions.ExecutorName, typeof(object), SchedulingConstants.DefaultGroup, null)
            {
                CustomSchedulable = true
            }
        });

        var reader = Substitute.For<IAiAgentRuntimeReader>();
        reader.ListPublishedByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), AiAgentDomains.Admin,
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiPublishedAgent>>(
                [PublishedAgent(11, "巡检助手")]));

        var user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(admin ? 1 : 7);
        user.IsAdmin.Returns(admin);

        return new GetAiAutoTaskListQueryHandler(new SysJobRepository(_fsql), scheduler, registry, reader, _fsql,
            user);
    }

    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static ICurrentUser Owner(long userId)
    {
        var user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(userId);
        user.IsAdmin.Returns(false);
        return user;
    }

    private static AiPublishedAgent PublishedAgent(long agentId, string name) => new(
        agentId, agentId + 1, $"agent-{agentId}", name, "负责汇总", 1, "hash",
        new AiAgentSnapshot("single", "chat-main",
            new AiAgentPromptSnapshot("system.assistant", 1, "正文"),
            new AiAgentModelParameters(), new AiAgentKnowledgeConfig(),
            new AiAgentSkillsConfig(), new AiAgentOrchestrationConfig(), new AiAgentBasicConfig()),
        []);

    private static string TaskParams(long agentId, string prompt, int? maxTurns = null) =>
        new AiAgentRunTaskOptions(AgentId: agentId, TaskPrompt: prompt, MaxTurns: maxTurns).ToJobParamsJson();

    private void Seed()
    {
        _fsql.Insert(new SysAiAgent
        {
            Id = 11,
            AgentKey = "agent-11",
            Name = "巡检助手",
            Status = SystemConstants.Normal,
            VisibleDomains = AiAgentDomains.Admin,
            IsBuiltIn = false,
            Version = 1
        }).ExecuteAffrows();

        var jobA = SysJob.Create(JobA, "每日告警日报", AiAgentRunTaskOptions.ExecutorName,
            CustomJobTriggerTypes.Cron, "0 0 9 * * ?", null,
            TaskParams(11, "汇总昨日新增告警并生成日报", 12), null, null,
            "每天汇总告警", false);
        jobA.CreateBy = 7;
        jobA.CreateTime = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        _fsql.Insert(jobA).ExecuteAffrows();

        var jobB = SysJob.Create(JobB, "他人任务", AiAgentRunTaskOptions.ExecutorName,
            CustomJobTriggerTypes.Manual, null, null, TaskParams(404, "汇总周报"), null, null, null, true);
        jobB.CreateBy = 8;
        jobB.CreateTime = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc);
        _fsql.Insert(jobB).ExecuteAffrows();

        _fsql.Insert(Run(7001, JobA, "旧日报", new DateTime(2026, 12, 29, 1, 0, 0, DateTimeKind.Utc))).ExecuteAffrows();
        _fsql.Insert(Run(7002, JobA, "最新日报已生成", new DateTime(2026, 12, 30, 1, 0, 0, DateTimeKind.Utc)))
            .ExecuteAffrows();
        _fsql.Insert(Run(7003, JobB, "他人结果", new DateTime(2026, 12, 30, 2, 0, 0, DateTimeKind.Utc)))
            .ExecuteAffrows();

        _fsql.Insert(new SysUser { UserId = 7, UserName = "zhangsan", NickName = "张三", Status = SystemConstants.Normal })
            .ExecuteAffrows();
        _fsql.Insert(new SysUser { UserId = 999, UserName = "disabled", NickName = "张三停用", Status = SystemConstants.Disable })
            .ExecuteAffrows();
        for (var i = 1; i <= 25; i++)
        {
            _fsql.Insert(new SysUser
            {
                UserId = 1000 + i,
                UserName = $"user{i:D2}",
                NickName = $"用户{i:D2}",
                Status = SystemConstants.Normal
            }).ExecuteAffrows();
        }
    }

    private static SysAiAgentRun Run(long id, long jobId, string summary, DateTime createTime) => new()
    {
        Id = id,
        RunKey = $"{jobId}:{createTime:yyyyMMddHHmmss}",
        JobId = jobId,
        OwnerUserId = 7,
        RunIdentity = SysAiAgentRun.IdentityCreator,
        ExecutedUserId = 7,
        SessionId = $"session-{id}",
        Status = SysAiAgentRun.StatusSucceeded,
        DeliveryStatus = SysAiAgentRun.DeliveryDelivered,
        ResultSummary = summary,
        FinishedAt = createTime.AddMinutes(1),
        CreateTime = createTime
    };
}
