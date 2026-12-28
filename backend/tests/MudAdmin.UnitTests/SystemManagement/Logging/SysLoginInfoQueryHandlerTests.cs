using FreeSql;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.Application.Monitor;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.SystemManagement.Logging;

/// <summary>
/// 登录日志读模型测试（Sqlite 临时库）：默认 info_id 降序、关键词覆盖账号/IP/地点、
/// clientKey/deviceType/status 等值过滤、时间半开区间、排序白名单与注册成功记录筛选。
/// </summary>
public sealed class SysLoginInfoQueryHandlerTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_logininfo_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly GetSysLoginInfoPageQueryHandler _handler;
    private static readonly DateTime BaseTime = new(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);

    public SysLoginInfoQueryHandlerTests()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure<SysLoginInfo>();

        var uowm = new UnitOfWorkManager(_fsql);
        _handler = new GetSysLoginInfoPageQueryHandler(new ReadOnlyDatabase(uowm.Orm, _fsql, uowm));

        _fsql.Insert(new List<SysLoginInfo>
        {
            new()
            {
                InfoId = 1, UserName = "alice", ClientKey = "mud-admin-2026", DeviceType = "pc",
                Ipaddr = "10.0.0.1", LoginLocation = "内网IP", Browser = "Chrome", Os = "Windows",
                Status = "0", Msg = "登录成功", LoginTime = BaseTime
            },
            new()
            {
                InfoId = 2, UserName = "bob", ClientKey = "mud-biz-2026", DeviceType = "app",
                Ipaddr = "10.0.0.2", LoginLocation = "上海市", Browser = "Chrome", Os = "Android",
                Status = "1", Msg = "用户不存在/密码错误", LoginTime = BaseTime.AddHours(1)
            },
            new()
            {
                InfoId = 3, UserName = "carol", ClientKey = "mud-app-2026", DeviceType = "app",
                Ipaddr = "10.0.0.3", LoginLocation = "北京市", Browser = "Safari", Os = "iOS",
                Status = "0", Msg = "注册成功", LoginTime = BaseTime.AddHours(2)
            },
            new()
            {
                InfoId = 4, UserName = "alice", ClientKey = "mud-admin-2026", DeviceType = "pc",
                Ipaddr = "10.0.0.4", LoginLocation = "广州市", Browser = "Edge", Os = "Windows",
                Status = "0", Msg = "入口兑换登录成功", LoginTime = BaseTime.AddHours(3)
            }
        }).ExecuteAffrows();
    }

    public void Dispose()
    {
        _fsql.Dispose();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
    }

    private ValueTask<PageResult<SysLoginInfoVo>> Query(
        int pageNum = 1, int pageSize = 10, string? userName = null, string? clientKey = null,
        string? deviceType = null, string? status = null, DateTime? begin = null, DateTime? end = null,
        string? keyword = null, string? orderBy = null, string? isAsc = null)
        => _handler.Handle(new GetSysLoginInfoPageQuery(
            new PageQuery { PageNum = pageNum, PageSize = pageSize, OrderByColumn = orderBy, IsAsc = isAsc },
            userName, clientKey, deviceType, null, status, begin, end, keyword), CancellationToken.None);

    [Fact]
    public async Task 默认应按infoId降序分页()
    {
        var page = await Query(pageSize: 2);

        Assert.Equal(4, page.Total);
        Assert.Equal(new long[] { 4, 3 }, page.Rows.Select(row => row.InfoId).ToArray());
    }

    [Theory]
    [InlineData("bob", 2L)]
    [InlineData("10.0.0.3", 3L)]
    [InlineData("上海", 2L)]
    public async Task 关键词应命中账号IP或登录地点(string keyword, long expectedInfoId)
    {
        var page = await Query(keyword: keyword);

        var row = Assert.Single(page.Rows);
        Assert.Equal(expectedInfoId, row.InfoId);
    }

    [Fact]
    public async Task 客户端设备类型与状态应支持等值过滤()
    {
        var clientPage = await Query(clientKey: "mud-biz-2026");
        Assert.Equal(2L, Assert.Single(clientPage.Rows).InfoId);

        var devicePage = await Query(deviceType: "pc");
        Assert.Equal(new long[] { 4, 1 }, devicePage.Rows.Select(row => row.InfoId).ToArray());

        var failedPage = await Query(status: "1");
        Assert.Equal(2L, Assert.Single(failedPage.Rows).InfoId);
    }

    [Fact]
    public async Task 注册成功记录应可被成功状态筛出()
    {
        var page = await Query(clientKey: "mud-app-2026", status: "0");

        var row = Assert.Single(page.Rows);
        Assert.Equal("carol", row.UserName);
        Assert.Equal("注册成功", row.Msg);
        Assert.Equal("0", row.Status);
    }

    [Fact]
    public async Task 时间过滤应为半开区间()
    {
        var page = await Query(begin: BaseTime.AddHours(1), end: BaseTime.AddHours(2));

        var row = Assert.Single(page.Rows);
        Assert.Equal(2L, row.InfoId);
    }

    [Fact]
    public async Task 排序应走白名单()
    {
        var asc = await Query(orderBy: "loginTime", isAsc: "ascending");
        Assert.Equal(new long[] { 1, 2, 3, 4 }, asc.Rows.Select(row => row.InfoId).ToArray());

        var desc = await Query(orderBy: "userName", isAsc: "descending");
        Assert.Equal("carol", desc.Rows.First().UserName);

        await Assert.ThrowsAsync<ServiceException>(async () =>
            await Query(orderBy: "notAColumn", isAsc: "asc"));
    }
}
