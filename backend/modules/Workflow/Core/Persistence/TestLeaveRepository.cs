using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Application.Demo;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>请假单仓储实现（表无 del_flag，删除为物理删除）</summary>
public sealed class TestLeaveRepository(IFreeSql fsql, TimeProvider timeProvider) : ITestLeaveRepository
{
    public async Task<TestLeave?> GetAsync(long id, CancellationToken ct = default)
        => await fsql.Select<TestLeave>().Where(a => a.Id == id).FirstAsync(ct);

    public async Task AddAsync(TestLeave leave, CancellationToken ct = default)
    {
        await fsql.Insert(leave).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(leave);
    }

    public async Task<bool> UpdateIfWritableAsync(TestLeave leave, IReadOnlyCollection<string> allowedStatuses,
        long? createBy, CancellationToken ct = default)
    {
        var select = fsql.Update<TestLeave>()
            .Set(a => a.ApplyCode, leave.ApplyCode)
            .Set(a => a.LeaveType, leave.LeaveType)
            .Set(a => a.StartDate, leave.StartDate)
            .Set(a => a.EndDate, leave.EndDate)
            .Set(a => a.LeaveDays, leave.LeaveDays)
            .Set(a => a.Remark, leave.Remark)
            .Set(a => a.Status, leave.Status)
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.Id == leave.Id && allowedStatuses.Contains(a.Status));
        if (createBy is { } ownerId)
        {
            select = select.Where(a => a.CreateBy == ownerId);
        }

        var affected = await select.ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            return false;
        }

        AggregateEvents.MarkSaved(leave);
        return true;
    }

    public async Task<bool> DeleteIfWritableAsync(long id, IReadOnlyCollection<string> allowedStatuses,
        long? createBy, CancellationToken ct = default)
    {
        var select = fsql.Delete<TestLeave>()
            .Where(a => a.Id == id && allowedStatuses.Contains(a.Status));
        if (createBy is { } ownerId)
        {
            select = select.Where(a => a.CreateBy == ownerId);
        }
        return await select.ExecuteAffrowsAsync(ct) > 0;
    }

    public async Task<int> UpdateStatusByBusinessIdAsync(string businessId, string status,
        CancellationToken ct = default)
    {
        if (!TestLeaveCodes.TryParseBusinessId(businessId, out var leaveId))
        {
            return 0;
        }

        return await fsql.Update<TestLeave>()
            .Set(a => a.Status, status)
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.Id == leaveId)
            .ExecuteAffrowsAsync(ct);
    }
}

/// <summary>请假单业务状态回写：只处理请假示例流程命名空间内的业务号，避免其它模块同号误写。</summary>
public sealed class TestLeaveStatusSink(ITestLeaveRepository repository, IFreeSql fsql) : IBusinessStatusSink
{
    public async Task OnStatusChangedAsync(BusinessStatusChange change, CancellationToken ct = default)
    {
        if (!TestLeaveCodes.TryParseBusinessId(change.BusinessId, out _))
        {
            return;
        }
        var belongsToLeave = await fsql.Select<FlowDefinition>()
            .Where(definition => definition.Id == change.DefinitionId
                                 && definition.FlowCode == TestLeaveCodes.DefaultFlowCode)
            .AnyAsync(ct);
        if (!belongsToLeave)
        {
            return;
        }
        await repository.UpdateStatusByBusinessIdAsync(change.BusinessId, change.FlowStatus, ct);
    }
}
