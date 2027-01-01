using FreeSql;
using Microsoft.Extensions.Configuration;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.Modules.Workflow.Persistence;
using MudAdmin.Modules.Workflow.ReadModels;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Exceptions;
using NSubstitute;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 流程实例读侧（Sqlite 临时库）：列表「表单」列按实例默认绑定快照回填、表单筛选精确命中，
/// 导出复用同一筛选口径并回填申请人昵称（导出不经 JSON 翻译管线）。
/// </summary>
public sealed class FlowInstanceQuerySqliteTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_wf_instance_{Guid.NewGuid():N}.db");
    private IFreeSql _fsql = null!;
    private FlowFormRepository _forms = null!;
    private FakeCurrentUser _currentUser = null!;
    private IDataScopeService _dataScope = null!;
    private GetFlowInstancePageQueryHandler _page = null!;
    private GetFlowInstanceExportQueryHandler _export = null!;
    private GetFlowFormDataPageQueryHandler _dataPage = null!;
    private GetFlowFormDataStatisticsQueryHandler _dataStatistics = null!;
    private GetFlowFormDataDetailQueryHandler _dataDetail = null!;
    private GetFlowFormDataExportQueryHandler _dataExport = null!;
    private FakeDirectory _directory = null!;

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

        public Task<IReadOnlyDictionary<long, string>> GetUserCodesAsync(IReadOnlyCollection<long> ids,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<long, long>> GetUserDeptIdMapAsync(IReadOnlyCollection<long> ids,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<DirectoryDept>> GetDeptsAsync(CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<long, int>> CountEnabledUsersByDeptIdsAsync(
            IReadOnlyCollection<long> deptIds, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<long, int>> CountUsersByRoleIdsAsync(IReadOnlyCollection<long> roleIds,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<DirectoryDept>> GetScopedDeptsAsync(string? permissionKey = null,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<DirectoryPage> ListUsersInScopeAsync(string? code, string? name, long? deptId, int pageNum,
            int pageSize, string? permissionKey = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<DirectoryPage> ListUsersAsync(string? code, string? name, long? deptId, int pageNum,
            int pageSize, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<DirectoryUserOptionPage> ListWorkflowUserOptionsAsync(string? code, string? name,
            long? deptId, int pageNum, int pageSize, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<DirectoryPage> ListRolesAsync(string? code, string? name, int pageNum, int pageSize,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<DirectoryPage> ListEnabledRolesAsync(string? keyword, int pageNum, int pageSize,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<DirectoryPage> ListPostsAsync(string? code, string? name, long? deptId, int pageNum,
            int pageSize, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<long>> GetEnabledUserIdsAsync(IReadOnlyCollection<long> ids,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<long>>(ids.Distinct().ToArray());

        public Task<IReadOnlyDictionary<long, string>> GetRoleNamesAsync(IReadOnlyCollection<long> ids,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<long>> GetEnabledRoleIdsAsync(IReadOnlyCollection<long> ids,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<long>> GetEnabledDeptIdsAsync(IReadOnlyCollection<long> ids,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<long>> GetUserRoleIdsAsync(long userId, CancellationToken ct = default)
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

        public Task<long?> GetUserManagerIdAsync(long userId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<long?> GetUserDeptIdAsync(long userId, CancellationToken ct = default)
            => Task.FromResult<long?>(userId == 7 ? 500 : null);

        public Task<IReadOnlyList<long>> GetDeptChainAsync(long deptId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<long>> GetDeptLeaderIdsAsync(IReadOnlyCollection<long> deptIds,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public long? GetDeptLeaderId(long deptId) => throw new NotSupportedException();
    }

private static readonly Lazy<string> SchemaTemplatePath = new(() => SqliteSchemaTemplate.Get(
"flow_instance_query",
fsql =>
{
new WorkflowEntityMappings().Apply(fsql);
fsql.CodeFirst.SyncStructure<FlowForm>();
fsql.CodeFirst.SyncStructure<FlowFormVersionRecord>();
fsql.CodeFirst.SyncStructure<FlowDefinition>();
fsql.CodeFirst.SyncStructure<FlowNode>();
fsql.CodeFirst.SyncStructure<FlowInstance>();
fsql.CodeFirst.SyncStructure<FlowTask>();
fsql.CodeFirst.SyncStructure<FlowTaskUser>();
fsql.CodeFirst.SyncStructure<FlowHisTask>();
fsql.CodeFirst.SyncStructure<FlowCc>();
fsql.CodeFirst.SyncStructure<FlowFormData>();
}));

public Task InitializeAsync()
{
File.Copy(SchemaTemplatePath.Value, _dbPath, overwrite: true);
_fsql = new FreeSqlBuilder()
.UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
.Build();
new WorkflowEntityMappings().Apply(_fsql);

_forms = new FlowFormRepository(_fsql, TimeProvider.System, Substitute.For<ITransactionState>());
        _currentUser = new FakeCurrentUser();
        _directory = new FakeDirectory();
        _dataScope = Substitute.For<IDataScopeService>();
        _page = new GetFlowInstancePageQueryHandler(_fsql, _currentUser, _dataScope);
        _export = new GetFlowInstanceExportQueryHandler(_fsql, _currentUser, _dataScope, _directory);
        _dataPage = new GetFlowFormDataPageQueryHandler(_fsql, _currentUser, _dataScope, _forms, _directory);
        _dataStatistics = new GetFlowFormDataStatisticsQueryHandler(_fsql, _currentUser, _dataScope);
        _dataDetail = new GetFlowFormDataDetailQueryHandler(_fsql, _currentUser, _dataScope, _forms, _directory);
        var dictionaries = Substitute.For<IDictService>();
        dictionaries.GetAllDictAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string>());
        _dataExport = new GetFlowFormDataExportQueryHandler(_fsql, _currentUser, _dataScope, _forms,
            _directory, dictionaries,
            Microsoft.Extensions.Options.Options.Create(new WorkflowFormDataOptions()));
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
        var form = FlowForm.Create(formCode, formName, FlowForm.TypeInternal, null, null);
        form.Id = id;
        var version = FlowFormVersionRecord.CreateDraft(id, 1, "{\"schemaVersion\":1}");
        version.Id = 9_000_000 + id;
        version.Publish(DateTime.UtcNow);
        form.MarkPublished(version.Id);
        await _forms.AddAsync(form, version);
    }

    private void SeedDefinition(long id, string flowCode, WorkflowFormBinding? binding)
    {
        _fsql.Insert(new FlowDefinition
        {
            Id = id,
            FlowCode = flowCode,
            FlowName = $"{flowCode}流程",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published
        }).ExecuteAffrows();
        _fsql.Insert(new FlowNode
        {
            Id = id * 10,
            DefinitionId = id,
            NodeCode = "apply",
            NodeName = "申请",
            NodeType = WorkflowNodeType.Between,
            FormBinding = binding?.ToStorageJson()
        }).ExecuteAffrows();
    }

    private void SeedInstance(long id, long definitionId, long? createBy, string flowStatus, DateTime createTime,
        WorkflowFormBinding? binding = null, string? businessCode = null, string? businessTitle = null)
    {
        _fsql.Insert(new FlowInstance
        {
            Id = id,
            DefinitionId = definitionId,
            BusinessId = $"b{id}",
            BusinessCode = businessCode,
            BusinessTitle = businessTitle,
            NodeCode = "apply",
            NodeName = "申请",
            NodeType = WorkflowNodeType.Between,
            FlowStatus = flowStatus,
            ActivityStatus = 1,
            FormBinding = binding?.ToStorageJson(),
            CreateBy = createBy,
            CreateTime = createTime
        }).ExecuteAffrows();
    }

    private void SeedFormData(long instanceId, long definitionId, long formId, long? createBy,
        string businessId, string? businessTitle, DateTime createTime)
    {
        _fsql.Insert(new FlowFormData
        {
            Id = 600 + instanceId,
            FormId = formId,
            FormVersionId = 9_000_000 + formId,
            DefinitionId = definitionId,
            InstanceId = instanceId,
            BusinessId = businessId,
            BusinessTitle = businessTitle,
            Data = "{\"amount\":10}",
            CreateBy = createBy,
            CreateDept = createBy == 7 ? 500 : null,
            CreateTime = createTime
        }).ExecuteAffrows();
    }

    private static WorkflowFormBinding Online(long formId)
        => WorkflowFormBinding.Online(formId, 9_000_000 + formId);

    /// <summary>定义 A（在线表单 9001）、定义 B（业务表单）、定义 C（未绑定）；A 另有 1 条已结束实例</summary>
    private async Task SeedScenarioAsync()
    {
        await SeedFormAsync(9001, "leave", "请假申请单");
        var online = Online(9001);
        var business = WorkflowFormBinding.Business("biz/leave-edit");
        SeedDefinition(100, "leave_def", online);
        SeedDefinition(101, "leave_biz", business);
        SeedDefinition(102, "leave_none", null);
        var baseTime = new DateTime(2026, 11, 20, 9, 0, 0, DateTimeKind.Utc);
        SeedInstance(500, 100, 7, WorkflowStatus.Waiting, baseTime, Online(9001), "L001", "张三的请假");
        SeedInstance(501, 101, 8, WorkflowStatus.Waiting, baseTime.AddMinutes(1), business);
        _fsql.Insert(new FlowTask
        {
            Id = 8001, DefinitionId = 101, InstanceId = 501, NodeCode = "approve",
            NodeType = WorkflowNodeType.Between
        }).ExecuteAffrows();
        _fsql.Insert(new FlowTaskUser { Id = 8101, TaskId = 8001, UserId = 7 }).ExecuteAffrows();
        SeedInstance(502, 102, 7, WorkflowStatus.Waiting, baseTime.AddMinutes(2));
        SeedInstance(503, 100, 7, WorkflowStatus.Finish, baseTime.AddMinutes(3), Online(9001));
    }

    private async Task SeedFormDataVisibilityScenarioAsync()
    {
        await SeedScenarioAsync();
        var later = new DateTime(2026, 11, 20, 11, 0, 0, DateTimeKind.Utc);
        SeedInstance(510, 102, 8, WorkflowStatus.Waiting, later, businessTitle: "非参与人");
        SeedInstance(511, 102, 8, WorkflowStatus.Waiting, later, businessTitle: "历史办理人");
        SeedInstance(512, 102, 8, WorkflowStatus.Waiting, later, businessTitle: "抄送接收人");
        _fsql.Insert(new FlowHisTask
        {
            Id = 8201, DefinitionId = 102, InstanceId = 511, TaskId = 8200,
            Approver = "17,7", FlowStatus = WorkflowTaskStatus.Pass
        }).ExecuteAffrows();
        _fsql.Insert(new FlowCc { Id = 8301, InstanceId = 512, HisTaskId = 8300, UserId = 7 })
            .ExecuteAffrows();
        SeedFormData(500, 100, 9001, 7, "b500", "张三的请假", later.AddHours(-2));
        SeedFormData(503, 100, 9001, 7, "b503", "已结束请假", later.AddHours(-1));
        SeedFormData(510, 102, 9001, 8, "b510", "非参与人", later);
        SeedFormData(511, 102, 9001, 8, "b511", "历史办理人", later);
        SeedFormData(512, 102, 9001, 8, "b512", "抄送接收人", later);
    }

    private static PageQuery FirstPage() => new() { PageNum = 1, PageSize = 10 };

    [Fact]
    public async Task 分页_只对实例在线表单绑定回填表单名称()
    {
        await SeedScenarioAsync();

        var page = await _page.Handle(new GetFlowInstancePageQuery(FirstPage(), new FlowInstanceBo(),
            FlowInstanceScope.Running), CancellationToken.None);

        Assert.Equal(3, page.Total);
        Assert.Equal("请假申请单", page.Rows.Single(row => row.Id == 500).FormName);
        Assert.Null(page.Rows.Single(row => row.Id == 501).FormName);
        Assert.Null(page.Rows.Single(row => row.Id == 502).FormName);
        Assert.Equal("L001", page.Rows.Single(row => row.Id == 500).BusinessCode);
        Assert.Equal("张三的请假", page.Rows.Single(row => row.Id == 500).BusinessTitle);
    }

    [Fact]
    public async Task 对象级可见性_仅发起人办理人历史办理人和抄送人可见()
    {
        await SeedScenarioAsync();
        var later = new DateTime(2026, 11, 20, 11, 0, 0, DateTimeKind.Utc);
        SeedInstance(510, 102, 8, WorkflowStatus.Waiting, later, businessTitle: "非参与人");
        SeedInstance(511, 102, 8, WorkflowStatus.Waiting, later, businessTitle: "历史办理人");
        SeedInstance(512, 102, 8, WorkflowStatus.Waiting, later, businessTitle: "抄送接收人");
        _fsql.Insert(new FlowHisTask
        {
            Id = 8201, DefinitionId = 102, InstanceId = 511, TaskId = 8200,
            Approver = "17,7", FlowStatus = WorkflowTaskStatus.Pass
        }).ExecuteAffrows();
        _fsql.Insert(new FlowCc { Id = 8301, InstanceId = 512, HisTaskId = 8300, UserId = 7 })
            .ExecuteAffrows();

        var denied = await _page.Handle(new GetFlowInstancePageQuery(FirstPage(),
            new FlowInstanceBo { Keyword = "非参与人" }, FlowInstanceScope.Running), CancellationToken.None);
        var handled = await _page.Handle(new GetFlowInstancePageQuery(FirstPage(),
            new FlowInstanceBo { Keyword = "历史办理人" }, FlowInstanceScope.Running), CancellationToken.None);
        var copied = await _page.Handle(new GetFlowInstancePageQuery(FirstPage(),
            new FlowInstanceBo { Keyword = "抄送接收人" }, FlowInstanceScope.Running), CancellationToken.None);
        var exported = await _export.Handle(new GetFlowInstanceExportQuery(
            new FlowInstanceBo { Keyword = "非参与人" }, FlowInstanceScope.Running), CancellationToken.None);

        Assert.Empty(denied.Rows);
        Assert.Equal([511L], handled.Rows.Select(row => row.Id));
        Assert.Equal([512L], copied.Rows.Select(row => row.Id));
        Assert.Empty(exported);
    }

    [Fact]
    public async Task 分页_关键字同时匹配实例业务编码与标题()
    {
        await SeedScenarioAsync();

        var byCode = await _page.Handle(new GetFlowInstancePageQuery(FirstPage(),
            new FlowInstanceBo { Keyword = "L001" }, FlowInstanceScope.Running), CancellationToken.None);
        var byTitle = await _page.Handle(new GetFlowInstancePageQuery(FirstPage(),
            new FlowInstanceBo { Keyword = "张三" }, FlowInstanceScope.Running), CancellationToken.None);

        Assert.Equal([500L], byCode.Rows.Select(row => row.Id));
        Assert.Equal([500L], byTitle.Rows.Select(row => row.Id));
    }

    [Fact]
    public async Task 分页_按表单筛选只命中实例绑定精确匹配()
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
    public async Task 表单筛选选项_只列实例在线表单且按名称排序()
    {
        await SeedScenarioAsync();
        await SeedFormAsync(9002, "overtime", "加班申请单");
        var later = new DateTime(2026, 11, 20, 10, 0, 0, DateTimeKind.Utc);
        SeedInstance(504, 100, 7, WorkflowStatus.Waiting, later, Online(9002));
        // 同表单多实例只出现一次
        SeedInstance(505, 100, 7, WorkflowStatus.Waiting, later.AddMinutes(1), Online(9001));

        var handler = new GetFlowInstanceFormOptionsQueryHandler(_fsql, _currentUser, _dataScope);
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
    public async Task 单据分页_表单筛选与对象可见性同时生效()
    {
        await SeedFormDataVisibilityScenarioAsync();

        var page = await _dataPage.Handle(new GetFlowFormDataPageQuery(9001, FirstPage(),
            new FlowFormDataQueryBo()), CancellationToken.None);

        Assert.Equal(4, page.Total);
        Assert.Equal([500L, 503L, 511L, 512L], page.Rows.Select(row => row.InstanceId).OrderBy(id => id));
        Assert.Equal("v1", page.Rows.Single(row => row.InstanceId == 500).FormVersion);
    }

    [Fact]
    public async Task 单据筛选_权限守卫不覆盖业务与时间状态创建人条件()
    {
        await SeedFormDataVisibilityScenarioAsync();
        var filter = new FlowFormDataQueryBo
        {
            Keyword = "张三",
            BusinessId = "b500",
            BusinessTitle = "请假",
            BeginTime = new DateTime(2026, 11, 20, 8, 0, 0, DateTimeKind.Utc),
            EndTime = new DateTime(2026, 11, 20, 10, 0, 0, DateTimeKind.Utc),
            CreateByIds = [7],
            Status = WorkflowStatus.Waiting
        };

        var page = await _dataPage.Handle(new GetFlowFormDataPageQuery(9001, FirstPage(), filter),
            CancellationToken.None);
        var exported = await _dataExport.Handle(new GetFlowFormDataExportQuery(9001, filter),
            CancellationToken.None);

        Assert.Equal([500L], page.Rows.Select(row => row.InstanceId));
        Assert.Single(exported.Rows);
        Assert.Contains("b500", exported.Rows[0].Select(cell => cell?.ToString()));
    }

    [Fact]
    public async Task 单据统计与导出_排除非参与人()
    {
        await SeedFormDataVisibilityScenarioAsync();

        var statistics = await _dataStatistics.Handle(new GetFlowFormDataStatisticsQuery(9001),
            CancellationToken.None);
        var denied = await _dataExport.Handle(new GetFlowFormDataExportQuery(9001,
            new FlowFormDataQueryBo { Keyword = "非参与人" }), CancellationToken.None);
        var handled = await _dataExport.Handle(new GetFlowFormDataExportQuery(9001,
            new FlowFormDataQueryBo { Keyword = "历史办理人" }), CancellationToken.None);

        Assert.Equal(4, statistics.Total);
        Assert.Equal(3, statistics.Statuses.Single(item => item.Status == WorkflowStatus.Waiting).Count);
        Assert.Equal(1, statistics.Statuses.Single(item => item.Status == WorkflowStatus.Finish).Count);
        Assert.Empty(denied.Rows);
        Assert.Single(handled.Rows);
    }

    [Fact]
    public async Task 单据详情_参与人可读且非参与人不可读()
    {
        await SeedFormDataVisibilityScenarioAsync();

        var creator = await _dataDetail.Handle(new GetFlowFormDataDetailQuery(1100), CancellationToken.None);
        var handled = await _dataDetail.Handle(new GetFlowFormDataDetailQuery(1111), CancellationToken.None);
        var copied = await _dataDetail.Handle(new GetFlowFormDataDetailQuery(1112), CancellationToken.None);

        Assert.Equal(500L, creator.InstanceId);
        Assert.Equal("张三", creator.CreateByName);
        Assert.Equal(511L, handled.InstanceId);
        Assert.Equal(512L, copied.InstanceId);
        await Assert.ThrowsAsync<DomainException>(() =>
            _dataDetail.Handle(new GetFlowFormDataDetailQuery(1110), CancellationToken.None).AsTask());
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
