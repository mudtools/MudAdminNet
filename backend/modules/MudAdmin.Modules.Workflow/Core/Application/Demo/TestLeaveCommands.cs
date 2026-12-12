using System.Globalization;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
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

    public const string DefaultFlowCode = "demo_leave";

    private const string BusinessIdPrefix = "leave:";

    public static string BusinessIdOf(long leaveId)
        => $"{BusinessIdPrefix}{leaveId.ToString(CultureInfo.InvariantCulture)}";

    public static bool TryParseBusinessId(string? businessId, out long leaveId)
    {
        leaveId = 0;
        return businessId is { } value
               && value.StartsWith(BusinessIdPrefix, StringComparison.Ordinal)
               && long.TryParse(value[BusinessIdPrefix.Length..], NumberStyles.None,
                   CultureInfo.InvariantCulture, out leaveId)
               && leaveId > 0;
    }

    public static async Task<string> NextAsync(IBillCodeGenerator billCodes, CancellationToken cancellationToken)
        => (await billCodes.NextAsync(new BillCodeRequest(LeaveApplyRuleCode), cancellationToken)).Code;
}

/// <summary>
/// 请假单写权限：仅创建人或管理员可操作，且只能修改/提交/删除草稿、已撤销、已退回单据。
/// 状态只能由流程状态回写端口推进，普通表单请求不得直接指定新状态。
/// </summary>
internal static class TestLeaveWriteAccess
{
    internal static readonly IReadOnlyList<string> MutableStatuses =
        [WorkflowStatus.Draft, WorkflowStatus.Cancel, WorkflowStatus.Back];

    internal static async Task<TestLeave> LoadWritableAsync(ITestLeaveRepository repository, long id,
        ICurrentUser currentUser, string action, CancellationToken cancellationToken)
    {
        var leave = await repository.GetAsync(id, cancellationToken)
                   ?? throw new ServiceException($"请假单不存在，无法{action}");
        if (!currentUser.IsAdmin)
        {
            if (currentUser.UserId is not { } userId)
            {
                throw new NotLoginException();
            }
            if (leave.CreateBy != userId)
            {
                // 不区分不存在和无操作权限，避免通过批量接口探测他人单据。
                throw new ServiceException("请假单不存在");
            }
        }

        if (!MutableStatuses.Contains(leave.Status))
        {
            throw new ServiceException($"当前状态不允许{action}请假单");
        }
        return leave;
    }

    internal static long? WriteOwner(ICurrentUser currentUser)
        => currentUser.IsAdmin ? null : currentUser.UserId;
}

/// <summary>新增 Handler（源 insertByBo：天数按起止日计算，状态缺省草稿；编号服务端取号）</summary>
public sealed class AddTestLeaveCommandHandler(ITestLeaveRepository repository, IBillCodeGenerator billCodes)
    : ICommandHandler<AddTestLeaveCommand, TestLeaveVo>
{
    public async ValueTask<TestLeaveVo> Handle(AddTestLeaveCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var leave = TestLeave.Create(body.LeaveType, body.StartDate, body.EndDate, body.Remark,
            WorkflowStatus.Draft);
        leave.ApplyCode = await TestLeaveCodes.NextAsync(billCodes, cancellationToken);
        await repository.AddAsync(leave, cancellationToken);
        return TestLeaveMapper.ToVo(leave);
    }
}

