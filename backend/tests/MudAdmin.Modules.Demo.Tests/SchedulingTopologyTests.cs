using System.Collections.Concurrent;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Modules.Demo;
using MudAdmin.Modules.Demo.Jobs;
using MudAdmin.Platform.Scheduling.Broadcast;
using MudAdmin.Platform.Scheduling.Composition;
using MudAdmin.Platform.Scheduling.Execution;
using MudAdmin.Platform.Scheduling.Hosting;
using MudAdmin.Platform.Scheduling.Instances;
using MudAdmin.Platform.Scheduling.Jobs;
using MudAdmin.Platform.Scheduling.Management;
using MudAdmin.Platform.Scheduling.Persistence;
using MudAdmin.SharedKernel.Options;

using Quartz;

namespace MudAdmin.Modules.Demo.Tests;

/// <summary>
/// 双宿主调度拓扑回归（docs/需求说明-01-系统基础设施.md）：
/// 管理端不启动调度器、不写共享 AdoJobStore 拓扑；执行端重启幂等（触发器不重复/暂停态不丢）；
/// 配置变更与删除能收敛；管理端手动触发的 MT_ 触发器由执行端补跑且只执行一次。
/// SQLite AdoJobStore 真库，离线可跑。
/// </summary>
public class SchedulingTopologyTests
{
    private static readonly (string Name, string Type, string? Cron)[] DefaultJobs =
    [
        ("demo-a", "testJobExecutor", "0 0 3 * * ?")
    ];

    /// <summary>
    /// 管理端 + 镜像调度器（JobWorker=mudadmin / AiWorker=mudadmin-ai）：
    /// 两个调度器都必须停留在 Created（管理端不消费触发器），且镜像表集由启动自愈建好。
    /// 回归点：QuartzHostedService 一次性创建全部调度器，镜像注册 IHostedService 会晚于它执行。
    /// </summary>
    [Fact]
    public async Task 管理端与镜像调度器都不启动且镜像表集自愈()
    {
        var dbPath = CreateDatabaseEmpty();
        try
        {
            var builder = Host.CreateApplicationBuilder();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Scheduling:InstanceId"] = "test-api",
                ["Scheduling:UseAdoStore"] = "true",
                ["Scheduling:AdoProvider"] = "sqlite",
                ["Scheduling:ConnectionString"] = $"Data Source={dbPath}",
                ["Scheduling:EnableClustering"] = "false",
                ["Scheduling:ManageOnly"] = "true"
            });
            builder.Services.AddMudAdminScheduling(builder.Configuration,
                typeof(DemoJobsModule).Assembly, typeof(SchedulingExtensions).Assembly);
            builder.Services.AddMudAdminSchedulingMirror(builder.Configuration, "mudadmin-ai", "QRTZ_AI_");
            builder.Logging.ClearProviders();

            using var host = builder.Build();
            await host.StartAsync();

            var factory = host.Services.GetRequiredService<ISchedulerFactory>();
            var main = await factory.LookupScheduler("mudadmin")
                       ?? throw new InvalidOperationException("主调度器未创建");
            var mirror = await factory.LookupScheduler("mudadmin-ai")
                         ?? throw new InvalidOperationException("镜像调度器未创建");
            Assert.Equal(SchedulerStatus.Created, await main.GetStatus());
            Assert.Equal(SchedulerStatus.Created, await mirror.GetStatus());

            // 镜像调度器初始化即校验 QRTZ_AI_* 表结构：能取到状态说明启动期自愈已按前缀建表
            Assert.Empty(await mirror.GetJobKeys(GroupMatcher<JobKey>.AnyGroup()));

