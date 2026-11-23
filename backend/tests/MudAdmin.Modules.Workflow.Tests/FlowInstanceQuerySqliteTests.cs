using FreeSql;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.Modules.Workflow.Persistence;
using MudAdmin.Modules.Workflow.ReadModels;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 流程实例读侧（Sqlite 临时库）：列表「表单」列按定义级在线表单回填、表单筛选精确命中，
/// 导出复用同一筛选口径并回填申请人昵称（导出不经 JSON 翻译管线）。
/// </summary>
public sealed class FlowInstanceQuerySqliteTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_wf_instance_{Guid.NewGuid():N}.db");
    private IFreeSql _fsql = null!;
    private FlowFormRepository _forms = null!;
    private GetFlowInstancePageQueryHandler _page = null!;
    private GetFlowInstanceExportQueryHandler _export = null!;

    private sealed class FakeCurrentUser : ICurrentUser
    {
        public LoginUser? LoginUser { get; set; } = new() { UserId = 7 };
    }

    /// <summary>目录桩：只实现昵称映射，其余成员本用例不触达</summary>
    private sealed class FakeDirectory : ISystemDirectory
    {
        public Task<IReadOnlyDictionary<long, string>> GetUserNamesAsync(IReadOnlyCollection<long> ids,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyDictionary<long, string>>(ids
                .Distinct()
                .ToDictionary(id => id, id => id switch { 7 => "张三", 8 => "李四", _ => $"用户{id}" }));

        public Task<IReadOnlyList<DirectoryDept>> GetDeptsAsync(CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<DirectoryPage> ListUsersAsync(string? code, string? name, long? deptId, int pageNum,
            int pageSize, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<DirectoryPage> ListRolesAsync(string? code, string? name, int pageNum, int pageSize,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<DirectoryPage> ListPostsAsync(string? code, string? name, int pageNum, int pageSize,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<long, string>> GetRoleNamesAsync(IReadOnlyCollection<long> ids,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<long, string>> GetPostNamesAsync(IReadOnlyCollection<long> ids,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<long, string>> GetDeptNamesAsync(IReadOnlyCollection<long> ids,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<long>> GetUserIdsByRoleIdsAsync(IReadOnlyCollection<long> roleIds,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<long>> GetUserIdsByDeptIdsAsync(IReadOnlyCollection<long> deptIds,
            bool includeChildren, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<long>> GetUserIdsByPostIdsAsync(IReadOnlyCollection<long> postIds,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public long? GetDeptLeaderId(long deptId) => throw new NotSupportedException();
    }

    public Task InitializeAsync()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .Build();
        new WorkflowEntityMappings().Configure(_fsql);
        _fsql.CodeFirst.SyncStructure<FlowForm>();
        _fsql.CodeFirst.SyncStructure<FlowDefinition>();
        _fsql.CodeFirst.SyncStructure<FlowInstance>();
        _fsql.CodeFirst.SyncStructure<FlowInstanceBizExt>();
        _fsql.CodeFirst.SyncStructure<FlowTask>();

        _forms = new FlowFormRepository(_fsql, TimeProvider.System);
        var currentUser = new FakeCurrentUser();
        _page = new GetFlowInstancePageQueryHandler(_fsql, currentUser);
        _export = new GetFlowInstanceExportQueryHandler(_fsql, currentUser, new FakeDirectory());
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        _fsql.Dispose();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
        return Task.CompletedTask;
    }

    private async Task SeedFormAsync(long id, string formCode, string formName)
    {
        var form = FlowForm.Create(formCode, formName, FlowForm.TypeInternal, null, null, "1");
        form.Id = id;
        form.SaveContent("{\"schemaVersion\":1}");
        form.Publish();
        await _forms.AddAsync(form);
    }

    private void SeedDefinition(long id, string flowCode, string? formCustom, string? formPath)
    {
        _fsql.Insert(new FlowDefinition
        {
            Id = id,
            FlowCode = flowCode,
            FlowName = $"{flowCode}流程",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published,
            FormCustom = formCustom,
            FormPath = formPath
        }).ExecuteAffrows();
    }

    private void SeedInstance(long id, long definitionId, long? createBy, string flowStatus, DateTime createTime)
    {
        _fsql.Insert(new FlowInstance
        {
            Id = id,
            DefinitionId = definitionId,
            BusinessId = $"b{id}",
            NodeCode = "apply",
            NodeName = "申请",
            NodeType = WorkflowNodeType.Between,
            FlowStatus = flowStatus,
            ActivityStatus = 1,
            CreateBy = createBy,
            CreateTime = createTime
        }).ExecuteAffrows();
    }

    /// <summary>定义 A（在线表单 9001）、定义 B（业务表单）、定义 C（未绑定）；A 另有 1 条已结束实例</summary>
    private async Task SeedScenarioAsync()
    {
        await SeedFormAsync(9001, "leave", "请假申请单");
        SeedDefinition(100, "leave_def", WorkflowFormRules.FormCustomY, "9001");
        SeedDefinition(101, "leave_biz", WorkflowFormRules.FormCustomN, "biz/leave-edit");
        SeedDefinition(102, "leave_none", null, null);

        var baseTime = new DateTime(2026, 11, 20, 9, 0, 0, DateTimeKind.Utc);
        SeedInstance(500, 100, 7, WorkflowStatus.Waiting, baseTime);
        SeedInstance(501, 101, 8, WorkflowStatus.Waiting, baseTime.AddMinutes(1));
        SeedInstance(502, 102, 7, WorkflowStatus.Waiting, baseTime.AddMinutes(2));
        SeedInstance(503, 100, 7, WorkflowStatus.Finish, baseTime.AddMinutes(3));
        _fsql.Insert(new FlowInstanceBizExt
        {
            Id = 700,
            InstanceId = 500,
            BusinessId = "b500",
            BusinessCode = "L001",
            BusinessTitle = "张三的请假"
        }).ExecuteAffrows();
    }

    private static PageQuery FirstPage() => new() { PageNum = 1, PageSize = 10 };

    [Fact]
    public async Task 分页_只对定义级在线表单回填表单名称()
    {
        await SeedScenarioAsync();

        var page = await _page.Handle(new GetFlowInstancePageQuery(FirstPage(), new FlowInstanceBo(),
            FlowInstanceScope.Running), CancellationToken.None);

        Assert.Equal(3, page.Total);
        Assert.Equal("请假申请单", page.Rows.Single(row => row.Id == 500).FormName);
        Assert.Null(page.Rows.Single(row => row.Id == 501).FormName);
        Assert.Null(page.Rows.Single(row => row.Id == 502).FormName);
        Assert.Equal("张三的请假", page.Rows.Single(row => row.Id == 500).BusinessTitle);
    }

    [Fact]
    public async Task 分页_按表单筛选只命中定义级精确绑定()
    {
        await SeedScenarioAsync();

        var matched = await _page.Handle(new GetFlowInstancePageQuery(FirstPage(),
            new FlowInstanceBo { FormPath = "9001" }, FlowInstanceScope.Running), CancellationToken.None);
        Assert.Equal([500L], matched.Rows.Select(row => row.Id));

        // 业务表单 FormPath 为路由，不参与在线表单筛选（与列表「表单」列口径一致）
        var businessRoute = await _page.Handle(new GetFlowInstancePageQuery(FirstPage(),
            new FlowInstanceBo { FormPath = "biz/leave-edit" }, FlowInstanceScope.Running), CancellationToken.None);
        Assert.Equal(0, businessRoute.Total);
    }

    [Fact]
    public async Task 表单筛选选项_只列定义级在线表单且按名称排序()
    {
        await SeedScenarioAsync();
        await SeedFormAsync(9002, "overtime", "加班申请单");
        SeedDefinition(103, "overtime_def", WorkflowFormRules.FormCustomY, "9002");
        // 同表单多定义只出现一次
        SeedDefinition(104, "leave_def_v2", WorkflowFormRules.FormCustomY, "9001");

        var handler = new GetFlowInstanceFormOptionsQueryHandler(_fsql);
        var options = await handler.Handle(new GetFlowInstanceFormOptionsQuery(), CancellationToken.None);

        Assert.Equal(["加班申请单", "请假申请单"], options.Select(option => option.FormName));
        Assert.Equal(["9002", "9001"], options.Select(option => option.FormPath));
    }

    [Fact]
    public async Task 导出_复用筛选并回填表单名与申请人昵称()
    {
        await SeedScenarioAsync();

        var rows = await _export.Handle(new GetFlowInstanceExportQuery(new FlowInstanceBo(),
            FlowInstanceScope.Running), CancellationToken.None);

        Assert.Equal(3, rows.Count);
        var online = rows.Single(row => row.BusinessTitle == "张三的请假");
        Assert.Equal("请假申请单", online.FormName);
        Assert.Equal("张三", online.CreateByName);
        Assert.Equal("leave_def", online.FlowCode);
        Assert.Equal("申请", online.NodeName);
        Assert.Equal(WorkflowStatus.Waiting, online.FlowStatus);
        var business = rows.Single(row => row.CreateByName == "李四");
        Assert.Null(business.FormName);
    }

    [Fact]
    public async Task 导出_按表单筛选与范围过滤一致()
    {
        await SeedScenarioAsync();

        var running = await _export.Handle(new GetFlowInstanceExportQuery(
            new FlowInstanceBo { FormPath = "9001" }, FlowInstanceScope.Running), CancellationToken.None);
        Assert.Single(running);
        Assert.Equal("请假申请单", running[0].FormName);

        var finished = await _export.Handle(new GetFlowInstanceExportQuery(new FlowInstanceBo(),
            FlowInstanceScope.Finished), CancellationToken.None);
        Assert.Single(finished);
        Assert.Equal("请假申请单", finished[0].FormName);
    }
}
