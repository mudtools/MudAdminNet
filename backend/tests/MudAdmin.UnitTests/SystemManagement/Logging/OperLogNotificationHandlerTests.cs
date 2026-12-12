using FreeSql;

using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using MudAdmin.Api.Contracts.Events;
using MudAdmin.Api.Contracts.Integration;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Persistence.FreeSql.Directories;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Platform.Notifications;

namespace MudAdmin.UnitTests.SystemManagement.Logging;

/// <summary>
/// 操作日志消费者测试（docs/需求说明-01-系统基础设施.md）：
/// 归属地解析属于旁路增强，解析异常必须降级为空值而不是让整条日志丢失。
/// </summary>
public sealed class OperLogNotificationHandlerTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_operlog_handler_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    public OperLogNotificationHandlerTests()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure<SysOperLog>();
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    private static OperLogEvent NewEvent() => new(
        Title: "测试模块",
        BusinessType: 1,
        Method: "MudAdmin.Api.Controllers.TestController.Write",
        RequestMethod: "POST",
        OperatorType: 1,
        OperName: "admin",
        UserId: 1,
        DeptId: null,
        DeptName: null,
        ClientKey: null,
        DeviceType: null,
        Browser: null,
        Os: null,
        OperUrl: "/test/write",
        OperIp: "1.1.1.1",
        OperLocation: null,
        OperParam: null,
        JsonResult: null,
        Status: 0,
        ErrorMsg: null,
        OperTime: DateTime.UtcNow,
        CostTime: 1);

    private OperLogNotificationHandler CreateHandler(IIpLocationService ipLocation)
        => new(new MonitorLogStore(_fsql), ipLocation, NullLogger<OperLogNotificationHandler>.Instance);

    [Fact]
    public async Task 归属地解析异常不应丢失日志()
    {
        var ipLocation = Substitute.For<IIpLocationService>();
        ipLocation.Resolve(Arg.Any<string?>())
            .Returns(_ => throw new InvalidOperationException("xdb 文件损坏"));

        await CreateHandler(ipLocation).Handle(NewEvent(), CancellationToken.None);

        var row = Assert.Single(await _fsql.Select<SysOperLog>().ToListAsync());
        Assert.Equal("测试模块", row.Title);
        Assert.True(string.IsNullOrEmpty(row.OperLocation));
    }

    [Fact]
    public async Task 归属地应补全并落库()
    {
        var ipLocation = Substitute.For<IIpLocationService>();
        ipLocation.Resolve("1.1.1.1").Returns("北京 北京");

        await CreateHandler(ipLocation).Handle(NewEvent(), CancellationToken.None);

        var row = Assert.Single(await _fsql.Select<SysOperLog>().ToListAsync());
        Assert.Equal("北京 北京", row.OperLocation);
    }
}