            await host.StopAsync();
        }
        finally
        {
            DeleteDatabase(dbPath);
        }
    }

    [Fact]
    public async Task 管理端不启动调度器且不改写执行端拓扑()
    {
        var dbPath = CreateDatabase();
        var writer = new RecordingJobLogWriter();
        try
        {
            // 执行端先注册：JobDetail + 唯一触发器
            using (var worker = BuildHost(dbPath, manageOnly: false, DefaultJobs, writer))
            {
                await worker.StartAsync();
                var scheduler = await GetSchedulerAsync(worker);
                await WaitForRunningAsync(scheduler);
                Assert.Single(await scheduler.GetTriggersOfJob(new JobKey("testJobExecutor", "mudadmin")));
                await worker.StopAsync();
            }

            // 管理端：调度器保持 Created，且不新增/删除触发器
            using (var api = BuildHost(dbPath, manageOnly: true, DefaultJobs, writer))
            {
                await api.StartAsync();
                var scheduler = await GetSchedulerAsync(api);
                Assert.Equal(SchedulerStatus.Created, await scheduler.GetStatus());
                Assert.Single(await scheduler.GetTriggersOfJob(new JobKey("testJobExecutor", "mudadmin")));

                // 管理端写入手动触发（未启动的调度器只入库，不执行）
                var jobScheduler = api.Services.GetRequiredService<IJobScheduler>();
                await jobScheduler.TriggerAsync("testJobExecutor", "api-queued");
                Assert.Empty(writer.Entries);
                await api.StopAsync();
            }

            // 执行端重启后补跑管理端排队的触发器（MT_ 不属于调度计划，不得被对账清理）
            using (var worker = BuildHost(dbPath, manageOnly: false, DefaultJobs, writer))
            {
                await worker.StartAsync();
                var entry = await WaitForEntryAsync(writer, "api-queued");
                Assert.Equal("0", entry.Status);
                Assert.Single(writer.Entries, item => item.JobParams == "api-queued");

                // 手动触发只代表一次执行，不能被投影成"固定间隔 0s"的调度计划
                var item = (await worker.Services.GetRequiredService<IJobScheduler>().GetJobsAsync())
                    .Single(job => job.Name == "testJobExecutor");
                Assert.Equal("cron", item.TriggerType);
                Assert.Equal("0 0 3 * * ?", item.Cron);
                await worker.StopAsync();
            }
        }
        finally
        {
            DeleteDatabase(dbPath);
        }
    }

    [Fact]
    public async Task 重启三次触发器不重复且暂停态保留()
    {
        var dbPath = CreateDatabase();
        var writer = new RecordingJobLogWriter();
        try
        {
            for (var round = 1; round <= 3; round++)
            {
                using var host = BuildHost(dbPath, manageOnly: false, DefaultJobs, writer);
                await host.StartAsync();
                var scheduler = await GetSchedulerAsync(host);
                var jobKey = new JobKey("testJobExecutor", "mudadmin");
                var triggers = await scheduler.GetTriggersOfJob(jobKey);
                Assert.Single(triggers);

                if (round == 1)
                {
                    await scheduler.PauseJob(jobKey);
                }

                Assert.Equal(TriggerState.Paused, await scheduler.GetTriggerState(triggers[0].Key));
                await host.StopAsync();
            }
        }
        finally
        {
            DeleteDatabase(dbPath);
        }
    }

    [Fact]
    public async Task 计划未变重启不重排触发器()
    {
        var dbPath = CreateDatabase();
        var writer = new RecordingJobLogWriter();
        try
        {
            DateTimeOffset? firstNextFireTime;
            using (var host = BuildHost(dbPath, manageOnly: false, DefaultJobs, writer))
            {
                await host.StartAsync();
                var triggers = await (await GetSchedulerAsync(host))
                    .GetTriggersOfJob(new JobKey("testJobExecutor", "mudadmin"));
                firstNextFireTime = Assert.Single(triggers).NextFireTimeUtc;
                Assert.NotNull(firstNextFireTime);
                await host.StopAsync();
            }

            using (var host = BuildHost(dbPath, manageOnly: false, DefaultJobs, writer))
            {
                await host.StartAsync();
                var triggers = await (await GetSchedulerAsync(host))
                    .GetTriggersOfJob(new JobKey("testJobExecutor", "mudadmin"));
                // 计划等价：不 Replace，持久化的 NextFireTime 原样保留（否则每次重启都会顺延）
                Assert.Equal(firstNextFireTime, Assert.Single(triggers).NextFireTimeUtc);
                await host.StopAsync();
            }
        }
        finally
        {
            DeleteDatabase(dbPath);
        }
    }

    [Fact]
    public async Task 计划变更替换触发器并清理已删除配置()
    {
        var dbPath = CreateDatabase();
        var writer = new RecordingJobLogWriter();
        try
        {
            using (var host = BuildHost(dbPath, manageOnly: false,
                             [("demo-a", "testJobExecutor", "0 0 3 * * ?"), ("demo-b", "testBroadcastJob", "0 15 4 * * ?")],
                             writer))
            {
                await host.StartAsync();
                Assert.Single(await (await GetSchedulerAsync(host))
                    .GetTriggersOfJob(new JobKey("testBroadcastJob", "mudadmin")));
                await host.StopAsync();
            }

            using (var host = BuildHost(dbPath, manageOnly: false,
                             [("demo-a", "testJobExecutor", "0 30 5 * * ?")], writer))
            {
                await host.StartAsync();
                var scheduler = await GetSchedulerAsync(host);

                var triggers = await scheduler.GetTriggersOfJob(new JobKey("testJobExecutor", "mudadmin"));
                Assert.Single(triggers);
                var cron = Assert.IsAssignableFrom<ICronTrigger>(triggers[0]);
                Assert.Equal("0 30 5 * * ?", cron.CronExpressionString);

                // 删除的配置项：触发器清理，JobDetail 仍保留供手动触发
                Assert.Empty(await scheduler.GetTriggersOfJob(new JobKey("testBroadcastJob", "mudadmin")));
                Assert.NotNull(await scheduler.GetJobDetail(new JobKey("testBroadcastJob", "mudadmin")));
                await host.StopAsync();
            }
        }
        finally
        {
            DeleteDatabase(dbPath);
        }
    }

    private static IHost BuildHost(string dbPath, bool manageOnly,
        (string Name, string Type, string? Cron)[] jobs, IJobLogWriter writer)
    {
        var builder = Host.CreateApplicationBuilder();
        var settings = new Dictionary<string, string?>
        {
            ["Scheduling:InstanceId"] = manageOnly ? "test-api" : "test-worker",
            ["Scheduling:UseAdoStore"] = "true",
            ["Scheduling:AdoProvider"] = "sqlite",
            ["Scheduling:ConnectionString"] = $"Data Source={dbPath}",
            ["Scheduling:EnableClustering"] = "false",
            ["Scheduling:ManageOnly"] = manageOnly ? "true" : "false"
        };
        for (var index = 0; index < jobs.Length; index++)
        {
            var (name, type, cron) = jobs[index];
            settings[$"Scheduling:Jobs:{index}:Name"] = name;
            settings[$"Scheduling:Jobs:{index}:Type"] = type;
            settings[$"Scheduling:Jobs:{index}:Group"] = "mudadmin";
            if (cron is not null)
            {
                settings[$"Scheduling:Jobs:{index}:Cron"] = cron;
            }
        }

        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddMudAdminScheduling(builder.Configuration,
            typeof(DemoJobsModule).Assembly, typeof(SchedulingExtensions).Assembly);
        // 执行端任务落库由 IJobLogWriter 承担：测试用记录器替代数据库写入并观察真实执行
        builder.Services.AddSingleton(writer);
        builder.Logging.ClearProviders();
        return builder.Build();
    }

    private static async Task<IScheduler> GetSchedulerAsync(IHost host)
        => await host.Services.GetRequiredService<ISchedulerFactory>().GetScheduler();

    /// <summary>QuartzHostedService 默认等应用启动完成后再启动调度器，状态迁移是异步的</summary>
    private static async Task WaitForRunningAsync(IScheduler scheduler)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            if (await scheduler.GetStatus() == SchedulerStatus.Running)
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail($"等待调度器进入 Running 超时，当前状态 {await scheduler.GetStatus()}");
    }

    private static async Task<JobLogEntry> WaitForEntryAsync(RecordingJobLogWriter writer, string jobParams)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            var entry = writer.Entries.FirstOrDefault(item => item.JobParams == jobParams);
            if (entry is not null)
            {
                return entry;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException($"等待执行器消费手动触发 {jobParams} 超时");
    }

    private static string CreateDatabaseEmpty()
    {
        var path = Path.Combine(Path.GetTempPath(), $"mudadmin-quartz-mirror-{Guid.NewGuid():N}.db");
        using var connection = new SqliteConnection($"Data Source={path}");
        connection.Open();
        return path;
    }

    private static string CreateDatabase()
    {
        var path = Path.Combine(Path.GetTempPath(), $"mudadmin-quartz-topology-{Guid.NewGuid():N}.db");
        var script = Path.Combine(AppContext.BaseDirectory, "quartz", "QRTZ_sqlite.sql");
        var sql = File.ReadAllText(script);
        using var connection = new SqliteConnection($"Data Source={path}");
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
        return path;
    }

    private static void DeleteDatabase(string path)
    {
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var file = path + suffix;
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
    }

    private sealed class RecordingJobLogWriter : IJobLogWriter
    {
        public ConcurrentQueue<JobLogEntry> Entries { get; } = new();

        public Task WriteAsync(JobLogEntry entry, CancellationToken ct = default)
        {
            Entries.Enqueue(entry);
            return Task.CompletedTask;
        }
    }
}
