using System.Globalization;

using MudAdmin.Platform.Scheduling.Broadcast;
using MudAdmin.Platform.Scheduling.Composition;
using MudAdmin.Platform.Scheduling.Execution;
using MudAdmin.Platform.Scheduling.Hosting;
using MudAdmin.Platform.Scheduling.Instances;
using MudAdmin.Platform.Scheduling.Jobs;
using MudAdmin.Platform.Scheduling.Management;
using MudAdmin.Platform.Scheduling.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Modules.Demo;
using MudAdmin.Modules.Demo.Jobs;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.Demo.Tests;

/// <summary>
/// 调度 Sqlite AdoJobStore 冒烟（docs/需求说明-01-系统基础设施.md 第五方言）：真实 SQLite 文件中执行
/// db/quartz/QRTZ_sqlite.sql 官方建表脚本，再以 Scheduling:AdoProvider=sqlite 启动 Quartz，
/// 验证 UseSqlite 方言分支与脚本结构匹配、执行器真实持久化（非 RAMJobStore）。
/// 不依赖 Docker —— SQLite 即真实数据库，离线可跑。
/// </summary>
public class SchedulingSqliteStoreTests
{
    [Fact]
    public async Task 调度_sqliteAdoStore启动且执行器真实落库()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin-quartz-{Guid.NewGuid():N}.db");
        try
        {
            ExecuteQuartzSchema(dbPath);

            var builder = Host.CreateApplicationBuilder();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Scheduling:InstanceId"] = "test-sqlite",
                ["Scheduling:UseAdoStore"] = "true",
                ["Scheduling:AdoProvider"] = "sqlite",
                ["Scheduling:ConnectionString"] = $"Data Source={dbPath}",
                // SQLite 全局写锁 + 强制 serializable：仅单实例冒烟，不启用集群
                ["Scheduling:EnableClustering"] = "false",
                ["Scheduling:ManageOnly"] = "false"
            });
            builder.Services.AddMudAdminScheduling(builder.Configuration,
            typeof(DemoJobsModule).Assembly, typeof(SchedulingExtensions).Assembly);
            builder.Logging.ClearProviders();

            using var host = builder.Build();
            await host.StartAsync();

            var jobScheduler = host.Services.GetRequiredService<IJobScheduler>();
            var registry = host.Services.GetRequiredService<IJobExecutorRegistry>();
            // Demo 模块 10 个 + 核心 JobLogCleanJob/OperLogCleanJob/AiChatSessionCleanJob/AiAgentMemoryCleanJob/LoginInfoCleanJob 共 15 个执行器
            Assert.Equal(15, registry.All.Count);

            // 引导服务把执行器注册为 durable job，经 AdoJobStore 持久化
            var jobs = await jobScheduler.GetJobsAsync();
            Assert.Equal(15, jobs.Count);
            Assert.Contains(jobs, j => j.Name == "testJobExecutor");

            // 手动触发一条，验证存储层读写链路
            await jobScheduler.TriggerAsync("testJobExecutor", "sqlite-smoke");

            // 关键断言：QRTZ_JOB_DETAILS 真实有行，证明走的是 Sqlite AdoJobStore 而非内存
            using (var verify = new SqliteConnection($"Data Source={dbPath}"))
            {
                verify.Open();
                using var cmd = verify.CreateCommand();
                cmd.CommandText = "SELECT COUNT(*) FROM QRTZ_JOB_DETAILS";
                var persisted = Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
                Assert.True(persisted >= 9, $"QRTZ_JOB_DETAILS 应持久化全部执行器，实际 {persisted} 行");
            }

            await host.StopAsync();
        }
        finally
        {
            // Microsoft.Data.Sqlite 连接池在 StopAsync 后仍持有文件句柄，先清池再删临时库
            SqliteConnection.ClearAllPools();
            foreach (var suffix in new[] { "", "-wal", "-shm" })
            {
                var file = dbPath + suffix;
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }
        }
    }

    /// <summary>新库未预建表时，启动自愈应按嵌入脚本补建 QRTZ 表（连通业务库连接串回落）</summary>
    [Fact]
    public async Task 启动自愈应在空库补建QRTZ表()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin-quartz-heal-{Guid.NewGuid():N}.db");
        try
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["FreeSql:Provider"] = "sqlite",
                    ["FreeSql:ConnectionString"] = $"Data Source={dbPath}"
                })
                .Build();
            var options = Microsoft.Extensions.Options.Options.Create(new SchedulingOptions
            {
                UseAdoStore = true,
                AdoProvider = "sqlite"
            });

            var initializer = new QuartzSchemaInitializer(
                options, configuration, Microsoft.Extensions.Logging.Abstractions.NullLogger<QuartzSchemaInitializer>.Instance);
            await initializer.StartAsync(CancellationToken.None);

            using var verify = new SqliteConnection($"Data Source={dbPath}");
            verify.Open();
            using var cmd = verify.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM QRTZ_JOB_DETAILS";
            Assert.Equal(0, Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var suffix in new[] { "", "-wal", "-shm" })
            {
                var file = dbPath + suffix;
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }
        }
    }

    /// <summary>对新库文件原样执行官方 QRTZ_sqlite.sql（含 DROP 区段与级联删除触发器）</summary>
    private static void ExecuteQuartzSchema(string dbPath)
    {
        var script = Path.Combine(AppContext.BaseDirectory, "quartz", "QRTZ_sqlite.sql");
        Assert.True(File.Exists(script), $"建表脚本未拷入输出目录：{script}");
        var sql = File.ReadAllText(script);

        using var connection = new SqliteConnection($"Data Source={dbPath}");
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}