using FreeSql;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Persistence;
using MudAdmin.Modules.Workflow.ReadModels;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Exceptions;
using NSubstitute;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 表单仓储语义（Sqlite 临时库）：表头 form_code 唯一、版本 (form_id, version) 唯一；
/// 草稿删除为物理删除（版本行随表头删除，可重建同编码）；版本历史按更新时间倒序。
/// </summary>
public sealed class FlowFormRepositorySqliteTests : IAsyncLifetime
{
    private const string ValidRule = "{\"schemaVersion\":1,\"rule\":[]}";

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_wf_form_{Guid.NewGuid():N}.db");
    private IFreeSql _fsql = null!;
    private FlowFormRepository _repository = null!;

private static readonly Lazy<string> SchemaTemplatePath = new(() => SqliteSchemaTemplate.Get(
"flow_form_repository",
fsql =>
{
new WorkflowEntityMappings().Apply(fsql);
fsql.CodeFirst.SyncStructure<FlowForm>();
fsql.CodeFirst.SyncStructure<FlowFormVersionRecord>();
fsql.CodeFirst.SyncStructure<FlowDefinition>();
fsql.CodeFirst.SyncStructure<FlowNode>();
fsql.CodeFirst.SyncStructure<FlowSkip>();
fsql.CodeFirst.SyncStructure<FlowInstance>();
// 与 Infrastructure/Install/UniqueIndexInstaller 安装的索引一致
fsql.Ado.ExecuteNonQuery("CREATE UNIQUE INDEX uk_flow_form_code ON flow_form (form_code)");
fsql.Ado.ExecuteNonQuery(
"CREATE UNIQUE INDEX uk_flow_form_version ON flow_form_version (form_id, version)");
}));

public Task InitializeAsync()
{
File.Copy(SchemaTemplatePath.Value, _dbPath, overwrite: true);
_fsql = new FreeSqlBuilder()
.UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
.Build();
new WorkflowEntityMappings().Apply(_fsql);
_repository = new FlowFormRepository(_fsql, TimeProvider.System, Substitute.For<ITransactionState>());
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

    private static FlowForm NewHeader(long id, string formCode = "leave", int formType = FlowForm.TypeInternal,
        long? currentVersionId = null)
    {
        var form = FlowForm.Create(formCode, "请假表单", formType,
            formType == FlowForm.TypeBusiness ? "/business/leave" : null, null);
        form.Id = id;
        form.CurrentVersionId = currentVersionId;
        return form;
    }

    private static FlowFormVersionRecord NewVersion(long id, long formId, int version,
        int publishState = FlowFormVersionRecord.Draft)
    {
        var record = FlowFormVersionRecord.CreateDraft(formId, version, ValidRule);
        record.Id = id;
        record.IsPublish = publishState;
        return record;
    }

    private static (FlowForm Form, FlowFormVersionRecord Version) NewDraft(long formId, long versionId,
        string formCode = "leave", int version = 1)
        => (NewHeader(formId, formCode), NewVersion(versionId, formId, version));

    private static (FlowForm Form, FlowFormVersionRecord Version) NewPublished(long formId, long versionId,
        string formCode = "leave", int version = 1, int formType = FlowForm.TypeInternal)
    {
        var version1 = NewVersion(versionId, formId, version, FlowFormVersionRecord.Published);
        var form = NewHeader(formId, formCode, formType, versionId);
        form.IsPublish = FlowForm.Published;
        form.UpdateTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        return (form, version1);
    }

    [Fact]
    public async Task 按发布定义发起_只返回表单当前发布版本而非较新草稿()
    {
        var (form, version) = NewPublished(1, 1001);
        await _repository.AddAsync(form, version);
        var draft = NewVersion(1002, 1, 2);
        draft.FormContent = "{\"schemaVersion\":1,\"rule\":[{\"field\":\"draft\"}]}";
        await _fsql.Insert(draft).ExecuteAffrowsAsync();
        _fsql.Insert(new FlowDefinition
        {
            Id = 10, FlowCode = "leave", FlowName = "请假", Version = "1",
            IsPublish = WorkflowPublishStatus.Published,
            ActivityStatus = WorkflowActivityStatus.Active
        }).ExecuteAffrows();
        _fsql.Insert(new List<FlowNode>
        {
            new() { Id = 11, DefinitionId = 10, NodeCode = "start", NodeType = WorkflowNodeType.Start },
            new() { Id = 12, DefinitionId = 10, NodeCode = "apply", NodeType = WorkflowNodeType.Between,
                FormBinding = WorkflowFormBinding.Online(1, 1001).ToStorageJson() },
            new() { Id = 13, DefinitionId = 10, NodeCode = "end", NodeType = WorkflowNodeType.End }
        }).ExecuteAffrows();
        _fsql.Insert(new List<FlowSkip>
        {
            new() { Id = 101, DefinitionId = 10, NowNodeCode = "start", NextNodeCode = "apply", SkipType = "PASS" },
            new() { Id = 102, DefinitionId = 10, NowNodeCode = "apply", NextNodeCode = "end", SkipType = "PASS" }
        }).ExecuteAffrows();

        var handler = new GetStartableDefinitionFormQueryHandler(_fsql, _repository,
            Substitute.For<IWorkflowStartAuthorizer>());
        var result = await handler.Handle(new GetStartableDefinitionFormQuery(10), CancellationToken.None);

        Assert.Equal("v1", result.Version);
        Assert.Equal(version.FormContent, result.FormContent);
        Assert.DoesNotContain("draft", result.FormContent);
        // 用户可纠正的引用拒绝走领域异常（601），不是系统故障（500）
        await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new GetStartableDefinitionFormQuery(999), CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task 并发创建同编码_仅一条成功()
    {
        var (form, version) = NewDraft(1, 1001);
        await _repository.AddAsync(form, version);

        var (duplicate, duplicateVersion) = NewDraft(2, 1002);
        await Assert.ThrowsAnyAsync<Exception>(() => _repository.AddAsync(duplicate, duplicateVersion));
        Assert.Equal(1, await _fsql.Select<FlowForm>().CountAsync());
        Assert.Equal(1, await _fsql.Select<FlowFormVersionRecord>().CountAsync());
    }

    [Fact]
    public async Task 删除草稿为物理删除_版本行同时清理且可重建同编码()
    {
        var (form, version) = NewDraft(1, 1001);
        await _repository.AddAsync(form, version);

        Assert.Equal(1, await _repository.DeleteDraftsAsync([1]));
        Assert.Equal(0, await _fsql.Select<FlowForm>().CountAsync());
        Assert.Equal(0, await _fsql.Select<FlowFormVersionRecord>().CountAsync());

        var (rebuilt, rebuiltVersion) = NewDraft(2, 1002);
        await _repository.AddAsync(rebuilt, rebuiltVersion);
        Assert.Equal(1, await _fsql.Select<FlowForm>().CountAsync());
    }

    [Fact]
    public async Task 已发布列表只返回内置表单()
    {
        var (business, businessVersion) = NewPublished(10, 1010, "outer", formType: FlowForm.TypeBusiness);
        await _repository.AddAsync(business, businessVersion);
        var (internalForm, internalVersion) = NewPublished(1, 1001);
        await _repository.AddAsync(internalForm, internalVersion);

        var published = await _repository.GetPublishedAsync();
        Assert.Equal([1L], published.Select(form => form.Id));
    }

    [Fact]
    public async Task 发布新版本_旧发布版本失效且表头固定当前版本()
    {
        var (form, current) = NewPublished(1, 1001);
        await _repository.AddAsync(form, current);
        var draft = NewVersion(1002, 1, 2);
        await _repository.AddVersionAsync(draft);

        var expected = new FlowFormPublishExpected(form.IsPublish, form.CurrentVersionId, form.UpdateTime);
        draft.Publish(DateTime.UtcNow);
        form.MarkPublished(draft.Id);
        Assert.True(await _repository.PublishAsync(form, draft, expected));

        var versions = await _repository.GetVersionsAsync(1);
        Assert.Equal(FlowFormVersionRecord.Invalid,
            versions.Single(item => item.Id == 1001).IsPublish);
        Assert.Equal(FlowFormVersionRecord.Published,
            versions.Single(item => item.Id == 1002).IsPublish);
        var updated = await _repository.GetAsync(1);
        Assert.Equal(FlowForm.Published, updated!.IsPublish);
        Assert.Equal(1002, updated.CurrentVersionId);
    }

    [Fact]
    public async Task 发布新版本_表头快照过期应拒绝()
    {
        var (form, current) = NewPublished(1, 1001);
        await _repository.AddAsync(form, current);
        var draft = NewVersion(1002, 1, 2);
        await _repository.AddVersionAsync(draft);
        var expected = new FlowFormPublishExpected(form.IsPublish, form.CurrentVersionId, form.UpdateTime);

        _fsql.Update<FlowForm>()
            .Set(a => a.UpdateTime, expected.UpdateTime!.Value.AddSeconds(1))
            .Where(a => a.Id == form.Id)
            .ExecuteAffrows();
        draft.Publish(DateTime.UtcNow);
        form.MarkPublished(draft.Id);

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            _repository.PublishAsync(form, draft, expected));
        var persisted = await _repository.GetAsync(1);
        Assert.Equal(1001, persisted!.CurrentVersionId);
        Assert.Equal(FlowForm.Published, persisted.IsPublish);
    }

    [Fact]
    public async Task 删除草稿版本_已发布表头与当前版本保留()
    {
        var (form, current) = NewPublished(1, 1001);
        await _repository.AddAsync(form, current);
        await _repository.AddVersionAsync(NewVersion(1002, 1, 2));

        Assert.Equal(1, await _repository.DeleteDraftVersionsAsync(1));

        var versions = await _repository.GetVersionsAsync(1);
        Assert.Equal([1001L], versions.Select(item => item.Id));
        var remain = await _repository.GetAsync(1);
        Assert.Equal(FlowForm.Published, remain!.IsPublish);
        Assert.Equal(1001, remain.CurrentVersionId);
    }

    [Fact]
    public async Task 引用口径_节点绑定合并且统计实例()
    {
        var (form1, version1) = NewDraft(1, 1001);
        var (form2, version2) = NewDraft(2, 1002, "leave2");
        await _repository.AddAsync(form1, version1);
        await _repository.AddAsync(form2, version2);

        _fsql.Insert(new FlowDefinition
        {
            Id = 100, FlowCode = "def_level", FlowName = "定义级", Version = "1",
            IsPublish = FlowForm.Published
        }).ExecuteAffrows();
        _fsql.Insert(new FlowDefinition
        {
            Id = 101, FlowCode = "node_level", FlowName = "节点级", Version = "1",
            IsPublish = FlowForm.Published
        }).ExecuteAffrows();
        // 定义级默认绑定同样落在申请人节点上（一表一义：绑定只存节点）
        _fsql.Insert(new FlowNode
        {
            Id = 1000, DefinitionId = 100, NodeCode = "apply", NodeName = "申请",
            FormBinding = Online(1)
        }).ExecuteAffrows();
        _fsql.Insert(new FlowNode
        {
            Id = 1001, DefinitionId = 101, NodeCode = "apply", NodeName = "申请",
            FormBinding = Online(1)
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
    public async Task 版本历史_按更新时间倒序并回填表头引用数()
    {
        var (form, v1) = NewDraft(1, 1001);
        v1.UpdateTime = new DateTime(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc);
        var v2 = NewVersion(1002, 1, 2);
        v2.UpdateTime = new DateTime(2026, 2, 1, 8, 0, 0, DateTimeKind.Utc);
        await _repository.AddAsync(form, v1);
        await _repository.AddVersionAsync(v2);
        var (other, otherVersion) = NewDraft(2, 1003, "overtime");
        await _repository.AddAsync(other, otherVersion);

        _fsql.Insert(new FlowDefinition
        {
            Id = 100, FlowCode = "leave_def", FlowName = "请假流程", Version = "1",
            IsPublish = FlowForm.Published
        }).ExecuteAffrows();
        _fsql.Insert(new FlowNode
        {
            Id = 1001, DefinitionId = 100, NodeCode = "apply", NodeName = "申请",
            FormBinding = Online(1)
        }).ExecuteAffrows();

        var versions = await new GetFlowFormVersionHistoryQueryHandler(_repository)
            .Handle(new GetFlowFormVersionHistoryQuery(1), CancellationToken.None);

        Assert.Equal([1002L, 1001L], versions.Select(item => item.Id));
        Assert.Equal(["v2", "v1"], versions.Select(item => item.Version));
        Assert.Equal(["请假表单", "请假表单"], versions.Select(item => item.FormName));
        // 绑定点指向表头，版本行的引用数为表头口径
        Assert.Equal([1, 1], versions.Select(item => item.ReferenceCount));
    }

    [Fact]
    public async Task 版本历史_表单不存在应报业务异常()
    {
        var handler = new GetFlowFormVersionHistoryQueryHandler(_repository);

        await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new GetFlowFormVersionHistoryQuery(999), CancellationToken.None));
    }

    private static string Online(long formId)
        => WorkflowFormBinding.Online(formId, 1001).ToStorageJson()!;
}
