using System.Globalization;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.Modules.Workflow.ReadModels;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>新增请假单（对应源 POST /workflow/leave；返回落库后的请假单）</summary>
public sealed record AddTestLeaveCommand(TestLeaveBo Body) : ICommand<TestLeaveVo>, ITransactionalCommand;

/// <summary>修改请假单（对应源 PUT /workflow/leave）</summary>
public sealed record UpdateTestLeaveCommand(TestLeaveBo Body) : ICommand<TestLeaveVo>, ITransactionalCommand;

/// <summary>批量删除请假单（对应源 DELETE /workflow/leave/{ids}；物理删除并级联清理流程实例）</summary>
public sealed record DeleteTestLeaveCommand(long[] Ids) : ICommand<bool>, ITransactionalCommand;

/// <summary>提交请假单并同步发起流程（对应源 POST /workflow/leave/submitAndFlowStart）</summary>
public sealed record SubmitTestLeaveCommand(TestLeaveBo Body) : ICommand<TestLeaveVo>, ITransactionalCommand;

/// <summary>请假单转 VO（供新增/修改/提交回显）</summary>
internal static class TestLeaveMapper
{
    public static TestLeaveVo ToVo(TestLeave leave, string? flowCode = null)
        => TestLeaveProjection.Map(leave, flowCode);
}

/// <summary>
/// 请假示例的取号入口：规则编码在系统「单据规则」页维护（建议日期 + 流水段）；
/// 规则不存在/停用/模板非法时由生成器抛业务异常，提示先配置规则。
/// </summary>
public static class TestLeaveCodes
{
    /// <summary>请假申请编号规则编码</summary>
    public const string LeaveApplyRuleCode = "LEAVE_APPLY";

    public static async Task<string> NextAsync(IBillCodeGenerator billCodes, CancellationToken cancellationToken)
        => (await billCodes.NextAsync(new BillCodeRequest(LeaveApplyRuleCode), cancellationToken)).Code;
}

/// <summary>新增 Handler（源 insertByBo：天数按起止日计算，状态缺省草稿；编号服务端取号）</summary>
public sealed class AddTestLeaveCommandHandler(ITestLeaveRepository repository, IBillCodeGenerator billCodes)
    : ICommandHandler<AddTestLeaveCommand, TestLeaveVo>
{
    public async ValueTask<TestLeaveVo> Handle(AddTestLeaveCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var leave = TestLeave.Create(body.LeaveType, body.StartDate, body.EndDate, body.Remark, body.Status);
        leave.ApplyCode = await TestLeaveCodes.NextAsync(billCodes, cancellationToken);
        await repository.AddAsync(leave, cancellationToken);
        return TestLeaveMapper.ToVo(leave);
    }
}

/// <summary>修改 Handler（源 updateByBo：起止日变化重算天数）</summary>
public sealed class UpdateTestLeaveCommandHandler(ITestLeaveRepository repository)
    : ICommandHandler<UpdateTestLeaveCommand, TestLeaveVo>
{
    public async ValueTask<TestLeaveVo> Handle(UpdateTestLeaveCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.Id is not { } id)
        {
            throw new ServiceException("主键不能为空");
        }

        var leave = await repository.GetAsync(id, cancellationToken) ?? throw new ServiceException("请假单不存在，无法修改");
        leave.UpdateDetails(body.LeaveType, body.StartDate, body.EndDate, body.Remark, body.Status);

        if (!await repository.UpdateAsync(leave, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return TestLeaveMapper.ToVo(leave);
    }
}

/// <summary>删除 Handler（源 deleteWithValidByIds：物理删除 + 级联删除流程实例）</summary>
public sealed class DeleteTestLeaveCommandHandler(ITestLeaveRepository repository, WorkflowEngine engine)
    : ICommandHandler<DeleteTestLeaveCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteTestLeaveCommand command, CancellationToken cancellationToken)
    {
        var ids = command.Ids.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return false;
        }

        var deleted = await repository.DeleteAsync(ids, cancellationToken);
        await engine.DeleteByBusinessIdsAsync(ids.Select(id => id.ToString(CultureInfo.CurrentCulture)).ToArray(), cancellationToken);
        return deleted > 0;
    }
}

/// <summary>
/// 提交并起流程 Handler（源 submitAndFlowStart）：落库 → 调引擎发起（缺省流程编码见 <see cref="DefaultFlowCode"/>）→
/// 状态由流程回调回写。已有实例（撤回/退回后再提交）沿用同一 businessId，引擎按业务 id 幂等定位。
/// </summary>
public sealed class SubmitTestLeaveCommandHandler(ITestLeaveRepository repository, WorkflowEngine engine,
    IBillCodeGenerator billCodes)
    : ICommandHandler<SubmitTestLeaveCommand, TestLeaveVo>
{
    /// <summary>缺省流程编码，与安装种子写入的请假示例流程 flow_code 一致（见 <c>WorkflowInstallSeedContributor</c>）</summary>
    public const string DefaultFlowCode = "demo_leave";

    public async ValueTask<TestLeaveVo> Handle(SubmitTestLeaveCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        TestLeave leave;
        if (body.Id is { } id)
        {
            leave = await repository.GetAsync(id, cancellationToken) ?? throw new ServiceException("请假单不存在，无法提交");
            leave.UpdateDetails(body.LeaveType, body.StartDate, body.EndDate, body.Remark, body.Status);
            await repository.UpdateAsync(leave, cancellationToken);
        }
        else
        {
            leave = TestLeave.Create(body.LeaveType, body.StartDate, body.EndDate, body.Remark, body.Status);
            leave.ApplyCode = await TestLeaveCodes.NextAsync(billCodes, cancellationToken);
            await repository.AddAsync(leave, cancellationToken);
        }

        var flowCode = string.IsNullOrWhiteSpace(body.FlowCode) ? DefaultFlowCode : body.FlowCode!;
        await engine.StartAsync(new FlowStartBo
        {
            FlowCode = flowCode,
            BusinessId = leave.Id.ToString(CultureInfo.CurrentCulture),
            BusinessCode = leave.ApplyCode,
            BusinessTitle = $"{leave.LeaveType} {leave.LeaveDays}天",
            Variables = new Dictionary<string, object?>
            {
                ["leaveDays"] = leave.LeaveDays,
                ["leaveType"] = leave.LeaveType,
                ["remark"] = leave.Remark
            }
        }, cancellationToken);

        return TestLeaveMapper.ToVo(leave, flowCode);
    }
}
