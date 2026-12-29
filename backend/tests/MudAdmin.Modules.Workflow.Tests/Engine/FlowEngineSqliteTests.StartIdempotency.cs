using FreeSql;
using Microsoft.Extensions.DependencyInjection;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

public sealed partial class FlowEngineSqliteTests
{
    [Fact]
    public async Task 业务表单发起_同键只生成一个实例并重放同一结果()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var sender = scope.ServiceProvider.GetRequiredService<Mediator.ISender>();

        _currentUser.LoginUser = User(Initiator);
        var command = new StartFlowCommand(new FlowStartBo
        {
            FlowCode = "demo_leave",
            ExpectedRevision = "0",
            BusinessId = "start-task-idem-1",
            BusinessTitle = "业务表单发起幂等",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, IdempotencyKey: "start-task-key-1");

        var first = await sender.Send(command, default);
        var second = await sender.Send(command, default);

        Assert.Equal(first.ProcessInstanceId, second.ProcessInstanceId);
        Assert.Equal(first.TaskId, second.TaskId);
        Assert.Single(await fsql.Select<FlowInstance>()
            .Where(item => item.BusinessId == "start-task-idem-1").ToListAsync());
        var receipt = await fsql.Select<FlowStartWriteReceipt>()
            .Where(item => item.UserId == Initiator && item.IdempotencyKey == "start-task-key-1")
            .FirstAsync();
        Assert.Equal(FlowStartWriteReceiptStatus.Completed, receipt.Status);
        Assert.Equal("taskStart", receipt.Operation);
        Assert.Equal("json", receipt.ResultType);
    }

    [Fact]
    public async Task 在线表单发起_同键只生成一个实例并返回同一待办()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var sender = scope.ServiceProvider.GetRequiredService<Mediator.ISender>();

        _currentUser.LoginUser = User(Initiator);
        var command = new StartOnlineFormFlowCommand(new OnlineFormStartBo
        {
            DefinitionId = 7,
            ExpectedRevision = "0",
            BusinessTitle = "在线表单发起幂等",
            FormData = new Dictionary<string, object?> { ["reason"] = "事假", ["days"] = 2 }
        }, IdempotencyKey: "start-online-key-1");

        var first = await sender.Send(command, default);
        var second = await sender.Send(command, default);

        Assert.Equal(first.ProcessInstanceId, second.ProcessInstanceId);
        Assert.Equal(first.TaskId, second.TaskId);
        var instances = await fsql.Select<FlowInstance>()
            .Where(item => item.BusinessTitle == "在线表单发起幂等").ToListAsync();
        Assert.Single(instances);
        var pending = Assert.Single(await fsql.Select<FlowTask>()
            .Where(item => item.InstanceId == first.ProcessInstanceId
                && item.FlowStatus == WorkflowTaskStatus.Pending)
            .ToListAsync());
        Assert.Equal(pending.Id, first.TaskId);
        var receipt = await fsql.Select<FlowStartWriteReceipt>()
            .Where(item => item.UserId == Initiator && item.IdempotencyKey == "start-online-key-1")
            .FirstAsync();
        Assert.Equal(FlowStartWriteReceiptStatus.Completed, receipt.Status);
        Assert.Equal("formStart", receipt.Operation);
        Assert.Equal("json", receipt.ResultType);
    }

    [Fact]
    public async Task 在线表单发起_同键不同表单数据返回冲突且不新增实例()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var sender = scope.ServiceProvider.GetRequiredService<Mediator.ISender>();

        _currentUser.LoginUser = User(Initiator);
        await sender.Send(new StartOnlineFormFlowCommand(new OnlineFormStartBo
        {
            DefinitionId = 7,
            ExpectedRevision = "0",
            BusinessTitle = "发起冲突校验",
            FormData = new Dictionary<string, object?> { ["reason"] = "事假", ["days"] = 2 }
        }, IdempotencyKey: "start-online-key-2"), default);

        var error = await Assert.ThrowsAsync<ServiceException>(() => sender.Send(
            new StartOnlineFormFlowCommand(new OnlineFormStartBo
            {
                DefinitionId = 7,
                ExpectedRevision = "0",
                BusinessTitle = "发起冲突校验",
                FormData = new Dictionary<string, object?> { ["reason"] = "病假", ["days"] = 3 }
            }, IdempotencyKey: "start-online-key-2"), default).AsTask());

        Assert.Equal(ErrorCodes.IdempotencyKeyReused, error.ErrorCode);
        Assert.Equal(HttpStatus.Conflict, error.Code);
        Assert.Single(await fsql.Select<FlowInstance>()
            .Where(item => item.BusinessTitle == "发起冲突校验").ToListAsync());
    }

    [Fact]
    public async Task 在线表单发起_业务校验失败回滚回执后同键可重新发起()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var sender = scope.ServiceProvider.GetRequiredService<Mediator.ISender>();
        const string key = "start-online-key-3";

        _currentUser.LoginUser = User(Initiator);
        await Assert.ThrowsAsync<WorkflowRevisionConflictException>(() => sender.Send(
            new StartOnlineFormFlowCommand(new OnlineFormStartBo
            {
                DefinitionId = 7,
                ExpectedRevision = "9",
                BusinessTitle = "失效修订号发起",
                FormData = new Dictionary<string, object?> { ["reason"] = "事假", ["days"] = 2 }
            }, IdempotencyKey: key), default).AsTask());

        Assert.False(await fsql.Select<FlowStartWriteReceipt>()
            .Where(item => item.IdempotencyKey == key).AnyAsync());
        Assert.False(await fsql.Select<FlowInstance>()
            .Where(item => item.BusinessTitle == "失效修订号发起").AnyAsync());

        var started = await sender.Send(new StartOnlineFormFlowCommand(new OnlineFormStartBo
        {
            DefinitionId = 7,
            ExpectedRevision = "0",
            BusinessTitle = "失效修订号发起",
            FormData = new Dictionary<string, object?> { ["reason"] = "事假", ["days"] = 2 }
        }, IdempotencyKey: key), default);

        Assert.True(started.ProcessInstanceId > 0);
        var receipt = await fsql.Select<FlowStartWriteReceipt>()
            .Where(item => item.IdempotencyKey == key).FirstAsync();
        Assert.Equal(FlowStartWriteReceiptStatus.Completed, receipt.Status);
    }
}
