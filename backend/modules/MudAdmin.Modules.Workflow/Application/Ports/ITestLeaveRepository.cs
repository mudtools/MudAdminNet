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

    /// <summary>新增（主键由雪花算法回填）</summary>
    Task AddAsync(TestLeave leave, CancellationToken ct = default);

    /// <summary>在数据库层按创建人和可写状态条件修改，防止校验后状态/归属发生变化</summary>
    Task<bool> UpdateIfWritableAsync(TestLeave leave, IReadOnlyCollection<string> allowedStatuses,
        long? createBy, CancellationToken ct = default);

    /// <summary>按创建人和可写状态条件删除单条，返回是否实际命中</summary>
    Task<bool> DeleteIfWritableAsync(long id, IReadOnlyCollection<string> allowedStatuses,
        long? createBy, CancellationToken ct = default);

    /// <summary>按业务 id（请假单 id 字符串）回写状态：供流程状态变更回调使用</summary>
    Task<int> UpdateStatusByBusinessIdAsync(string businessId, string status, CancellationToken ct = default);
}
