using FreeSql;
using FreeSql.Aop;

using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.Modules.Workflow.Persistence;
using MudAdmin.Modules.Workflow.ReadModels;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 版本升级向导（Sqlite 临时库）：引用影响面预览；有实例定义复制新版本并改绑（旧版本/旧实例不动），
/// 无实例定义原地改绑；目标版本必须同编码且已发布。
/// </summary>
public sealed class FlowFormUpgradeSqliteTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_wf_upgrade_{Guid.NewGuid():N}.db");
    private long _idSeed = 10000;
    private IFreeSql _fsql = null!;
    private FlowFormRepository _forms = null!;
    private FlowDefinitionRepository _definitions = null!;
    private GetFlowFormUpgradePreviewQueryHandler _preview = null!;
    private ApplyFlowFormUpgradeCommandHandler _apply = null!;

    public Task InitializeAsync()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .Build();
        new WorkflowEntityMappings().Configure(_fsql);
        // 生产由 FreeSqlConfigurator 的雪花 AOP 填充主键；测试用递增序号替代
        _fsql.Aop.AuditValue += (_, e) =>
        {
            if (e.AuditValueType is AuditValueType.Insert or AuditValueType.InsertOrUpdate
                && e.Column.Attribute?.IsPrimary == true
                && e.Property.PropertyType == typeof(long)
                && e.Value is 0L)
            {
                e.Value = Interlocked.Increment(ref _idSeed);
            }
        };
        _fsql.CodeFirst.SyncStructure<FlowForm>();
        _fsql.CodeFirst.SyncStructure<FlowDefinition>();
        _fsql.CodeFirst.SyncStructure<FlowNode>();
        _fsql.CodeFirst.SyncStructure<FlowSkip>();
        _fsql.CodeFirst.SyncStructure<FlowInstance>();
        _forms = new FlowFormRepository(_fsql, TimeProvider.System);
        _definitions = new FlowDefinitionRepository(_fsql, TimeProvider.System);
        _preview = new GetFlowFormUpgradePreviewQueryHandler(_forms, _definitions);
        _apply = new ApplyFlowFormUpgradeCommandHandler(_forms, _definitions);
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

    private async Task SeedFormAsync(long id, string formCode, string version, bool publish = true)
    {
        var form = FlowForm.Create(formCode, $"表单{version}", FlowForm.TypeInternal, null, null, version);
        form.Id = id;
        if (publish)
        {
            form.SaveContent("{\"schemaVersion\":1}");
            form.Publish();
        }
        await _forms.AddAsync(form);
    }

    private async Task SeedDefinitionAsync(long id, string flowCode, string version, bool publish,
        string? definitionFormPath, string? nodeFormPath, long[] nodeIds, long[] skipIds)
    {
        _fsql.Insert(new FlowDefinition
        {
            Id = id,
            FlowCode = flowCode,
            FlowName = $"{flowCode}流程",
            Version = version,
            IsPublish = publish ? WorkflowPublishStatus.Published : WorkflowPublishStatus.Unpublished,
            FormCustom = definitionFormPath is null ? null : WorkflowFormRules.FormCustomY,
            FormPath = definitionFormPath
        }).ExecuteAffrows();
        _fsql.Insert(new List<FlowNode>
        {
            new()
            {
                Id = nodeIds[0], DefinitionId = id, NodeType = WorkflowNodeType.Start,
                NodeCode = "start", NodeName = "开始", NodeRatio = "0"
            },
            new()
            {
                Id = nodeIds[1], DefinitionId = id, NodeType = WorkflowNodeType.Between,
                NodeCode = "apply", NodeName = "申请", NodeRatio = "0",
                FormCustom = nodeFormPath is null ? null : WorkflowFormRules.FormCustomY,
                FormPath = nodeFormPath
            },
            new()
            {
                Id = nodeIds[2], DefinitionId = id, NodeType = WorkflowNodeType.End,
                NodeCode = "end", NodeName = "结束", NodeRatio = "0"
            }
        }).ExecuteAffrows();
        _fsql.Insert(new List<FlowSkip>
        {
            new()
            {
                Id = skipIds[0], DefinitionId = id, NowNodeCode = "start",
                NextNodeCode = "apply", SkipType = WorkflowSkipType.Pass
            },
            new()
            {
                Id = skipIds[1], DefinitionId = id, NowNodeCode = "apply",
                NextNodeCode = "end", SkipType = WorkflowSkipType.Pass
            }
        }).ExecuteAffrows();
    }

    /// <summary>源表单 v1 + 已发布目标 v2 + 草稿 v3；定义 A（定义级绑定、有实例）与定义 B（节点级绑定、无实例）</summary>
    private async Task SeedScenarioAsync()
    {
        await SeedFormAsync(1, "leave", "v1");
        await SeedFormAsync(2, "leave", "v2");
        await SeedFormAsync(3, "leave", "v3", publish: false);
        await SeedDefinitionAsync(100, "leave_def", "1", publish: true,
            definitionFormPath: "1", nodeFormPath: null, nodeIds: [1100, 1101, 1102], skipIds: [1300, 1301]);
        await SeedDefinitionAsync(101, "leave_def2", "1", publish: false,
            definitionFormPath: null, nodeFormPath: "1", nodeIds: [1200, 1201, 1202], skipIds: [1310, 1311]);
        _fsql.Insert(new FlowInstance
        {
            Id = 500, DefinitionId = 100, BusinessId = "b1", NodeCode = "apply"
        }).ExecuteAffrows();
    }

    [Fact]
    public async Task 预览_列出引用定义与实例数_并给出同编码已发布目标()
    {
        await SeedScenarioAsync();

        var preview = await _preview.Handle(new GetFlowFormUpgradePreviewQuery(1), CancellationToken.None);

        Assert.Equal("leave", preview.FormCode);
        Assert.Equal([2L], preview.Targets.Select(item => item.Id));
        Assert.Equal([100L, 101L], preview.Definitions.Select(item => item.DefinitionId));
        var withInstance = preview.Definitions.Single(item => item.DefinitionId == 100);
        Assert.Equal(1, withInstance.InstanceCount);
        Assert.Equal(FlowFormUpgradeStrategies.Copy, withInstance.Strategy);
        Assert.Empty(withInstance.NodeCodes);
        var withoutInstance = preview.Definitions.Single(item => item.DefinitionId == 101);
        Assert.Equal(0, withoutInstance.InstanceCount);
        Assert.Equal(FlowFormUpgradeStrategies.InPlace, withoutInstance.Strategy);
        Assert.Equal(["apply"], withoutInstance.NodeCodes);
    }

    [Fact]
    public async Task 升级_有实例复制新版本_无实例原地改绑_旧实例仍绑定旧定义()
    {
        await SeedScenarioAsync();

        var result = await _apply.Handle(new ApplyFlowFormUpgradeCommand(1,
            new FlowFormUpgradeApplyBo { TargetFormId = 2 }), CancellationToken.None);

        var copied = result.Results.Single(item => item.SourceDefinitionId == 100);
        Assert.Equal(FlowFormUpgradeStrategies.Copy, copied.Mode);
        Assert.NotEqual(100, copied.DefinitionId);
        Assert.Equal("2", copied.Version);
        Assert.Equal(WorkflowPublishStatus.Unpublished, copied.IsPublish);
        var inPlace = result.Results.Single(item => item.SourceDefinitionId == 101);
        Assert.Equal(FlowFormUpgradeStrategies.InPlace, inPlace.Mode);
        Assert.Equal(101, inPlace.DefinitionId);

        var oldDefinition = await _definitions.GetAsync(100);
        Assert.Equal("1", oldDefinition!.FormPath);
        var newDefinition = await _definitions.GetAsync(copied.DefinitionId);
        Assert.Equal("2", newDefinition!.FormPath);
        var reboundNode = await _fsql.Select<FlowNode>().Where(a => a.Id == 1201).FirstAsync();
        Assert.Equal("2", reboundNode.FormPath);
        var copiedNodes = await _definitions.GetNodesAsync(copied.DefinitionId);
        Assert.Equal(3, copiedNodes.Count);
        var instance = await _fsql.Select<FlowInstance>().Where(a => a.Id == 500).FirstAsync();
        Assert.Equal(100, instance.DefinitionId);
    }

    [Fact]
    public async Task 升级_目标未发布应拒绝()
    {
        await SeedScenarioAsync();

        var ex = await Assert.ThrowsAsync<ServiceException>(async () => await _apply.Handle(
            new ApplyFlowFormUpgradeCommand(1, new FlowFormUpgradeApplyBo { TargetFormId = 3 }),
            CancellationToken.None));
        Assert.Contains("已发布", ex.Message);
    }

    [Fact]
    public async Task 升级_目标编码不一致应拒绝()
    {
        await SeedScenarioAsync();
        await SeedFormAsync(4, "overtime", "v1");

        var ex = await Assert.ThrowsAsync<ServiceException>(async () => await _apply.Handle(
            new ApplyFlowFormUpgradeCommand(1, new FlowFormUpgradeApplyBo { TargetFormId = 4 }),
            CancellationToken.None));
        Assert.Contains("编码不一致", ex.Message);
    }

    [Fact]
    public async Task 升级_目标不能是当前表单()
    {
        await SeedScenarioAsync();

        var ex = await Assert.ThrowsAsync<ServiceException>(async () => await _apply.Handle(
            new ApplyFlowFormUpgradeCommand(1, new FlowFormUpgradeApplyBo { TargetFormId = 1 }),
            CancellationToken.None));
        Assert.Contains("不能", ex.Message);
    }

    [Fact]
    public async Task 升级_无引用表单应拒绝()
    {
        await SeedScenarioAsync();
        await SeedFormAsync(5, "lonely", "v1");
        await SeedFormAsync(6, "lonely", "v2");

        var ex = await Assert.ThrowsAsync<ServiceException>(async () => await _apply.Handle(
            new ApplyFlowFormUpgradeCommand(5, new FlowFormUpgradeApplyBo { TargetFormId = 6 }),
            CancellationToken.None));
        Assert.Contains("没有被流程定义引用", ex.Message);
    }
}
