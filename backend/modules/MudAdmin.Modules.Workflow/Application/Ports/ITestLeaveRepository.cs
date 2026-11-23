using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Ports;

/// <summary>
/// 请假单仓储端口（对应源 TestLeaveMapper）。
/// 表无 del_flag：删除为物理删除（与源 deleteByIds 一致）。
/// </summary>
public interface ITestLeaveRepository
{
    /// <summary>按主键加载</summary>
    Task<TestLeave?> GetAsync(long id, CancellationToken ct = default);

    /// <summary>按条件加载列表（请假类型等值 + 天数区间，创建时间倒序）</summary>
    Task<IReadOnlyList<TestLeave>> GetListAsync(string? leaveType, int? startLeaveDays, int? endLeaveDays,
        CancellationToken ct = default);

    /// <summary>新增（主键由雪花算法回填）</summary>
    Task AddAsync(TestLeave leave, CancellationToken ct = default);

    /// <summary>修改业务字段</summary>
    Task<bool> UpdateAsync(TestLeave leave, CancellationToken ct = default);

    /// <summary>批量物理删除</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default);

    /// <summary>按业务 id（请假单 id 字符串）回写状态：供流程状态变更回调使用</summary>
    Task<int> UpdateStatusByBusinessIdAsync(string businessId, string status, CancellationToken ct = default);
}
