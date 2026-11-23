using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>请假单仓储实现（对应源 TestLeaveMapper；表无 del_flag，删除为物理删除）</summary>
public sealed class TestLeaveRepository(IFreeSql fsql, TimeProvider timeProvider) : ITestLeaveRepository
{
    public async Task<TestLeave?> GetAsync(long id, CancellationToken ct = default)
        => await fsql.Select<TestLeave>().Where(a => a.Id == id).FirstAsync(ct);

    public async Task<IReadOnlyList<TestLeave>> GetListAsync(string? leaveType, int? startLeaveDays,
        int? endLeaveDays, CancellationToken ct = default)
        => await fsql.Select<TestLeave>()
            .WhereIf(!string.IsNullOrWhiteSpace(leaveType), a => a.LeaveType == leaveType)
            .WhereIf(startLeaveDays.HasValue, a => a.LeaveDays >= startLeaveDays!.Value)
            .WhereIf(endLeaveDays.HasValue, a => a.LeaveDays <= endLeaveDays!.Value)
            .OrderByDescending(a => a.CreateTime)
            .ToListAsync(ct);

    public async Task AddAsync(TestLeave leave, CancellationToken ct = default)
    {
        await fsql.Insert(leave).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(leave);
    }

    public async Task<bool> UpdateAsync(TestLeave leave, CancellationToken ct = default)
    {
        var affected = await fsql.Update<TestLeave>()
            .Set(a => a.ApplyCode, leave.ApplyCode)
            .Set(a => a.LeaveType, leave.LeaveType)
            .Set(a => a.StartDate, leave.StartDate)
            .Set(a => a.EndDate, leave.EndDate)
            .Set(a => a.LeaveDays, leave.LeaveDays)
            .Set(a => a.Remark, leave.Remark)
            .Set(a => a.Status, leave.Status)
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.Id == leave.Id)
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        AggregateEvents.MarkSaved(leave);
        return true;
    }

    public async Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? [.. ids];
        return idArray.Length == 0
            ? 0
            : await fsql.Delete<TestLeave>().Where(a => idArray.Contains(a.Id)).ExecuteAffrowsAsync(ct);
    }

    public async Task<int> UpdateStatusByBusinessIdAsync(string businessId, string status,
        CancellationToken ct = default)
    {
        if (!long.TryParse(businessId, out var leaveId))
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

/// <summary>
/// 请假单流程状态回调（对应源 TestLeaveServiceImpl.processHandler 的 ProcessEvent 监听）：
/// 流程进入草稿/待审/退回/完成/撤销/终止/作废时把状态回写到 test_leave.status。
/// 非请假业务（businessId 不是请假单 id）静默跳过。
/// </summary>
public sealed class TestLeaveProcessListener(ITestLeaveRepository repository) : IFlowProcessListener
{
    public async Task OnStatusChangedAsync(string businessId, string status, CancellationToken ct = default)
        => await repository.UpdateStatusByBusinessIdAsync(businessId, status, ct);
}
