using FreeSql;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Demo;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>请假提交经真实 SQLite 发起链路传递设计修订号，验证过期凭据在发起守卫处失败。</summary>
public sealed partial class FlowEngineSqliteTests
{
    private static readonly DateTime LeaveRevisionStartDate = new(2026, 11, 18, 9, 0, 0, DateTimeKind.Unspecified);

    [Fact]
    public async Task 请假提交_携带最新修订号可经发起守卫创建实例()
    {
        using var scope = _provider!.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var leaves = scope.ServiceProvider.GetRequiredService<ITestLeaveRepository>();
        _currentUser.LoginUser = User(Initiator);
        var context = await mediator.Send(new GetFlowStartContextQuery(TestLeaveCodes.DefaultFlowCode), default);
        var leave = await SeedRevisionLeaveAsync(leaves, default);

        var vo = await mediator.Send(new SubmitTestLeaveCommand(LeaveRevisionBody(leave.Id, context.DesignRevision)),
            default);

        Assert.Equal(leave.Id, vo.Id);
        var instance = await fsql.Select<FlowInstance>()
            .Where(a => a.BusinessId == TestLeaveCodes.BusinessIdOf(leave.Id))
            .FirstAsync();
        Assert.NotNull(instance);
        Assert.Equal(context.DefinitionId, instance.DefinitionId);
    }

    [Fact]
    public async Task 请假提交_修订号过期时由发起守卫拒绝且不创建实例()
    {
        using var scope = _provider!.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var leaves = scope.ServiceProvider.GetRequiredService<ITestLeaveRepository>();
        _currentUser.LoginUser = User(Initiator);
        var context = await mediator.Send(new GetFlowStartContextQuery(TestLeaveCodes.DefaultFlowCode), default);
        var leave = await SeedRevisionLeaveAsync(leaves, default);
        await fsql.Update<FlowDefinition>()
            .SetRaw("design_revision = design_revision + 1")
            .Where(a => a.Id == context.DefinitionId)
            .ExecuteAffrowsAsync();

        var error = await Assert.ThrowsAsync<WorkflowRevisionConflictException>(async () =>
            await mediator.Send(new SubmitTestLeaveCommand(LeaveRevisionBody(leave.Id, context.DesignRevision)),
                default));

        Assert.Equal(ErrorCodes.WorkflowRevisionConflict, error.ErrorCode);
        Assert.Contains("刷新", error.Message, StringComparison.Ordinal);
        Assert.False(await fsql.Select<FlowInstance>()
            .Where(a => a.BusinessId == TestLeaveCodes.BusinessIdOf(leave.Id))
            .AnyAsync());
    }

    [Fact]
public async Task 设计器保存_返回落库修订号且可连续保存()
{
    using var scope = _provider!.CreateScope();
    var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
    var repository = scope.ServiceProvider.GetRequiredService<IFlowDefinitionRepository>();
    _currentUser.LoginUser = User(Initiator);
    var json = await BuildDefJsonAsync(repository, 3);
    json.FlowName = "定时启动流程-改";

    var first = await mediator.Send(new SaveDesignerDefinitionCommand(new DesignerSaveBo
    {
        ExpectedRevision = "0",
        Definition = json,
        Form = new DesignerSaveFormBo { Mode = "NONE" }
    }), default);

    Assert.Equal("1", first.Revision);
    var saved = (await repository.GetAsync(3, default))!;
    Assert.Equal(1L, saved.DesignRevision);
    Assert.Equal("定时启动流程-改", saved.FlowName);

    // 前端把响应 revision 原样回传，第二次保存必须仍命中 CAS
    json.FlowName = "定时启动流程-再改";
    var second = await mediator.Send(new SaveDesignerDefinitionCommand(new DesignerSaveBo
    {
        ExpectedRevision = first.Revision,
        Definition = json,
        Form = new DesignerSaveFormBo { Mode = "NONE" }
    }), default);

    Assert.Equal("2", second.Revision);
    Assert.Equal(2L, (await repository.GetAsync(3, default))!.DesignRevision);
}

private static async Task<TestLeave> SeedRevisionLeaveAsync(ITestLeaveRepository repository,
        CancellationToken cancellationToken)
    {
        var leave = TestLeave.Create("事假", LeaveRevisionStartDate, LeaveRevisionStartDate.AddDays(1),
            "修订号联调", WorkflowStatus.Draft);
        leave.Id = 9001;
        leave.ApplyCode = "LEAVE-20261118-0001";
        leave.CreateBy = Initiator;
        await repository.AddAsync(leave, cancellationToken);
        return leave;
    }

    private static TestLeaveBo LeaveRevisionBody(long leaveId, string expectedRevision) => new()
    {
        Id = leaveId,
        LeaveType = "事假",
        StartDate = LeaveRevisionStartDate,
        EndDate = LeaveRevisionStartDate.AddDays(1),
        ExpectedRevision = expectedRevision
    };
}
