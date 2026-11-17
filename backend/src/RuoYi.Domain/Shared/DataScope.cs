using RuoYi.SharedKernel.Utils;

namespace RuoYi.Domain.Shared;

/// <summary>
/// 数据权限类型枚举（与源端 DataScopeType 1:1：1全部 2自定义 3本部门 4本部门及以下 5仅本人 6部门及以下或本人）。
/// 置于领域共享层：Application（查询表达式）与 Infrastructure（JD 实现）共用。
/// </summary>
public enum DataScopeType
{
    /// <summary>全部数据权限</summary>
    ALL = 1,

    /// <summary>自定数据权限</summary>
    CUSTOM = 2,

    /// <summary>部门数据权限</summary>
    DEPT = 3,

    /// <summary>部门及以下数据权限</summary>
    DEPT_AND_CHILD = 4,

    /// <summary>仅本人数据权限</summary>
    SELF = 5,

    /// <summary>部门及以下或本人数据权限</summary>
    DEPT_AND_CHILD_OR_SELF = 6
}

public static class DataScopeTypeExtensions
{
    public static DataScopeType? FindByCode(string? code)
    {
        if (StringUtils.IsBlank(code) || !int.TryParse(code, out var v))
        {
            return null;
        }
        return Enum.IsDefined(typeof(DataScopeType), v) ? (DataScopeType)v : null;
    }
}

/// <summary>
/// 数据权限服务（对应源 ISysDataScopeService / @sdss）：
/// getRoleCustom(roleId) → 自定义范围内的部门ID列表；getDeptAndChild(deptId) → 部门及以下ID列表。
/// 实现（Infrastructure.DataScopeService）负责查询 sys_role_dept / sys_dept 树。
/// </summary>
public interface IDataScopeService
{
    /// <summary>自定义数据权限：角色可访问的部门ID列表（sys_role_dept）</summary>
    Task<IReadOnlyList<long>> GetRoleCustomAsync(long roleId, CancellationToken ct = default);

    /// <summary>本部门及以下：部门及其全部子孙部门ID列表</summary>
    Task<IReadOnlyList<long>> GetDeptAndChildAsync(long deptId, CancellationToken ct = default);
}