/// <summary>修改 Handler（源 updateByBo：起止日变化重算天数）</summary>
public sealed class UpdateTestLeaveCommandHandler(ITestLeaveRepository repository, ICurrentUser currentUser)
    : ICommandHandler<UpdateTestLeaveCommand, TestLeaveVo>
{
    public async ValueTask<TestLeaveVo> Handle(UpdateTestLeaveCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.Id is not { } id)
        {
            throw new ServiceException("主键不能为空");
        }

        var leave = await TestLeaveWriteAccess.LoadWritableAsync(repository, id, currentUser, "修改", cancellationToken);
        leave.UpdateDetails(body.LeaveType, body.StartDate, body.EndDate, body.Remark, leave.Status);

        if (!await repository.UpdateIfWritableAsync(leave, TestLeaveWriteAccess.MutableStatuses,
                TestLeaveWriteAccess.WriteOwner(currentUser), cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return TestLeaveMapper.ToVo(leave);
    }
}

/// <summary>删除 Handler（源 deleteWithValidByIds：物理删除 + 级联删除流程实例）</summary>
public sealed class DeleteTestLeaveCommandHandler(ITestLeaveRepository repository, WorkflowEngine engine,
    ICurrentUser currentUser)
    : ICommandHandler<DeleteTestLeaveCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteTestLeaveCommand command, CancellationToken cancellationToken)
    {
        var ids = command.Ids.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return false;
        }

        // 先整批校验，避免合法 ID 已删除而后续 ID 越权导致部分级联；事务保证条件删除失败时整体回滚。
        foreach (var id in ids)
        {
            await TestLeaveWriteAccess.LoadWritableAsync(repository, id, currentUser, "删除", cancellationToken);
        }

        var deletedIds = new List<long>(ids.Length);
        foreach (var id in ids)
        {
            if (!await repository.DeleteIfWritableAsync(id, TestLeaveWriteAccess.MutableStatuses,
                    TestLeaveWriteAccess.WriteOwner(currentUser), cancellationToken))
            {
                throw new ConcurrencyConflictException();
            }
            deletedIds.Add(id);
        }
        if (deletedIds.Count == 0)
        {
            return false;
        }

        // 只级联本次条件删除实际命中的单据，绝不能把请求中的越权/失效 ID 传给流程引擎。
        await engine.DeleteByBusinessIdsAsync(
            deletedIds.Select(TestLeaveCodes.BusinessIdOf).ToArray(), TestLeaveCodes.DefaultFlowCode, cancellationToken);
        return true;
    }
}

/// <summary>
/// 提交并起流程 Handler（源 submitAndFlowStart）：落库 → 调引擎发起（缺省流程编码见 <see cref="TestLeaveCodes.DefaultFlowCode"/>）→
/// 状态由流程回调回写。已有实例（撤回/退回后再提交）沿用同一 businessId，引擎按业务 id 幂等定位。
/// </summary>
public sealed class SubmitTestLeaveCommandHandler(ITestLeaveRepository repository, WorkflowEngine engine,
    IBillCodeGenerator billCodes, ICurrentUser currentUser)
    : ICommandHandler<SubmitTestLeaveCommand, TestLeaveVo>
{
    public async ValueTask<TestLeaveVo> Handle(SubmitTestLeaveCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        TestLeave leave;
        if (body.Id is { } id)
        {
            leave = await TestLeaveWriteAccess.LoadWritableAsync(repository, id, currentUser, "提交", cancellationToken);
            leave.UpdateDetails(body.LeaveType, body.StartDate, body.EndDate, body.Remark, leave.Status);
            if (!await repository.UpdateIfWritableAsync(leave, TestLeaveWriteAccess.MutableStatuses,
                    TestLeaveWriteAccess.WriteOwner(currentUser), cancellationToken))
            {
                throw new ConcurrencyConflictException();
            }
        }
        else
        {
            // 客户端状态不可信，新建提交单据也必须先落为草稿，状态只由流程回写端口推进。
            leave = TestLeave.Create(body.LeaveType, body.StartDate, body.EndDate, body.Remark,
                WorkflowStatus.Draft);
            leave.ApplyCode = await TestLeaveCodes.NextAsync(billCodes, cancellationToken);
            await repository.AddAsync(leave, cancellationToken);
        }

        await engine.StartAsync(new FlowStartBo
        {
            FlowCode = TestLeaveCodes.DefaultFlowCode,
            ExpectedRevision = body.ExpectedRevision,
            BusinessId = TestLeaveCodes.BusinessIdOf(leave.Id),
            BusinessCode = leave.ApplyCode,
            BusinessTitle = $"{leave.LeaveType} {leave.LeaveDays}天",
            Variables = new Dictionary<string, object?>
            {
                ["leaveDays"] = leave.LeaveDays,
                ["leaveType"] = leave.LeaveType,
                ["remark"] = leave.Remark
            }
        }, cancellationToken);

        return TestLeaveMapper.ToVo(leave, TestLeaveCodes.DefaultFlowCode);
    }
}
