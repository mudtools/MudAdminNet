namespace MudAdmin.Api.Contracts.Security;

/// <summary>
/// 数据权限范围解析端口（对应源 ISysDataScopeService / @sdss）：
/// 自定义范围 → 角色可访问部门；部门及以下 → 部门树后代集合。
/// 属于应用/基础设施协作的服务端口，故不放在领域层（领域层只保留 DataScopeType 枚举）。
/// 实现见 Infrastructure.Persistence.DataPermission.DataScopeService。
/// </summary>
public interface IDataScopeService
{
    /// <summary>自定义数据权限：角色可访问的部门ID列表（sys_role_dept）</summary>
    Task<IReadOnlyList<long>> GetRoleCustomAsync(long roleId, CancellationToken ct = default);

    /// <summary>本部门及以下：部门及其全部子孙部门ID列表</summary>
    Task<IReadOnlyList<long>> GetDeptAndChildAsync(long deptId, CancellationToken ct = default);
}
