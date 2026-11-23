namespace MudAdmin.SharedKernel.Domain;

/// <summary>
/// 数据权限类型枚举（与源端 DataScopeType 1:1：1全部 2自定义 3本部门 4本部门及以下 5仅本人 6部门及以下或本人）。
/// 置于共享内核：Application（查询表达式）与 Infrastructure（JD 实现）共用。
/// </summary>
public enum DataScopeType
{
    /// <summary>全部数据权限</summary>
    All = 1,

    /// <summary>自定数据权限</summary>
    Custom = 2,

    /// <summary>部门数据权限</summary>
    Dept = 3,

    /// <summary>部门及以下数据权限</summary>
    DeptAndChild = 4,

    /// <summary>仅本人数据权限</summary>
    Self = 5,

    /// <summary>部门及以下或本人数据权限</summary>
    DeptAndChildOrSelf = 6
}
