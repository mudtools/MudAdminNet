using FreeSql;
using Microsoft.Extensions.DependencyInjection;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 批量审批：逐条独立事务，失败项只记明细、已成功项保持提交；重复 id 去重。
/// 与主链路用例共用同一套 Sqlite 夹具（同一份种子流程图）。
/// </summary>
public sealed partial class FlowEngineSqliteTests
{
    [Fact]
    public async Task BatchApprove_逐条提交_失败明细不影响成功项()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var handler = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<BatchApproveFlowTasksCommand, FlowBatchApproveVo>>();

        _currentUser.LoginUser = User(Initiator);
        var firstInstance = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "T1701",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var firstTask = await SingleTaskAsync(fsql, firstInstance, "apply");

        var doneInstance = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "T1702",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var doneTask = await SingleTaskAsync(fsql, doneInstance, "apply");
        // 先单独办结，制造「任务已不存在」的失败项
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = doneTask.Id, SkipType = WorkflowSkipType.Pass, Message = "先行办理"
        }, default);

        var result = await handler.Handle(new BatchApproveFlowTasksCommand(new FlowBatchApproveBo
        {
            TaskIds = [firstTask.Id, doneTask.Id, 999_999_999, firstTask.Id],
            Message = "批量同意"
        }), default);

        // 重复 id 去重；成功的 only firstTask
        Assert.Equal(1, result.SuccessCount);
        Assert.Equal(2, result.Failures.Count);
        Assert.Contains(result.Failures, failure => failure.TaskId == doneTask.Id && failure.Reason.Length > 0);
        Assert.Contains(result.Failures, failure => failure.TaskId == 999_999_999);

        // 成功项已提交：当前待办转历史且流程推进到下一节点
        var firstHis = await fsql.Select<FlowHisTask>()
            .Where(a => a.TaskId == firstTask.Id)
            .FirstAsync();
        Assert.NotNull(firstHis);
        Assert.Equal(WorkflowTaskStatus.Pass, firstHis!.FlowStatus);
        Assert.Equal(WorkflowStatus.Waiting, (await InstanceAsync(fsql, firstInstance))!.FlowStatus);
        await SingleTaskAsync(fsql, firstInstance, "short");

        // 失败项未产生新的历史任务
        var doneHisCount = await fsql.Select<FlowHisTask>()
            .Where(a => a.TaskId == doneTask.Id)
            .CountAsync();
        Assert.Equal(1, doneHisCount);
    }

    [Fact]
    public async Task BatchApprove_空任务集合应拒绝()
    {
        using var scope = _provider!.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<BatchApproveFlowTasksCommand, FlowBatchApproveVo>>();

        var ex = await Assert.ThrowsAsync<MudAdmin.SharedKernel.Exceptions.DomainException>(() =>
            handler.Handle(new BatchApproveFlowTasksCommand(new FlowBatchApproveBo
            {
                TaskIds = [0, -1]
            }), default).AsTask());
        Assert.Contains("任务id不能为空", ex.Message);
    }

    [Fact]
    public async Task BatchApprove_在线表单节点应逐单办理不进入批量()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var handler = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<BatchApproveFlowTasksCommand, FlowBatchApproveVo>>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "T1703",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await fsql.Update<FlowTask>()
            .Where(a => a.Id == applyTask.Id)
            .Set(a => a.FormBinding, WorkflowFormBinding.Online(1, 11).ToStorageJson())
            .ExecuteAffrowsAsync();

        var result = await handler.Handle(new BatchApproveFlowTasksCommand(new FlowBatchApproveBo
        {
            TaskIds = [applyTask.Id]
        }), default);

        Assert.Equal(0, result.SuccessCount);
        var failure = Assert.Single(result.Failures);
        Assert.Contains("在线表单", failure.Reason);
        // 任务保持待办
        await SingleTaskAsync(fsql, instanceId, "apply");
    }
}
