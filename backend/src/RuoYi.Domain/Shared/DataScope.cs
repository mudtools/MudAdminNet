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

// 说明：数据权限解析端口（IDataScopeService）属于应用/基础设施协作契约，已上移到
// RuoYi.Api.Contracts.Security；领域层只保留 DataScopeType 枚举与编码解析扩展。