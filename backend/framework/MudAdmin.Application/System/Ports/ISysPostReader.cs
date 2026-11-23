namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 岗位读侧端口：写用例需要的跨聚合计数（部门下岗位数）。
/// 由 Infrastructure.ReadModels 实现。
/// </summary>
public interface ISysPostReader
{
    /// <summary>部门下岗位数量（源 countPostByDeptId；部门删除前置校验）</summary>
    Task<long> CountByDeptAsync(long deptId, CancellationToken ct = default);

    /// <summary>给定岗位中当前用户可见的数量（源 selectPostCount：用户授权岗位时的数据权限校验）</summary>
    Task<long> CountVisibleAsync(IReadOnlyCollection<long> postIds, CancellationToken ct = default);
}
