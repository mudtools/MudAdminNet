using FreeSql;

using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Persistence;
using MudAdmin.Modules.Workflow.ReadModels;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 表单仓储唯一键语义（Sqlite 临时库）：
/// (form_code, version) 唯一索引拦截并发重复创建；草稿删除为物理删除，可重建同版本。
/// 版本历史查询按更新时间倒序并回填引用数。
/// </summary>
public sealed class FlowFormRepositorySqliteTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_wf_form_{Guid.NewGuid():N}.db");
    private IFreeSql _fsql = null!;
    private FlowFormRepository _repository = null!;

    public Task InitializeAsync()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .Build();
        new WorkflowEntityMappings().Configure(_fsql);
        _fsql.CodeFirst.SyncStructure<FlowForm>();
        _fsql.CodeFirst.SyncStructure<FlowDefinition>();
        _fsql.CodeFirst.SyncStructure<FlowNode>();
        _fsql.CodeFirst.SyncStructure<FlowInstance>();
        // 与 Infrastructure/Install/UniqueIndexInstaller 安装的索引一致
        _fsql.Ado.ExecuteNonQuery(
            "CREATE UNIQUE INDEX uk_flow_form_code_version ON flow_form (form_code, version)");
        _repository = new FlowFormRepository(_fsql, TimeProvider.System);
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

    private static FlowForm NewForm(long id, int publishState = FlowForm.Draft, string formCode = "leave",
        string version = "v1")
    {
        var form = FlowForm.Create(formCode, "请假表单", FlowForm.TypeInternal, null, null, version);
        form.Id = id;
        if (publishState != FlowForm.Draft)
        {
            form.SaveContent("{\"schemaVersion\":1}");
            form.Publish();
        }
        return form;
    }

    [Fact]
    public async Task 并发创建同编码同版本_仅一条成功()
    {
        await _repository.AddAsync(NewForm(1));

        await Assert.ThrowsAnyAsync<Exception>(() => _repository.AddAsync(NewForm(2)));
        Assert.Equal(1, await _fsql.Select<FlowForm>().CountAsync());
    }

    [Fact]
    public async Task 删除草稿为物理删除_可重建同版本()
    {
        await _repository.AddAsync(NewForm(1));

        Assert.Equal(1, await _repository.DeleteDraftsAsync([1]));
        Assert.Equal(0, await _fsql.Select<FlowForm>().CountAsync());

        await _repository.AddAsync(NewForm(2));
        Assert.Equal(1, await _fsql.Select<FlowForm>().CountAsync());
    }

    [Fact]
    public async Task 已发布列表只返回内置表单()
    {
        var external = FlowForm.Create("outer", "外挂表单", FlowForm.TypeExternal, "system/approve", null, "v1");
        external.Id = 10;
        external.Publish();
        await _repository.AddAsync(external);
        await _repository.AddAsync(NewForm(1, FlowForm.Published));

        var published = await _repository.GetPublishedAsync();
        Assert.Equal([1L], published.Select(form => form.Id));
    }

    [Fact]
    public async Task 引用口径_定义级与节点级合并且统计实例()
    {
        await _repository.AddAsync(NewForm(1));
        await _repository.AddAsync(NewForm(2, formCode: "leave2"));

        _fsql.Insert(new FlowDefinition
        {
            Id = 100, FlowCode = "def_level", FlowName = "定义级", Version = "1",
            IsPublish = FlowForm.Published, FormCustom = WorkflowFormRules.FormCustomY, FormPath = "1"
        }).ExecuteAffrows();
        _fsql.Insert(new FlowDefinition
        {
            Id = 101, FlowCode = "node_level", FlowName = "节点级", Version = "1",
            IsPublish = FlowForm.Published
        }).ExecuteAffrows();
        _fsql.Insert(new FlowNode
        {
            Id = 1001, DefinitionId = 101, NodeCode = "apply", NodeName = "申请",
            FormCustom = WorkflowFormRules.FormCustomY, FormPath = "1"
        }).ExecuteAffrows();
        _fsql.Insert(new FlowInstance
        {
            Id = 2001, DefinitionId = 100, BusinessId = "b1", NodeCode = "apply"
        }).ExecuteAffrows();

        var references = await _repository.GetReferencesAsync(1);
        Assert.True(references.HasPublishedReference);
        Assert.True(references.HasInstanceReference);
        Assert.Equal(1, references.InstanceCount);
        Assert.Equal([100L, 101L], references.Definitions.Select(item => item.DefinitionId));
        Assert.Equal(["apply"], references.Definitions.Single(item => item.DefinitionId == 101).NodeCodes);

        var unused = await _repository.GetReferencesAsync(2);
        Assert.False(unused.HasPublishedReference);
        Assert.False(unused.HasInstanceReference);
        Assert.Empty(unused.Definitions);
    }

    [Fact]
    public async Task 删除草稿不影响已发布同编码版本()
    {
        await _repository.AddAsync(NewForm(1));
        var published = FlowForm.Create("leave", "请假表单", FlowForm.TypeInternal, null, null, "v2");
        published.Id = 2;
        published.SaveContent("{\"schemaVersion\":1}");
        published.Publish();
        await _repository.AddAsync(published);

        Assert.Equal(1, await _repository.DeleteDraftsAsync([1, 2]));
        var remain = await _fsql.Select<FlowForm>().ToListAsync();
        Assert.Single(remain);
        Assert.Equal("v2", remain[0].Version);
        Assert.Equal(FlowForm.Published, remain[0].IsPublish);
    }

    [Fact]
    public async Task 版本历史_按更新时间倒序并回填引用数()
    {
        var v1 = NewForm(1);
        v1.UpdateTime = new DateTime(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc);
        var v2 = NewForm(2, version: "v2");
        v2.FormName = "请假表单V2";
        v2.UpdateTime = new DateTime(2026, 2, 1, 8, 0, 0, DateTimeKind.Utc);
        var other = NewForm(3, formCode: "overtime");
        await _repository.AddAsync(v1);
        await _repository.AddAsync(v2);
        await _repository.AddAsync(other);

        _fsql.Insert(new FlowDefinition
        {
            Id = 100, FlowCode = "leave_def", FlowName = "请假流程", Version = "1",
            IsPublish = FlowForm.Published, FormCustom = WorkflowFormRules.FormCustomY, FormPath = "2"
        }).ExecuteAffrows();

        var versions = await new GetFlowFormVersionHistoryQueryHandler(_repository)
            .Handle(new GetFlowFormVersionHistoryQuery(1), CancellationToken.None);

        Assert.Equal([2L, 1L], versions.Select(item => item.Id));
        Assert.Equal(["请假表单V2", "请假表单"], versions.Select(item => item.FormName));
        Assert.Equal([1, 0], versions.Select(item => item.ReferenceCount));
    }

    [Fact]
    public async Task 版本历史_表单不存在应报业务异常()
    {
        var handler = new GetFlowFormVersionHistoryQueryHandler(_repository);

        await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new GetFlowFormVersionHistoryQuery(999), CancellationToken.None));
    }
}
