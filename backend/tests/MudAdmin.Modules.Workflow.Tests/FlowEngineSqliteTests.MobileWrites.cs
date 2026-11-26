using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

public sealed partial class FlowEngineSqliteTests
{
    [Fact]
    public async Task 移动办理_版本与幂等回执同事务提交且重复请求只办理一次()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var sender = scope.ServiceProvider.GetRequiredService<Mediator.ISender>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "mobile-write-1",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        var command = new CompleteFlowTaskCommand(new FlowCompleteBo
        {
            TaskId = applyTask.Id,
            SkipType = WorkflowSkipType.Pass,
            Message = "提交"
        }, ExpectedVersion: 1, IdempotencyKey: "mobile-write-key-1");

        Assert.True(await sender.Send(command, default));
        Assert.True(await sender.Send(command, default));

        Assert.Single(await fsql.Select<FlowHisTask>()
            .Where(item => item.TaskId == applyTask.Id && (item.DelFlag == null || item.DelFlag != "1"))
            .ToListAsync());
        var receipt = await fsql.Select<FlowTaskWriteReceipt>()
            .Where(item => item.UserId == Initiator && item.IdempotencyKey == "mobile-write-key-1")
            .FirstAsync();
        Assert.Equal(FlowTaskWriteReceiptStatus.Completed, receipt.Status);
        Assert.Equal("boolean", receipt.ResultType);
        Assert.Equal("true", receipt.ResultJson);
    }

    [Fact]
    public async Task 移动办理_新键旧版本返回任务过期且不产生回执()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var sender = scope.ServiceProvider.GetRequiredService<Mediator.ISender>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "mobile-write-2",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");

        var error = await Assert.ThrowsAsync<ServiceException>(() => sender.Send(
            new CompleteFlowTaskCommand(new FlowCompleteBo
            {
                TaskId = applyTask.Id,
                SkipType = WorkflowSkipType.Pass
            }, ExpectedVersion: 2, IdempotencyKey: "mobile-write-key-2"), default).AsTask());

        Assert.Equal(ErrorCodes.TaskStale, error.ErrorCode);
        Assert.False(await fsql.Select<FlowTaskWriteReceipt>()
            .Where(item => item.IdempotencyKey == "mobile-write-key-2").AnyAsync());
        Assert.Single(await fsql.Select<FlowTask>()
            .Where(item => item.InstanceId == instanceId && item.FlowStatus == WorkflowTaskStatus.Pending)
            .ToListAsync());
    }

    [Fact]
    public async Task 移动办理_无办理权限时业务写入与回执共同回滚()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var sender = scope.ServiceProvider.GetRequiredService<Mediator.ISender>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "mobile-write-3",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        Assert.True(await sender.Send(new CompleteFlowTaskCommand(new FlowCompleteBo
        {
            TaskId = applyTask.Id,
            SkipType = WorkflowSkipType.Pass
        }, ExpectedVersion: 1, IdempotencyKey: "mobile-write-apply-3"), default));
        var shortTask = await SingleTaskAsync(fsql, instanceId, "short");

        _currentUser.LoginUser = User(LongApprover);
        await Assert.ThrowsAsync<NotPermissionException>(() => sender.Send(
            new CompleteFlowTaskCommand(new FlowCompleteBo
            {
                TaskId = shortTask.Id,
                SkipType = WorkflowSkipType.Pass
            }, ExpectedVersion: 1, IdempotencyKey: "mobile-write-denied-3"), default).AsTask());

        Assert.False(await fsql.Select<FlowTaskWriteReceipt>()
            .Where(item => item.IdempotencyKey == "mobile-write-denied-3").AnyAsync());
        var pending = await fsql.Select<FlowTask>().Where(item => item.Id == shortTask.Id).FirstAsync();
        Assert.Equal(WorkflowTaskStatus.Pending, pending.FlowStatus);
        Assert.False(await fsql.Select<FlowHisTask>().Where(item => item.TaskId == shortTask.Id).AnyAsync());
    }

    [Fact]
    public async Task 移动在线表单办理_忽略请求表单值且重算公式并稳定重放()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var sender = scope.ServiceProvider.GetRequiredService<Mediator.ISender>();

        _currentUser.LoginUser = User(Initiator);
        var start = await sender.Send(new StartOnlineFormFlowCommand(new OnlineFormStartBo
        {
            DefinitionId = 7,
            BusinessTitle = "移动只读审批",
            FormData = new Dictionary<string, object?> { ["reason"] = "事假", ["days"] = 2 }
        }), default);
        var approveTask = await SingleTaskAsync(fsql, start.ProcessInstanceId, "approve");
        _currentUser.LoginUser = User(SpelLeader);

        var denied = await Assert.ThrowsAsync<DomainException>(() => sender.Send(
            new CompleteFlowTaskCommand(new FlowCompleteBo
            {
                TaskId = approveTask.Id,
                SkipType = WorkflowSkipType.Pass
            }, ExpectedVersion: 1, IdempotencyKey: "mobile-online-complete-denied"), default).AsTask());
        Assert.Contains("在线表单", denied.Message);
        Assert.False(await fsql.Select<FlowTaskWriteReceipt>()
            .Where(item => item.IdempotencyKey == "mobile-online-complete-denied").AnyAsync());

        var command = new ExecuteFlowFormCommand(approveTask.Id, WorkflowSkipType.Pass, "同意", null,
            new FlowExecuteHandleBo
            {
                PreserveFormData = true,
                FormData = new Dictionary<string, object?>
                {
                    ["reason"] = "恶意篡改",
                    ["days"] = 999,
                    ["total"] = 999
                }
            }, ExpectedVersion: 1, IdempotencyKey: "mobile-online-preserve");
        Assert.NotNull(await sender.Send(command, default));
        Assert.NotNull(await sender.Send(command, default));

        var instance = await InstanceAsync(fsql, start.ProcessInstanceId);
        var values = Assert.IsType<JsonElement>(WorkflowVariables.ToMap(instance!.Variable)
            [WorkflowVariables.FormData]);
        Assert.Equal("事假", values.GetProperty("reason").GetString());
        Assert.Equal(2, values.GetProperty("days").GetInt32());
        Assert.Equal(4, values.GetProperty("total").GetInt32());
        var receipt = await fsql.Select<FlowTaskWriteReceipt>()
            .Where(item => item.IdempotencyKey == "mobile-online-preserve").FirstAsync();
        Assert.Equal(FlowTaskWriteReceiptStatus.Completed, receipt.Status);
        Assert.Equal("json", receipt.ResultType);
    }

    [Fact]
    public async Task 移动在线表单办理_保留数据仍执行必填校验且回滚回执()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var sender = scope.ServiceProvider.GetRequiredService<Mediator.ISender>();

        _currentUser.LoginUser = User(Initiator);
        var start = await sender.Send(new StartOnlineFormFlowCommand(new OnlineFormStartBo
        {
            DefinitionId = 7,
            BusinessTitle = "移动必填校验",
            FormData = new Dictionary<string, object?> { ["reason"] = "事假", ["days"] = 2 }
        }), default);
        var approveTask = await SingleTaskAsync(fsql, start.ProcessInstanceId, "approve");
        const string requiredRule =
            "{\"schemaVersion\":1,\"engine\":\"form-create\",\"engineVersion\":\"3.3.6\",\"rule\":[" +
            "{\"type\":\"input\",\"field\":\"reason\",\"title\":\"事由\"}," +
            "{\"type\":\"inputNumber\",\"field\":\"days\",\"title\":\"天数\"}," +
            "{\"type\":\"inputNumber\",\"field\":\"total\",\"title\":\"合计\",\"calculate\":{\"expr\":\"days * 2\"}}," +
            "{\"type\":\"input\",\"field\":\"approvalNote\",\"title\":\"审批材料\",\"validate\":[{\"required\":true}]}" +
            "],\"option\":{}}";
        await fsql.Update<FlowFormVersionRecord>().Where(item => item.Id == 11)
            .Set(item => item.FormContent, requiredRule).ExecuteAffrowsAsync();
        _currentUser.LoginUser = User(SpelLeader);

        var error = await Assert.ThrowsAsync<DomainException>(() => sender.Send(
            new ExecuteFlowFormCommand(approveTask.Id, WorkflowSkipType.Pass, "同意", null,
                new FlowExecuteHandleBo
                {
                    PreserveFormData = true,
                    FormData = new Dictionary<string, object?> { ["approvalNote"] = "请求体补录" }
                }, ExpectedVersion: 1, IdempotencyKey: "mobile-online-required"), default).AsTask());

        Assert.Contains("必填", error.Message);
        Assert.False(await fsql.Select<FlowTaskWriteReceipt>()
            .Where(item => item.IdempotencyKey == "mobile-online-required").AnyAsync());
        var pending = await fsql.Select<FlowTask>().Where(item => item.Id == approveTask.Id).FirstAsync();
        Assert.Equal(WorkflowTaskStatus.Pending, pending.FlowStatus);
    }
}