using FreeSql;
using Microsoft.Extensions.DependencyInjection;
using MudAdmin.Domain.System;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using System.Globalization;
using System.Text.Json;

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
            ExpectedRevision = "0",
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
    public async Task 在线表单发起_返回运行中真实待办id且申请任务已完成迁出()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var sender = scope.ServiceProvider.GetRequiredService<Mediator.ISender>();

        _currentUser.LoginUser = User(Initiator);
        var start = await sender.Send(new StartOnlineFormFlowCommand(new OnlineFormStartBo
        {
            DefinitionId = 7,
            ExpectedRevision = "0",
            BusinessTitle = "发起回执契约",
            FormData = new Dictionary<string, object?> { ["reason"] = "事假", ["days"] = 2 }
        }), default);

        // 契约：TaskId 必须是发起后仍可在 flow_task 办理的真实待办，而不是已迁出的申请任务 id
        Assert.NotNull(start.TaskId);
        var pending = Assert.Single(await fsql.Select<FlowTask>()
            .Where(item => item.InstanceId == start.ProcessInstanceId
                && item.FlowStatus == WorkflowTaskStatus.Pending)
            .ToListAsync());
        Assert.Equal(pending.Id, start.TaskId);
        Assert.Equal("approve", pending.NodeCode);
        Assert.Empty(await TasksByNodeAsync(fsql, start.ProcessInstanceId, "apply"));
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
            ExpectedRevision = "0",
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

    [Theory]
    [InlineData("transfer")]
    [InlineData("delegate")]
    [InlineData("add_signer")]
    public async Task 移动协作_不存在或停用目标在写入前拒绝且任务保持不变(string operation)
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var task = await StartLeaveToShortAsync(engine, fsql, $"mobile-target-{operation}");
        await SeedUserAsync(fsql, ShortApprover, SpelDeptId);
        await SeedUserAsync(fsql, 240, SpelDeptId, SystemConstants.Disable);

        var appUser = User(ShortApprover);
        appUser.DeptId = SpelDeptId;
        appUser.DeviceType = "app";
        _currentUser.LoginUser = appUser;

        foreach (var targetId in new[] { 999999L, 240L })
        {
            var error = await Assert.ThrowsAsync<DomainException>(() => ChangeHandlerAsync(operation, targetId));
            Assert.Contains("不存在或已停用", error.Message);
        }

        var unchanged = await fsql.Select<FlowTask>().Where(item => item.Id == task.Id).FirstAsync();
        Assert.Equal(task.Version, unchanged.Version);
        Assert.Equal([ShortApprover],
            (await TaskUsersAsync(fsql, task.Id)).Select(user => user.UserId).OrderBy(id => id));
        Assert.False(await fsql.Select<FlowHisTask>().Where(item => item.TaskId == task.Id).AnyAsync());

        Task<bool> ChangeHandlerAsync(string operationName, long targetId)
            => operationName switch
            {
                "transfer" => engine.TransferAsync(task.Id,
                    [targetId.ToString(CultureInfo.InvariantCulture)], "转办", default),
                "delegate" => engine.DeputeAsync(task.Id,
                    [targetId.ToString(CultureInfo.InvariantCulture)], "委派", default),
                "add_signer" => engine.AddSignatureAsync(task.Id,
                    [targetId.ToString(CultureInfo.InvariantCulture)], "加签", default),
                _ => throw new InvalidOperationException("未知测试操作")
            };
    }

    [Fact]
    public async Task 移动转办_非法目标时业务写入与回执共同回滚()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var sender = scope.ServiceProvider.GetRequiredService<Mediator.ISender>();
        var task = await StartLeaveToShortAsync(scope.ServiceProvider.GetRequiredService<WorkflowEngine>(),
            fsql, "mobile-target-rollback");
        await SeedUserAsync(fsql, ShortApprover, SpelDeptId);

        var appUser = User(ShortApprover);
        appUser.DeptId = SpelDeptId;
        appUser.DeviceType = "app";
        _currentUser.LoginUser = appUser;
        const string key = "mobile-target-rollback-key";

        await Assert.ThrowsAsync<DomainException>(() => sender.Send(new FlowTaskOperationCommand("transferTask",
            new FlowTaskOperationBo { TaskId = task.Id, UserId = "999999", Message = "非法转办" },
            ExpectedVersion: task.Version, IdempotencyKey: key), default).AsTask());

        Assert.False(await fsql.Select<FlowTaskWriteReceipt>()
            .Where(item => item.IdempotencyKey == key).AnyAsync());
        var pending = await fsql.Select<FlowTask>().Where(item => item.Id == task.Id).FirstAsync();
        Assert.Equal(WorkflowTaskStatus.Pending, pending.FlowStatus);
        Assert.Equal(task.Version, pending.Version);
        Assert.Equal([ShortApprover], (await TaskUsersAsync(fsql, task.Id)).Select(user => user.UserId));
        Assert.False(await fsql.Select<FlowHisTask>().Where(item => item.TaskId == task.Id).AnyAsync());
    }

    [Fact]
    public async Task 移动转办_跨部门无部门目标拒绝且同部门目标成功()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var task = await StartLeaveToShortAsync(engine, fsql, "mobile-target-dept");
        await SeedUserAsync(fsql, ShortApprover, SpelDeptId);
        await SeedUserAsync(fsql, 241, SpelDeptId);
        await SeedUserAsync(fsql, 242, SpelDeptId + 1);

        var appUser = User(ShortApprover);
        appUser.DeptId = SpelDeptId;
        appUser.DeviceType = "APP";
        _currentUser.LoginUser = appUser;

        var crossDeptError = await Assert.ThrowsAsync<DomainException>(() =>
            engine.TransferAsync(task.Id, ["242"], "跨部门转办", default));
        Assert.Contains("直属部门", crossDeptError.Message);

        appUser.DeptId = null;
        var noDeptError = await Assert.ThrowsAsync<DomainException>(() =>
            engine.TransferAsync(task.Id, ["241"], "无部门转办", default));
        Assert.Contains("未配置部门", noDeptError.Message);

        appUser.DeptId = SpelDeptId;
        Assert.True(await engine.TransferAsync(task.Id, ["241"], "同部门转办", default));

        var transferred = await fsql.Select<FlowTask>().Where(item => item.Id == task.Id).FirstAsync();
        Assert.True(transferred.Version.GetValueOrDefault() > task.Version.GetValueOrDefault());
        Assert.Equal([241], (await TaskUsersAsync(fsql, task.Id)).Select(user => user.UserId));
        var trace = Assert.Single(await fsql.Select<FlowHisTask>()
            .Where(item => item.TaskId == task.Id && (item.DelFlag == null || item.DelFlag != "1"))
            .ToListAsync());
        Assert.Equal("transfer", trace.CooperateType);
    }

    [Fact]
    public async Task 移动减签_不存在目标拒绝且不删除权限或写留痕()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var task = await StartLeaveToShortAsync(engine, fsql, "mobile-reduce-target");
        await SeedUserAsync(fsql, ShortApprover, SpelDeptId);
        await SeedUserAsync(fsql, 243, SpelDeptId);

        var appUser = User(ShortApprover);
        appUser.DeptId = SpelDeptId;
        appUser.DeviceType = "app";
        _currentUser.LoginUser = appUser;
        Assert.True(await engine.AddSignatureAsync(task.Id, ["243"], "加签", default));

        var before = await fsql.Select<FlowTask>().Where(item => item.Id == task.Id).FirstAsync();
        var beforeUsers = (await TaskUsersAsync(fsql, task.Id)).Select(user => user.UserId).OrderBy(id => id).ToArray();
        var beforeHistoryCount = await fsql.Select<FlowHisTask>()
            .Where(item => item.TaskId == task.Id && (item.DelFlag == null || item.DelFlag != "1"))
            .CountAsync();

        var error = await Assert.ThrowsAsync<DomainException>(() =>
            engine.ReduceSignatureAsync(task.Id, ["999999"], "减签", default));
        Assert.Contains("减签目标用户不存在", error.Message);

        var after = await fsql.Select<FlowTask>().Where(item => item.Id == task.Id).FirstAsync();
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(beforeUsers, (await TaskUsersAsync(fsql, task.Id)).Select(user => user.UserId).OrderBy(id => id));
        Assert.Equal(beforeHistoryCount, await fsql.Select<FlowHisTask>()
            .Where(item => item.TaskId == task.Id && (item.DelFlag == null || item.DelFlag != "1"))
            .CountAsync());
    }

    [Fact]
    public async Task 移动退回_版本与幂等回执同事务提交且重复请求只退回一次()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var sender = scope.ServiceProvider.GetRequiredService<Mediator.ISender>();
        var task = await StartLeaveToShortAsync(scope.ServiceProvider.GetRequiredService<WorkflowEngine>(),
            fsql, "mobile-back-replay");
        _currentUser.LoginUser = User(ShortApprover);
        var command = new BackProcessCommand(new FlowBackProcessBo
        {
            TaskId = task.Id,
            Message = "退回"
        }, ExpectedVersion: task.Version, IdempotencyKey: "mobile-back-key-1");

        Assert.True(await sender.Send(command, default));
        Assert.True(await sender.Send(command, default));

        Assert.Single(await fsql.Select<FlowHisTask>()
            .Where(item => item.TaskId == task.Id && (item.DelFlag == null || item.DelFlag != "1"))
            .ToListAsync());
        Assert.Equal(WorkflowStatus.Back, (await InstanceAsync(fsql, task.InstanceId))!.FlowStatus);
        Assert.Single(await TasksByNodeAsync(fsql, task.InstanceId, "apply"));
        var receipt = await fsql.Select<FlowTaskWriteReceipt>()
            .Where(item => item.UserId == ShortApprover && item.IdempotencyKey == "mobile-back-key-1")
            .FirstAsync();
        Assert.Equal(FlowTaskWriteReceiptStatus.Completed, receipt.Status);
        Assert.Equal("boolean", receipt.ResultType);
        Assert.Equal("true", receipt.ResultJson);
    }

    [Fact]
    public async Task 移动退回_新键旧版本返回任务过期且不产生回执()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var sender = scope.ServiceProvider.GetRequiredService<Mediator.ISender>();
        var task = await StartLeaveToShortAsync(scope.ServiceProvider.GetRequiredService<WorkflowEngine>(),
            fsql, "mobile-back-stale");
        _currentUser.LoginUser = User(ShortApprover);

        var error = await Assert.ThrowsAsync<ServiceException>(() => sender.Send(
            new BackProcessCommand(new FlowBackProcessBo { TaskId = task.Id },
                ExpectedVersion: (task.Version ?? 1) + 1, IdempotencyKey: "mobile-back-key-2"), default).AsTask());

        Assert.Equal(ErrorCodes.TaskStale, error.ErrorCode);
        Assert.False(await fsql.Select<FlowTaskWriteReceipt>()
            .Where(item => item.IdempotencyKey == "mobile-back-key-2").AnyAsync());
        var pending = await fsql.Select<FlowTask>().Where(item => item.Id == task.Id).FirstAsync();
        Assert.Equal(WorkflowTaskStatus.Pending, pending.FlowStatus);
        Assert.Equal(task.Version, pending.Version);
        Assert.False(await fsql.Select<FlowHisTask>().Where(item => item.TaskId == task.Id).AnyAsync());
    }

    [Fact]
    public async Task 移动认领_版本与幂等回执同事务提交且重复请求只认领一次()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var sender = scope.ServiceProvider.GetRequiredService<Mediator.ISender>();
        var task = await StartCandidateTaskAsync(scope.ServiceProvider.GetRequiredService<WorkflowEngine>(),
            fsql, "mobile-claim-replay");
        _currentUser.LoginUser = User(CounterSign1);
        var command = new ClaimFlowTaskCommand(task.Id, ExpectedVersion: task.Version,
            IdempotencyKey: "mobile-claim-key-1");

        Assert.True(await sender.Send(command, default));
        Assert.True(await sender.Send(command, default));

        Assert.Equal([CounterSign1], (await TaskUsersAsync(fsql, task.Id)).Select(user => user.UserId));
        var claimed = await fsql.Select<FlowTask>().Where(item => item.Id == task.Id).FirstAsync();
        Assert.Equal(CounterSign1, claimed.ClaimedBy);
        Assert.Equal((task.Version ?? 1) + 1, claimed.Version.GetValueOrDefault());
        var receipt = await fsql.Select<FlowTaskWriteReceipt>()
            .Where(item => item.UserId == CounterSign1 && item.IdempotencyKey == "mobile-claim-key-1")
            .FirstAsync();
        Assert.Equal(FlowTaskWriteReceiptStatus.Completed, receipt.Status);
        Assert.Equal("boolean", receipt.ResultType);
        Assert.Equal("true", receipt.ResultJson);
    }

    [Fact]
    public async Task 移动认领_新键旧版本返回任务过期且不产生回执()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var sender = scope.ServiceProvider.GetRequiredService<Mediator.ISender>();
        var task = await StartCandidateTaskAsync(scope.ServiceProvider.GetRequiredService<WorkflowEngine>(),
            fsql, "mobile-claim-stale");
        _currentUser.LoginUser = User(CounterSign1);

        var error = await Assert.ThrowsAsync<ServiceException>(() => sender.Send(
            new ClaimFlowTaskCommand(task.Id, ExpectedVersion: (task.Version ?? 1) + 1,
                IdempotencyKey: "mobile-claim-key-2"), default).AsTask());

        Assert.Equal(ErrorCodes.TaskStale, error.ErrorCode);
        Assert.False(await fsql.Select<FlowTaskWriteReceipt>()
            .Where(item => item.IdempotencyKey == "mobile-claim-key-2").AnyAsync());
        var pending = await fsql.Select<FlowTask>().Where(item => item.Id == task.Id).FirstAsync();
        Assert.Null(pending.ClaimedBy);
        Assert.Equal(task.Version, pending.Version);
        Assert.Empty(await TaskUsersAsync(fsql, task.Id));
    }

    private async Task<FlowTask> StartLeaveToShortAsync(WorkflowEngine engine, IFreeSql fsql, string businessId)
    {
        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = businessId,
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id,
            SkipType = WorkflowSkipType.Pass
        }, default);
        return await SingleTaskAsync(fsql, instanceId, "short");
    }

    private async Task<FlowTask> StartCandidateTaskAsync(WorkflowEngine engine, IFreeSql fsql, string businessId)
    {
        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_fallback_candidate",
            BusinessId = businessId
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id,
            SkipType = WorkflowSkipType.Pass
        }, default);
        return await SingleTaskAsync(fsql, instanceId, "review");
    }
}