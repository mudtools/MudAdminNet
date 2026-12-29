using FreeSql;
using Microsoft.Extensions.DependencyInjection;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 前后端链路修复的回归用例（按钮权限兜底、表单分流回退、实例当前待办 id）。
/// 与主链路用例共用同一套 Sqlite 夹具（同一份种子流程图）。
/// </summary>
public sealed partial class FlowEngineSqliteTests
{
    private static readonly string[] BackButtonPermissions = ["back"];

    // ── 审批按钮权限默认兜底 ────────────────────────────────────────

    [Fact]
    public async Task W01_节点未配置按钮权限_应回退设计器默认集()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var handler = scope.ServiceProvider
            .GetRequiredService<Mediator.IQueryHandler<GetFlowTaskQuery, FlowTaskVo?>>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "W0101",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        await fsql.Update<FlowInstance>()
            .Set(a => a.CreateBy, Initiator)
            .Where(a => a.Id == instanceId)
            .ExecuteAffrowsAsync();

        // 种子节点 apply 的 ext 为 null（等价 MIMIC 新建节点：设计器不写 ext）
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        var vo = await handler.Handle(new GetFlowTaskQuery(applyTask.Id), default);

        Assert.NotNull(vo);
        Assert.Equal(WorkflowConstants.DefaultButtonPermissions.ToArray(), vo!.ButtonList!.ToArray());
        // 加签/转办/委托/弹窗选人属节点可选增强，不得随默认集放开
        Assert.DoesNotContain("addSign", vo.ButtonList!);
        Assert.DoesNotContain("transfer", vo.ButtonList!);
        Assert.DoesNotContain("pop", vo.ButtonList!);
    }

    [Fact]
    public async Task W01_节点配置按钮权限_应以配置为准()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var handler = scope.ServiceProvider
            .GetRequiredService<Mediator.IQueryHandler<GetFlowTaskQuery, FlowTaskVo?>>();

        // 只留「退回」，刻意关掉抄送/终止/附件
        await fsql.Update<FlowNode>()
            .Set(a => a.Ext, "[{\"code\":\"ButtonPermissionEnum\",\"value\":\"back\"}]")
            .Where(a => a.Id == 11)
            .ExecuteAffrowsAsync();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "W0102",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        await fsql.Update<FlowInstance>()
            .Set(a => a.CreateBy, Initiator)
            .Where(a => a.Id == instanceId)
            .ExecuteAffrowsAsync();

        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        var vo = await handler.Handle(new GetFlowTaskQuery(applyTask.Id), default);

        Assert.NotNull(vo);
        var buttonList = vo.ButtonList;
        Assert.NotNull(buttonList);
        Assert.Equal(BackButtonPermissions, buttonList.ToArray());
    }

    [Fact]
    public async Task W01_配置空按钮权限_与未配置等价回退默认集()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var handler = scope.ServiceProvider
            .GetRequiredService<Mediator.IQueryHandler<GetFlowTaskQuery, FlowTaskVo?>>();

        // 设计器序列化与后端 ParseExt 都会丢弃空值，"刻意全关"无法表达：
        // 空串等价未配置，语义固定为回退默认集（避免出现无法关闭任何按钮的盲区）
        await fsql.Update<FlowNode>()
            .Set(a => a.Ext, "[{\"code\":\"ButtonPermissionEnum\",\"value\":\"\"}]")
            .Where(a => a.Id == 11)
            .ExecuteAffrowsAsync();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "W0103",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        await fsql.Update<FlowInstance>()
            .Set(a => a.CreateBy, Initiator)
            .Where(a => a.Id == instanceId)
            .ExecuteAffrowsAsync();

        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        var vo = await handler.Handle(new GetFlowTaskQuery(applyTask.Id), default);

        Assert.Equal(WorkflowConstants.DefaultButtonPermissions.ToArray(), vo!.ButtonList!.ToArray());
    }

    [Fact]
    public async Task W01_设计器默认勾选按钮应与运行期默认集同源()
    {
        using var scope = _provider!.CreateScope();
        var handler = scope.ServiceProvider
            .GetRequiredService<Mediator.IQueryHandler<GetNodeExtQuery, IReadOnlyList<NodeExtVo>>>();

        var tabs = await handler.Handle(new GetNodeExtQuery(), default);
        var buttonExt = tabs
            .SelectMany(tab => tab.Childs)
            .Single(child => child.Code == WorkflowConstants.ExtButtonPermission);

        var dict = buttonExt.Dict;
        Assert.NotNull(dict);
        var selected = dict
            .Where(item => item.Selected)
            .Select(item => item.Value)
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(
            WorkflowConstants.DefaultButtonPermissions.OrderBy(value => value, StringComparer.Ordinal),
            selected);
    }

    // ── 业务表单分流：申请人节点绑定快照到实例与待办 ─────────────────

    [Fact]
    public async Task W05_任务详情_申请人节点绑定的表单应快照到待办()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var handler = scope.ServiceProvider
            .GetRequiredService<Mediator.IQueryHandler<GetFlowTaskQuery, FlowTaskVo?>>();

        // 定义级默认绑定落在申请人节点（在线表单 123），发起时快照到实例与任务行
        fsql.Insert(new FlowForm
        {
            Id = 123, FormCode = "f_w05", FormName = "申请人节点表单", IsPublish = FlowForm.Published,
            FormType = FlowForm.TypeInternal, CurrentVersionId = 124
        }).ExecuteAffrows();
        fsql.Insert(new FlowFormVersionRecord
        {
            Id = 124, FormId = 123, Version = 1, IsPublish = FlowFormVersionRecord.Published,
            FormContent = "{\"schemaVersion\":1,\"rule\":[]}"
        }).ExecuteAffrows();
        await fsql.Update<FlowNode>()
            .Set(a => a.FormBinding,
                WorkflowFormBinding.Online(123, 124).ToStorageJson())
            .Where(a => a.DefinitionId == DefinitionId && a.NodeCode == "apply")
            .ExecuteAffrowsAsync();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await StartFormFlowAsync(engine, fsql, "W0501", DefinitionId);
        await fsql.Update<FlowInstance>()
            .Set(a => a.CreateBy, Initiator)
            .Where(a => a.Id == instanceId)
            .ExecuteAffrowsAsync();

        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        var detail = await handler.Handle(new GetFlowTaskQuery(applyTask.Id), default);
        Assert.Equal("Y", detail!.FormCustom);
        Assert.Equal("123", detail.FormPath);

        // 列表投影同口径（否则「我的待办」点进去前后不一致）
        var waitPage = scope.ServiceProvider
            .GetRequiredService<Mediator.IQueryHandler<GetFlowTaskWaitPageQuery, PageResult<FlowTaskVo>>>();
        var page = await waitPage.Handle(
            new GetFlowTaskWaitPageQuery(new PageQuery { PageNum = 1, PageSize = 20 },
                new FlowTaskBo { InstanceId = instanceId }, false), default);
        var row = Assert.Single(page.Rows);
        Assert.Equal("Y", row.FormCustom);
        Assert.Equal("123", row.FormPath);
    }

    // ── 实例当前待办 id（「我发起的」催办载体） ──────────────────────

    [Fact]
    public async Task W07_我发起的_运行态实例应回填当前待办任务id()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var instancePage = scope.ServiceProvider
            .GetRequiredService<Mediator.IQueryHandler<GetFlowInstancePageQuery, PageResult<FlowInstanceVo>>>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "W0701",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        await fsql.Update<FlowInstance>()
            .Set(a => a.CreateBy, Initiator)
            .Where(a => a.Id == instanceId)
            .ExecuteAffrowsAsync();
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");

        var page = await instancePage.Handle(
            new GetFlowInstancePageQuery(new PageQuery { PageNum = 1, PageSize = 20 }, new FlowInstanceBo(),
                FlowInstanceScope.Current), default);
        var row = Assert.Single(page.Rows);
        Assert.NotNull(row.CurrentTaskIds);
        Assert.Equal(new[] { applyTask.Id }, row.CurrentTaskIds!);
    }

    [Fact]
    public async Task W07_我发起的_已结束实例不应回填当前待办任务id()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var instancePage = scope.ServiceProvider
            .GetRequiredService<Mediator.IQueryHandler<GetFlowInstancePageQuery, PageResult<FlowInstanceVo>>>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "W0702",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);

        // 直接置为已作废：结束态即便残留任务行也不回填（页面按 flowStatus 判定可催办）
        await fsql.Update<FlowInstance>()
            .Set(a => a.CreateBy, Initiator)
            .Set(a => a.FlowStatus, WorkflowStatus.Invalid)
            .Where(a => a.Id == instanceId)
            .ExecuteAffrowsAsync();

        var page = await instancePage.Handle(
            new GetFlowInstancePageQuery(new PageQuery { PageNum = 1, PageSize = 20 }, new FlowInstanceBo(),
                FlowInstanceScope.Current), default);
        var row = Assert.Single(page.Rows);
        Assert.Null(row.CurrentTaskIds);
    }
}
