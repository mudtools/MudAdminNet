using FreeSql;

using MudAdmin.Application.Monitor;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.ReadModels.Monitor;

using Xunit.Abstractions;

namespace MudAdmin.IntegrationTests.Ai;

/// <summary>
/// 单任务失败诊断读模型（AI 工具 A4，Sqlite 临时库）：
/// 窗口内执行/成功/失败计数、失败时间线、异常聚类（按归一化首行）与 misfire 计数/规则命中。
/// 聚合 SQL 必须保持方言可移植：条件聚合 + COALESCE，不依赖窗口函数或 LIMIT。
/// </summary>
[Trait("Category", "Component")]
public sealed class JobDiagnosisSqliteTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_diagnosis_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly GetJobDiagnosisQueryHandler _handler;

    public JobDiagnosisSqliteTests(ITestOutputHelper output)
    {
        _output = output;
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure<SysJobLog>();
        var unitOfWork = new UnitOfWorkManager(_fsql);
        _handler = new GetJobDiagnosisQueryHandler(
            new ReadOnlyDatabase(unitOfWork.Orm, _fsql, unitOfWork), TimeProvider.System);

        Seed();
    }

    public void Dispose()
    {
        _fsql.Dispose();
        if (File.Exists(_dbPath))
        {
            try
            {
                File.Delete(_dbPath);
            }
            catch (IOException ex)
            {
                _output.WriteLine($"临时库文件未能删除：{ex.Message}");
            }
        }
    }

    [Fact]
    public async Task 应统计窗口内执行与失败并聚类同类异常()
    {
        var result = await QueryAsync("job-a", null, hours: 24);

        Assert.Equal("job-a", result.JobName);
        Assert.Equal(5, result.Executions);
        Assert.Equal(3, result.Success);
        Assert.Equal(2, result.Failed);
        Assert.Equal(40, result.FailureRate);

        var cluster = Assert.Single(result.ExceptionClusters);
        Assert.Equal("MySqlException", cluster.ExceptionType);
        Assert.Equal("Lock wait timeout exceeded", cluster.FirstLine);
        Assert.Equal(2, cluster.Count);
        Assert.NotNull(cluster.LastSeen);

        // 时间线只保留最近若干条失败，且按发生时刻升序
        Assert.Equal(2, result.FailureTimeline.Count);
        Assert.True(result.FailureTimeline[0].OccurredAt < result.FailureTimeline[1].OccurredAt);

        Assert.Equal(["has_misfire"], result.HintRules);
    }

    [Fact]
    public async Task 全部失败时应给出连续失败与无成功规则且不误报成功()
    {
        var result = await QueryAsync("job-b", null, hours: 24);

        Assert.Equal(3, result.Executions);
        Assert.Equal(0, result.Success);
        Assert.Equal(3, result.Failed);
        Assert.Equal(100, result.FailureRate);
        Assert.Null(result.LastSuccessAt);
        Assert.NotNull(result.FirstFailureAt);
        Assert.Contains("consecutive_failures_ge_3", result.HintRules);
        Assert.Contains("failure_rate_ge_50pct", result.HintRules);
        Assert.Contains("no_success_in_window", result.HintRules);
        Assert.DoesNotContain("has_misfire", result.HintRules);
    }

    [Fact]
    public async Task 无执行记录时返回零指标而非报错()
    {
        var result = await QueryAsync("not-exists", null, hours: 24);

        Assert.Equal(0, result.Executions);
        Assert.Equal(0, result.Failed);
        Assert.Equal(0, result.FailureRate);
        Assert.Empty(result.ExceptionClusters);
        Assert.Empty(result.HintRules);
        Assert.Null(result.FirstFailureAt);
    }

    [Fact]
    public async Task 窗口外的记录不计入统计()
    {
        // job-old 的唯一一次失败在 3 天前：窗口 24 小时不应统计到它
        var result = await QueryAsync("job-old", null, hours: 24);

        Assert.Equal(0, result.Executions);
        Assert.Equal(0, result.Failed);
        Assert.Empty(result.ExceptionClusters);
    }

    [Fact]
    public async Task 分组过滤生效且misfire单独计数()
    {
        var result = await QueryAsync("job-c", "other-group", hours: 24);

        // job-c 在 mudadmin 组有执行，other-group 组只有 misfire：执行计数为 0、misfire 计数为 1
        Assert.Equal(0, result.Executions);
        Assert.Equal(1, result.MisfireCount);
        Assert.NotNull(result.MisfireLastAt);
        Assert.Contains("has_misfire", result.HintRules);
    }

    [Fact]
    public async Task 异常首行归一化并限制聚类与时间线条数()
    {
        var now = DateTime.UtcNow;
        var rows = new List<SysJobLog>
        {
            Log(101, "job-e", "mudadmin", "1", now.AddMinutes(-20),
                "MySqlException: Lock wait timeout exceeded on order '123' after 5000ms at C:\\data\\order-7.db"),
            Log(102, "job-e", "mudadmin", "1", now.AddMinutes(-19),
                "System.MySqlException: Lock wait timeout exceeded on order \"999\" after 1200ms at D:\\temp\\order-2.db"),
        };
        for (var i = 0; i < 10; i++)
        {
            rows.Add(Log(103 + i, "job-e", "mudadmin", "1", now.AddMinutes(-18 + i), $"Ex{i}Exception: boom {i}"));
        }

        _fsql.Insert(rows).ExecuteAffrows();

        var result = await QueryAsync("job-e", null, hours: 24);

        Assert.Equal(12, result.Failed);
        Assert.Equal(10, result.FailureTimeline.Count);
        Assert.Equal(8, result.ExceptionClusters.Count);

        var cluster = Assert.Single(result.ExceptionClusters, item => item.ExceptionType == "MySqlException");
        Assert.Equal(2, cluster.Count);
        Assert.Equal("Lock wait timeout exceeded on order ? after <n>ms at <path>", cluster.FirstLine);
        Assert.DoesNotContain("123", cluster.FirstLine, StringComparison.Ordinal);
        Assert.DoesNotContain("C:", cluster.FirstLine, StringComparison.Ordinal);
    }

    private async Task<JobDiagnosisVo> QueryAsync(string jobName, string? group, int hours)
        => await _handler.Handle(new GetJobDiagnosisQuery(jobName, group, hours), CancellationToken.None);

    private void Seed()
    {
        var now = DateTime.UtcNow;
        var rows = new List<SysJobLog>
        {
            // job-a：3 成功 + 2 失败（同一类异常）+ 1 misfire
            Log(1, "job-a", "mudadmin", "0", now.AddHours(-6), null),
            Log(2, "job-a", "mudadmin", "0", now.AddHours(-5), null),
            Log(3, "job-a", "mudadmin", "0", now.AddHours(-4), null),
            Log(4, "job-a", "mudadmin", "1", now.AddHours(-3), "MySqlException: Lock wait timeout exceeded"),
            Log(5, "job-a", "mudadmin", "1", now.AddHours(-2), "MySqlException: Lock wait timeout exceeded\nat RdKafka"),
            Log(6, "job-a", "mudadmin", "1", now.AddHours(-1), null, JobLogTypes.Misfire),
            // job-b：连续失败
            Log(7, "job-b", "mudadmin", "1", now.AddHours(-3), "TimeoutException: operation cancelled"),
            Log(8, "job-b", "mudadmin", "1", now.AddHours(-2), "TimeoutException: operation cancelled"),
            Log(9, "job-b", "mudadmin", "1", now.AddHours(-1), "TimeoutException: operation cancelled"),
            // job-old：窗口外
            Log(10, "job-old", "mudadmin", "1", now.AddDays(-3), "TimeoutException: operation cancelled"),
            // job-c：分组隔离
            Log(11, "job-c", "mudadmin", "0", now.AddHours(-2), null),
            Log(12, "job-c", "other-group", "1", now.AddHours(-1), null, JobLogTypes.Misfire),
        };

        _fsql.Insert(rows).ExecuteAffrows();
    }

    private static SysJobLog Log(long id, string jobName, string group, string status, DateTime startTime,
        string? exceptionInfo, string? logType = JobLogTypes.Execution)
        => new()
        {
            JobLogId = id,
            JobName = jobName,
            JobGroup = group,
            ExecutorName = jobName,
            Status = status,
            LogType = logType,
            ExceptionInfo = exceptionInfo,
            StartTime = startTime,
            StopTime = startTime.AddSeconds(1),
            CostTime = 1000
        };
}
