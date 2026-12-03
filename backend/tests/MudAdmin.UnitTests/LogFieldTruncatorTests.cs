using MudAdmin.Persistence.FreeSql.Directories;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Api.Contracts.Integration;
using FreeSql;

using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using MudAdmin.Api.Contracts.Events;
using MudAdmin.Domain.System;
using MudAdmin.Platform.Integration.IpLocation;
using MudAdmin.Platform.Notifications;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Inbox;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Log;

namespace MudAdmin.UnitTests;

/// <summary>日志字段截断器边界测试（observability-remediation-plan O2）。</summary>
public class LogFieldTruncatorTests
{
    [Fact]
    public void 空值与短文本应原样返回()
    {
        Assert.Null(LogFieldTruncator.Truncate(null, 10));
        Assert.Equal(string.Empty, LogFieldTruncator.Truncate(string.Empty, 10));
        Assert.Equal("abc", LogFieldTruncator.Truncate("abc", 10));
        Assert.Equal("abc", LogFieldTruncator.Truncate("abc", 3));
    }

    [Fact]
    public void 超长文本应截断并补省略号()
    {
        var result = LogFieldTruncator.Truncate(new string('x', 2003), 2000);

        Assert.Equal(2000, result!.Length);
        Assert.EndsWith("...", result);
        Assert.Equal(new string('x', 1997) + "...", result);
    }

    [Fact]
    public void 极小上限不应越界()
    {
        Assert.Equal("ab", LogFieldTruncator.Truncate("abcd", 2));
        Assert.Equal("abc", LogFieldTruncator.Truncate("abcd", 3));
    }
}

/// <summary>
/// 日志消费者落库截断测试（observability-remediation-plan O2，Sqlite 临时库）：
/// 超长字段按列宽截断不丢整行；纯日志处理器跳过收件箱（[SkipInbox] 回归守卫）。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class LogConsumerTruncationTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_logtrunc_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly IIpLocationService _ipLocation = Substitute.For<IIpLocationService>();

    public LogConsumerTruncationTests()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure<SysOperLog>();
        _fsql.CodeFirst.SyncStructure<SysLoginInfo>();
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 操作日志超长字段应按列宽截断落库()
    {
        var longText = new string('长', 2100);
        var evt = new OperLogEvent(
            new string('标', 60), 1, new string('m', 250), "POST", 1,
            new string('n', 60), 1, 100, new string('d', 60), new string('c', 70),
            new string('t', 40), new string('b', 60), new string('o', 60),
            "/" + new string('u', 300), new string('i', 140), null,
            longText, longText, 1, longText, DateTime.UtcNow, 5);

        await new OperLogNotificationHandler(new MonitorLogStore(_fsql), _ipLocation,
            NullLogger<OperLogNotificationHandler>.Instance).Handle(evt, CancellationToken.None);

        var row = await _fsql.Select<SysOperLog>().FirstAsync();
        Assert.Equal(50, row.Title!.Length);
        Assert.Equal(200, row.Method!.Length);
        Assert.Equal(50, row.OperName!.Length);
        Assert.Equal(50, row.DeptName!.Length);
        Assert.Equal(64, row.ClientKey!.Length);
        Assert.Equal(32, row.DeviceType!.Length);
        Assert.Equal(50, row.Browser!.Length);
        Assert.Equal(50, row.Os!.Length);
        Assert.Equal(255, row.OperUrl!.Length);
        Assert.Equal(128, row.OperIp!.Length);
        Assert.Equal(2000, row.OperParam!.Length);
        Assert.Equal(2000, row.JsonResult!.Length);
        Assert.Equal(2000, row.ErrorMsg!.Length);
        Assert.EndsWith("...", row.ErrorMsg);
    }

    [Fact]
    public async Task 登录日志超长消息应按列宽截断落库()
    {
        var evt = new LoginInfoEvent(
            new string('u', 60), new string('c', 70), new string('t', 40),
            new string('i', 140), null, new string('b', 60), new string('o', 60),
            "1", new string('错', 300), DateTime.UtcNow);

        await new LoginInfoNotificationHandler(new MonitorLogStore(_fsql), _ipLocation).Handle(evt, CancellationToken.None);

        var row = await _fsql.Select<SysLoginInfo>().FirstAsync();
        Assert.Equal(50, row.UserName!.Length);
        Assert.Equal(64, row.ClientKey!.Length);
        Assert.Equal(32, row.DeviceType!.Length);
        Assert.Equal(128, row.Ipaddr!.Length);
        Assert.Equal(50, row.Browser!.Length);
        Assert.Equal(50, row.Os!.Length);
        Assert.Equal("1", row.Status);
        Assert.Equal(255, row.Msg!.Length);
        Assert.EndsWith("...", row.Msg);
    }

    [Fact]
    public void 纯日志处理器应跳过收件箱()
    {
        Assert.NotNull(typeof(OperLogNotificationHandler).GetCustomAttributes(typeof(SkipInboxAttribute), false)
            .FirstOrDefault());
        Assert.NotNull(typeof(LoginInfoNotificationHandler).GetCustomAttributes(typeof(SkipInboxAttribute), false)
            .FirstOrDefault());
    }
}