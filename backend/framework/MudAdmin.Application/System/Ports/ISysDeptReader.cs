namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 部门读侧端口：写用例需要的轻量校验查询（子部门/正常子部门计数）。
/// 只读、不参与聚合状态变更；由 Infrastructure.ReadModels 实现（FreeSql 投影）。
/// </summary>
public interface ISysDeptReader
{
    /// <summary>是否存在下级部门（源 hasChildByDeptId：parent_id = deptId）</summary>
    Task<long> CountChildrenAsync(long deptId, CancellationToken ct = default);

    /// <summary>正常状态的后代部门数（源 selectNormalChildrenDeptById：find_in_set + status=0）</summary>
    Task<long> CountNormalDescendantsAsync(long deptId, CancellationToken ct = default);

    /// <summary>按部门名称查主键（源 DeptExcelConverter：导入时名称→ID，找不到返回 null）</summary>
    Task<long?> GetIdByNameAsync(string deptName, CancellationToken ct = default);
}
