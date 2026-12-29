using FreeSql;
using Microsoft.Extensions.DependencyInjection;
using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;
using System.Globalization;
using System.Text.Json;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 子流程：父节点启动子实例并挂起令牌 → 子实例办结 → 输出映射回写并恢复父流程；
/// 父流程作废/删除时级联终止/清理子实例；引用成环与深度上限在保存期与运行期双重拦截。
/// </summary>
public sealed partial class FlowEngineSqliteTests
{
    private const long SubParentDefinitionId = 30;
    private const long SubChildDefinitionId = 31;
    private const long SubSelfDefinitionId = 32;
    private const long SubApprover = 110;
    private const long SubChildApprover = 111;

    /// <summary>子流程父流程：start → apply → sub(子流程节点) → after(110) → end</summary>
    private static void SeedSubProcessDefinitions(IFreeSql raw)
    {
        raw.Insert(new FlowDefinition
        {
            Id = SubParentDefinitionId,
            FlowCode = "demo_sub_parent",
            FlowName = "子流程父流程",
            ModelValue = "MIMIC",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published,
            ActivityStatus = WorkflowActivityStatus.Active,
            CreateBy = Initiator
        }).ExecuteAffrows();
        raw.Insert(new List<FlowNode>
        {
            new() { Id = 600, DefinitionId = SubParentDefinitionId, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new()
            {
                Id = 601, DefinitionId = SubParentDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "apply",
                NodeName = "申请人", NodeRatio = "0", PermissionFlag = "${initiator}"
            },
            new()
            {
                Id = 602, DefinitionId = SubParentDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "sub",
                NodeName = "请假子流程", NodeRatio = "0",
                Ext = SubProcessExt("demo_sub_child", "leaveDays=leaveDays,leaveType=leaveType", "parentResult=result")
            },
            new()
            {
                Id = 603, DefinitionId = SubParentDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "after",
                NodeName = "归档审批", NodeRatio = "0", PermissionFlag = SubApprover.ToString(CultureInfo.InvariantCulture)
            },
            new() { Id = 604, DefinitionId = SubParentDefinitionId, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        raw.Insert(new List<FlowSkip>
        {
            new() { Id = 610, DefinitionId = SubParentDefinitionId, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 611, DefinitionId = SubParentDefinitionId, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "sub", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 612, DefinitionId = SubParentDefinitionId, NowNodeCode = "sub", NowNodeType = 1, NextNodeCode = "after", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 613, DefinitionId = SubParentDefinitionId, NowNodeCode = "after", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();

        // 子流程：start → apply → check(111) → end（申请人节点只承担发起人语义，不生成待办）
        raw.Insert(new FlowDefinition
        {
            Id = SubChildDefinitionId,
            FlowCode = "demo_sub_child",
            FlowName = "子流程请假",
            ModelValue = "MIMIC",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published,
            ActivityStatus = WorkflowActivityStatus.Active,
            CreateBy = Initiator
        }).ExecuteAffrows();
        raw.Insert(new List<FlowNode>
        {
            new() { Id = 620, DefinitionId = SubChildDefinitionId, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new()
            {
                Id = 621, DefinitionId = SubChildDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "apply",
                NodeName = "申请人", NodeRatio = "0", PermissionFlag = "${initiator}"
            },
            new()
            {
                Id = 622, DefinitionId = SubChildDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "check",
                NodeName = "子流程审批", NodeRatio = "0", PermissionFlag = SubChildApprover.ToString(CultureInfo.InvariantCulture)
            },
            new() { Id = 623, DefinitionId = SubChildDefinitionId, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        raw.Insert(new List<FlowSkip>
        {
            new() { Id = 630, DefinitionId = SubChildDefinitionId, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 631, DefinitionId = SubChildDefinitionId, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "check", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 632, DefinitionId = SubChildDefinitionId, NowNodeCode = "check", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();

        // 自引用定义（保存期应被环检测拒绝）
        raw.Insert(new FlowDefinition
        {
            Id = SubSelfDefinitionId,
            FlowCode = "demo_sub_self",
            FlowName = "自引用子流程",
            ModelValue = "MIMIC",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Unpublished,
            ActivityStatus = WorkflowActivityStatus.Active,
            CreateBy = Initiator
        }).ExecuteAffrows();
        raw.Insert(new List<FlowNode>
        {
            new() { Id = 640, DefinitionId = SubSelfDefinitionId, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new()
            {
                Id = 641, DefinitionId = SubSelfDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "apply",
                NodeName = "申请人", NodeRatio = "0", PermissionFlag = "${initiator}"
            },
            new()
            {
                Id = 642, DefinitionId = SubSelfDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "sub_self",
                NodeName = "自引用子流程", NodeRatio = "0", Ext = SubProcessExt("demo_sub_self", "", "")
            },
            new() { Id = 643, DefinitionId = SubSelfDefinitionId, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        raw.Insert(new List<FlowSkip>
        {
            new() { Id = 650, DefinitionId = SubSelfDefinitionId, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 651, DefinitionId = SubSelfDefinitionId, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "sub_self", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 652, DefinitionId = SubSelfDefinitionId, NowNodeCode = "sub_self", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();

        // 引用链 demo_sub_chain_0 → chain_1 → … → chain_6（每条定义一个子流程节点引用下一条）
        for (var index = 0; index <= 6; index++)
        {
            var definitionId = 40 + index;
            var flowCode = $"demo_sub_chain_{index}";
            raw.Insert(new FlowDefinition
            {
                Id = definitionId,
                FlowCode = flowCode,
                FlowName = $"子流程引用链{index}",
                ModelValue = "MIMIC",
                Version = "1",
                IsPublish = WorkflowPublishStatus.Published,
                ActivityStatus = WorkflowActivityStatus.Active,
                CreateBy = Initiator
            }).ExecuteAffrows();

            var nodeBase = 700 + index * 10;
            var nodes = new List<FlowNode>
            {
                new() { Id = nodeBase, DefinitionId = definitionId, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
                new()
                {
                    Id = nodeBase + 1, DefinitionId = definitionId, NodeType = WorkflowNodeType.Between, NodeCode = "apply",
                    NodeName = "申请人", NodeRatio = "0", PermissionFlag = "${initiator}"
                }
            };
            var skips = new List<FlowSkip>
            {
                new() { Id = nodeBase + 50, DefinitionId = definitionId, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass }
            };
            if (index < 6)
            {
                nodes.Add(new FlowNode
                {
                    Id = nodeBase + 2, DefinitionId = definitionId, NodeType = WorkflowNodeType.Between, NodeCode = "sub",
                    NodeName = "下一层子流程", NodeRatio = "0", Ext = SubProcessExt($"demo_sub_chain_{index + 1}", "", "")
                });
                nodes.Add(new FlowNode { Id = nodeBase + 3, DefinitionId = definitionId, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" });
                skips.Add(new FlowSkip { Id = nodeBase + 51, DefinitionId = definitionId, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "sub", NextNodeType = 1, SkipType = WorkflowSkipType.Pass });
                skips.Add(new FlowSkip { Id = nodeBase + 52, DefinitionId = definitionId, NowNodeCode = "sub", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass });
            }
            else
            {
                nodes.Add(new FlowNode { Id = nodeBase + 2, DefinitionId = definitionId, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" });
                skips.Add(new FlowSkip { Id = nodeBase + 51, DefinitionId = definitionId, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass });
            }
            raw.Insert(nodes).ExecuteAffrows();
            raw.Insert(skips).ExecuteAffrows();
        }
    }

    private static string SubProcessExt(string code, string input, string output)
        => "[{\"code\":\"NodeKindEnum\",\"value\":\"subProcess\"},"
           + $"{{\"code\":\"SubProcessCode\",\"value\":\"{code}\"}},"
           + "{\"code\":\"SubProcessVersionPolicy\",\"value\":\"latest\"},"
           + $"{{\"code\":\"SubProcessInput\",\"value\":\"{input}\"}},"
           + $"{{\"code\":\"SubProcessOutput\",\"value\":\"{output}\"}}]";

    private static async Task<List<FlowInstance>> ChildInstancesAsync(IFreeSql fsql, long parentId)
        => await fsql.Select<FlowInstance>()
            .Where(a => a.ParentInstanceId == parentId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();

    [Fact]
    public async Task 子流程_父流程办理后启动子实例且子实例办结回写变量并恢复父流程()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        // 1) 父流程发起并提交申请 → 进入子流程节点：不产生待办，父令牌 WAITING_SUB，子实例已启动
        _currentUser.LoginUser = User(Initiator);
        var parentId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_sub_parent",
            BusinessId = "8001",
            BusinessCode = "SUB-8001",
            BusinessTitle = "子流程业务单",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 2, ["leaveType"] = "annual" }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, parentId, "apply");
        await InTransactionAsync(scope.ServiceProvider, () => engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default));

        var parent = await InstanceAsync(fsql, parentId);
        Assert.Equal(WorkflowStatus.Waiting, parent!.FlowStatus);
        Assert.Equal("sub", parent.NodeCode);
        Assert.Empty(await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == parentId && a.NodeCode == "sub" && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());

        var parentTokens = await fsql.Select<FlowToken>()
            .Where(a => a.InstanceId == parentId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        var subToken = Assert.Single(parentTokens, token => token.NodeCode == "sub");
        Assert.Equal(WorkflowTokenStatus.WaitingSub, subToken.Status);

        // 2) 子实例：父子回指、申请节点不生成待办、输入映射与发起人/业务上下文随继承
        var child = Assert.Single(await ChildInstancesAsync(fsql, parentId));
        Assert.Equal(SubChildDefinitionId, child.DefinitionId);
        Assert.Equal(subToken.Id, child.ParentTokenId);
        Assert.Equal(WorkflowStatus.Waiting, child.FlowStatus);
        Assert.Equal("check", child.NodeCode);
        Assert.Equal(Initiator, child.CreateBy);
        Assert.Empty(await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == child.Id && a.NodeCode == "apply" && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());

        var childVariables = WorkflowVariables.ToMap(child.Variable);
        Assert.Equal(2m, Convert.ToDecimal(childVariables["leaveDays"], CultureInfo.InvariantCulture));
        Assert.Equal("annual", childVariables["leaveType"]);
        Assert.Equal(parent.BusinessId, WorkflowVariables.ReadString(child.Variable, WorkflowConstants.BusinessId));
        Assert.Equal(parent.BusinessCode, child.BusinessCode);
        Assert.Equal(parent.BusinessTitle, child.BusinessTitle);
        Assert.NotEqual(parent.BusinessId, child.BusinessId);

        var checkTask = await SingleTaskAsync(fsql, child.Id, "check");
        Assert.Equal([SubChildApprover],
            (await repository.GetTaskUsersAsync([checkTask.Id], default)).Select(user => user.UserId));

        // 3) 子实例办结 → 输出映射 parentResult=result 写回父变量，父流程从子流程节点继续到 after
        _currentUser.LoginUser = User(SubChildApprover);
        await InTransactionAsync(scope.ServiceProvider, () => engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = checkTask.Id, SkipType = WorkflowSkipType.Pass, Message = "子流程同意",
            Variables = new Dictionary<string, object?> { ["result"] = "approved" }
        }, default));

        child = Assert.Single(await ChildInstancesAsync(fsql, parentId));
        Assert.Equal(WorkflowStatus.Finish, child.FlowStatus);
        parent = await InstanceAsync(fsql, parentId);
        Assert.Equal(WorkflowStatus.Waiting, parent!.FlowStatus);
        Assert.Equal("after", parent.NodeCode);
        Assert.Equal("approved", WorkflowVariables.ReadString(parent.Variable, "parentResult"));

        var resumedToken = await fsql.Select<FlowToken>().Where(a => a.Id == subToken.Id).FirstAsync();
        Assert.Equal(WorkflowTokenStatus.Active, resumedToken!.Status);
        Assert.Null(resumedToken.JoinGroup);

        var afterTask = await SingleTaskAsync(fsql, parentId, "after");
        Assert.Equal([SubApprover],
            (await repository.GetTaskUsersAsync([afterTask.Id], default)).Select(user => user.UserId));

        // 4) 父流程继续办结
        _currentUser.LoginUser = User(SubApprover);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = afterTask.Id, SkipType = WorkflowSkipType.Pass, Message = "归档"
        }, default);
        parent = await InstanceAsync(fsql, parentId);
        Assert.Equal(WorkflowStatus.Finish, parent!.FlowStatus);
        Assert.Equal("end", parent.NodeCode);
    }

    [Fact]
    public async Task 子流程_在线表单应经过共享准备与投影并继续办理()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var binding = WorkflowFormBinding.Online(1, 11).ToStorageJson();
        await fsql.Update<FlowNode>().Where(a => a.Id == 621 || a.Id == 622)
            .Set(a => a.FormBinding, binding)
            .ExecuteAffrowsAsync();
        await fsql.Update<FlowNode>().Where(a => a.Id == 602)
            .Set(a => a.Ext, SubProcessExt("demo_sub_child",
                "leaveDays=leaveDays,leaveType=leaveType,formData=formData", "parentResult=result"))
            .ExecuteAffrowsAsync();

        _currentUser.LoginUser = User(Initiator);
        var parentId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_sub_parent",
            BusinessId = "8002",
            BusinessTitle = "子流程在线表单",
            Variables = new Dictionary<string, object?>
            {
                ["leaveDays"] = 2,
                ["leaveType"] = "annual",
                [WorkflowVariables.FormData] = new Dictionary<string, object?>
                {
                    ["reason"] = "子流程申请",
                    ["days"] = 2
                }
            }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, parentId, "apply");
        await InTransactionAsync(scope.ServiceProvider, () => engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id,
            SkipType = WorkflowSkipType.Pass
        }, default));

        var child = Assert.Single(await ChildInstancesAsync(fsql, parentId));
        var projection = Assert.Single(await fsql.Select<FlowFormData>()
            .Where(a => a.InstanceId == child.Id)
            .ToListAsync());
        Assert.Equal(1L, projection.FormId);
        Assert.Equal(11L, projection.FormVersionId);
        Assert.Equal("子流程在线表单", projection.BusinessTitle);
        using var data = JsonDocument.Parse(projection.Data!);
        Assert.Equal("子流程申请", data.RootElement.GetProperty("reason").GetString());

        var task = await SingleTaskAsync(fsql, child.Id, "check");
        _currentUser.LoginUser = User(SubChildApprover);
        var handle = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<ExecuteFlowFormCommand, object?>>();
        await InTransactionAsync(scope.ServiceProvider, () => handle.Handle(new ExecuteFlowFormCommand(
            task.Id, WorkflowSkipType.Pass, "子流程审批", null,
            new FlowExecuteHandleBo
            {
                FormData = new Dictionary<string, object?>
                {
                    ["reason"] = "已核对",
                    ["days"] = 2
                }
            }), default).AsTask());

        Assert.Equal(WorkflowStatus.Finish, (await InstanceAsync(fsql, child.Id))!.FlowStatus);
        projection = await fsql.Select<FlowFormData>().Where(a => a.InstanceId == child.Id).FirstAsync();
        using var updated = JsonDocument.Parse(projection!.Data!);
        Assert.Equal("已核对", updated.RootElement.GetProperty("reason").GetString());
        Assert.NotNull(await SingleTaskAsync(fsql, parentId, "after"));
    }

    [Fact]
    public async Task 子流程_父流程作废应级联终止子实例()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var parentId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_sub_parent", BusinessId = "8002"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, parentId, "apply");
        await InTransactionAsync(scope.ServiceProvider, () => engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default));

        var child = Assert.Single(await ChildInstancesAsync(fsql, parentId));
        Assert.Equal(WorkflowStatus.Waiting, child.FlowStatus);
        await SingleTaskAsync(fsql, child.Id, "check");

        // 父流程此时无待办：作废权限按发起人判定（测试桩未回填 create_by，手工补齐）
        await fsql.Update<FlowInstance>()
            .Set(a => a.CreateBy, Initiator)
            .Where(a => a.Id == parentId)
            .ExecuteAffrowsAsync();
        Assert.True(await engine.InvalidAsync(new FlowInvalidBo { Id = parentId, Comment = "作废" }, default));

        child = Assert.Single(await ChildInstancesAsync(fsql, parentId));
        Assert.Equal(WorkflowStatus.Termination, child.FlowStatus);
        Assert.Empty(await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == child.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());
        var childTokens = await fsql.Select<FlowToken>()
            .Where(a => a.InstanceId == child.Id)
            .ToListAsync();
        Assert.NotEmpty(childTokens);
        Assert.All(childTokens, token => Assert.NotEqual(WorkflowTokenStatus.Active, token.Status));

        // 级联删除父实例：子实例随父清理
        Assert.True(await engine.DeleteByInstanceIdsAsync([parentId], default));
        Assert.Null(await InstanceAsync(fsql, parentId));
        Assert.Null(await InstanceAsync(fsql, child.Id));
    }

    [Fact]
    public async Task 子流程_运行期父链路达到深度上限应拒绝启动()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var parentId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_sub_parent", BusinessId = "8003"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, parentId, "apply");

        // 伪造 5 层祖先链（运行期按 parent_instance_id 逐级计数，保存期只保证引用图不成环）
        var ancestors = new List<FlowInstance>();
        for (var index = 0; index < 5; index++)
        {
            ancestors.Add(new FlowInstance
            {
                Id = 9000 + index,
                DefinitionId = SubParentDefinitionId,
                BusinessId = $"ancestor-{index}",
                NodeType = WorkflowNodeType.Between,
                NodeCode = "sub",
                FlowStatus = WorkflowStatus.Waiting,
                ActivityStatus = WorkflowActivityStatus.Active
            });
        }
        await fsql.Insert(ancestors).ExecuteAffrowsAsync();
        for (var index = 1; index < ancestors.Count; index++)
        {
            await fsql.Update<FlowInstance>()
                .Set(a => a.ParentInstanceId, ancestors[index - 1].Id)
                .Where(a => a.Id == ancestors[index].Id)
                .ExecuteAffrowsAsync();
        }
        await fsql.Update<FlowInstance>()
            .Set(a => a.ParentInstanceId, ancestors[^1].Id)
            .Where(a => a.Id == parentId)
            .ExecuteAffrowsAsync();

        var ex = await Assert.ThrowsAsync<DomainException>(() => engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default));
        Assert.Contains("子流程层级超过", ex.Message);
    }

    [Fact]
    public async Task 子流程_退回到子流程节点应被拒绝()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var parentId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_sub_parent",
            BusinessId = "8004",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 2, ["leaveType"] = "annual" }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, parentId, "apply");
        await InTransactionAsync(scope.ServiceProvider, () => engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default));

        var child = Assert.Single(await ChildInstancesAsync(fsql, parentId));
        var checkTask = await SingleTaskAsync(fsql, child.Id, "check");
        _currentUser.LoginUser = User(SubChildApprover);
        await InTransactionAsync(scope.ServiceProvider, () => engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = checkTask.Id, SkipType = WorkflowSkipType.Pass, Message = "子流程同意",
            Variables = new Dictionary<string, object?> { ["result"] = "approved" }
        }, default));

        // 父流程恢复到 after；sub 是它的上游祖先（落点白名单放行），但子流程节点不产生待办
        var afterTask = await SingleTaskAsync(fsql, parentId, "after");
        _currentUser.LoginUser = User(SubApprover);
        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            InTransactionAsync(scope.ServiceProvider,
                () => engine.BackProcessAsync(afterTask.Id, "sub", "退回子流程节点", null, default)));
        Assert.Contains("退回目标节点不是可产生待办", ex.Message);
    }

    [Fact]
    public async Task 子流程_保存期引用成环与超深链应被拒绝()
    {
        using var scope = _provider!.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowDefinitionRepository>();
        var validator = scope.ServiceProvider.GetRequiredService<WorkflowSubProcessGraphValidator>();

        // 自引用直接拒绝
        var selfDefinition = await repository.GetAsync(SubSelfDefinitionId, default);
        var selfNodes = await repository.GetNodesAsync(SubSelfDefinitionId, default);
        var selfEx = await Assert.ThrowsAsync<DomainException>(
            () => validator.ValidateAsync(selfDefinition!, selfNodes, default));
        Assert.Contains("不能引用自身", selfEx.Message);

        // chain_0 自身 + 6 层引用 → 超过深度上限
        var deepDefinition = await repository.GetAsync(40, default);
        var deepNodes = await repository.GetNodesAsync(40, default);
        var deepEx = await Assert.ThrowsAsync<DomainException>(
            () => validator.ValidateAsync(deepDefinition!, deepNodes, default));
        Assert.Contains("子流程引用层级超过", deepEx.Message);

        // chain_1 起的 5 层链在允许范围内
        var okDefinition = await repository.GetAsync(41, default);
        var okNodes = await repository.GetNodesAsync(41, default);
        await validator.ValidateAsync(okDefinition!, okNodes, default);
    }
}
