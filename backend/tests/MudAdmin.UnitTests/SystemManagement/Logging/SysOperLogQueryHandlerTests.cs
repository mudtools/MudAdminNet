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
/// 操作日志读模型测试（Sqlite 临时库）：默认 oper_id 降序、来源终端/设备类型/状态等值过滤、
/// 动作模糊/追踪 ID 精确/关键词下限、时间半开区间、排序白名单与导出透传新过滤。
/// </summary>
public sealed class SysOperLogQueryHandlerTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_operlog_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly GetSysOperLogPageQueryHandler _handler;
    private readonly GetSysOperLogExportQueryHandler _exportHandler;
    private static readonly DateTime BaseTime = new(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);

    public SysOperLogQueryHandlerTests()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure<SysOperLog>();

        var uowm = new UnitOfWorkManager(_fsql);
        _handler = new GetSysOperLogPageQueryHandler(new ReadOnlyDatabase(uowm.Orm, _fsql, uowm));
        _exportHandler = new GetSysOperLogExportQueryHandler(_handler);

        _fsql.Insert(new List<SysOperLog>
        {
            new()
            {
                OperId = 1, Title = "用户管理", BusinessType = 2, Action = "重置密码", OperName = "alice",
                ClientKey = "mud-admin-2026", DeviceType = "pc", OperIp = "10.0.0.1", OperUrl = "/system/user/resetPwd",
                Status = 0, ErrorMsg = "", TraceId = "trace-1", OperTime = BaseTime, CostTime = 10
            },
            new()
            {
                OperId = 2, Title = "用户管理", BusinessType = 2, Action = "修改用户", OperName = "bob",
                ClientKey = "mud-biz-2026", DeviceType = "app", OperIp = "10.0.0.2", OperUrl = "/system/user/2",
                Status = 1, ErrorMsg = "登录已过期，请重新登录", TraceId = "trace-2", OperTime = BaseTime.AddHours(1),
                CostTime = 20, OperatorType = 2
            },
            new()
            {
                OperId = 3, Title = "调度任务", BusinessType = 1, Action = "新增任务", OperName = "carol",
                ClientKey = "mud-app-2026", DeviceType = "app", OperIp = "10.0.0.3", OperUrl = "/monitor/job",
                Status = 1, ErrorMsg = "缺少参数", TraceId = "trace-3", OperTime = BaseTime.AddHours(2),
                CostTime = 30, OperatorType = 2
            },
            new()
            {
                OperId = 4, Title = "角色管理", BusinessType = 3, Action = "删除角色", OperName = "alice",
                ClientKey = "mud-admin-2026", DeviceType = "pc", OperIp = "10.0.0.4", OperUrl = "/system/role/9",
                Status = 0, ErrorMsg = "", TraceId = "trace-4", OperTime = BaseTime.AddHours(3), CostTime = 40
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

    private ValueTask<PageResult<SysOperLogVo>> Query(
        int pageNum = 1, int pageSize = 10, string? action = null, string? traceId = null,
        string? clientKey = null, string? deviceType = null, int? status = null, string? keyword = null,
        DateTime? begin = null, DateTime? end = null, string? orderBy = null, string? isAsc = null)
        => _handler.Handle(new GetSysOperLogPageQuery(
            new PageQuery { PageNum = pageNum, PageSize = pageSize, OrderByColumn = orderBy, IsAsc = isAsc },
            null, null, null, null, null, status, begin, end, keyword, action, traceId, clientKey, deviceType),
            CancellationToken.None);

    [Fact]
    public async Task 默认应按operId降序分页()
    {
        var page = await Query(pageSize: 2);

        Assert.Equal(4, page.Total);
        Assert.Equal(new long[] { 4, 3 }, page.Rows.Select(row => row.OperId).ToArray());
    }

    [Fact]
    public async Task 来源终端与设备类型应支持等值过滤()
    {
        var clientPage = await Query(clientKey: "mud-biz-2026");
        Assert.Equal(2L, Assert.Single(clientPage.Rows).OperId);

        var devicePage = await Query(deviceType: "app");
        Assert.Equal(new long[] { 3, 2 }, devicePage.Rows.Select(row => row.OperId).ToArray());

        var combined = await Query(clientKey: "mud-app-2026", deviceType: "app", status: 1);
        Assert.Equal(3L, Assert.Single(combined.Rows).OperId);
    }

    [Fact]
    public async Task 动作模糊与追踪ID精确应可过滤()
    {
        var actionPage = await Query(action: "重置");
        Assert.Equal(1L, Assert.Single(actionPage.Rows).OperId);

        var tracePage = await Query(traceId: "trace-3");
        Assert.Equal(3L, Assert.Single(tracePage.Rows).OperId);
    }

    [Fact]
    public async Task 关键词应覆盖模块操作人IP与URL且单字符忽略()
    {
        var namePage = await Query(keyword: "bob");
        Assert.Equal(2L, Assert.Single(namePage.Rows).OperId);

        var urlPage = await Query(keyword: "/monitor/job");
        Assert.Equal(3L, Assert.Single(urlPage.Rows).OperId);

        var ignored = await Query(keyword: "a");
        Assert.Equal(4, ignored.Total);
    }

    [Fact]
    public async Task 时间过滤应为半开区间()
    {
        var page = await Query(begin: BaseTime.AddHours(1), end: BaseTime.AddHours(2));

        var row = Assert.Single(page.Rows);
        Assert.Equal(2L, row.OperId);
    }

    [Fact]
    public async Task 排序应走白名单()
    {
        var asc = await Query(orderBy: "costTime", isAsc: "ascending");
        Assert.Equal(new long[] { 1, 2, 3, 4 }, asc.Rows.Select(row => row.OperId).ToArray());

        await Assert.ThrowsAsync<ServiceException>(async () =>
            await Query(orderBy: "notAColumn", isAsc: "asc"));
    }

    [Fact]
    public async Task 导出Handler应透传来源终端与设备类型过滤()
    {
        var rows = await _exportHandler.Handle(new GetSysOperLogExportQuery(
            null, null, null, null, null, null, null, null, null, null, null, "mud-app-2026", "app"),
            CancellationToken.None);

        var row = Assert.Single(rows);
        Assert.Equal(3L, row.OperId);
    }
}
