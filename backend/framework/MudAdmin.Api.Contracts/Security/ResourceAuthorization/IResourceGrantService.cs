namespace MudAdmin.Api.Contracts.Security.ResourceAuthorization;

/// <summary>
/// 统一资源授权读写端口：所有资源级授权落 sys_resource_grant，模块不再自建 ACL 表。
/// 写路径由模块在事务内调用并由模块负责资源行锁/版本校验；本端口不持有业务版本。
/// </summary>
public interface IResourceGrantService
{
    /// <summary>读取某资源的直接授权（不含继承），用于编辑回显。</summary>
    Task<IReadOnlyList<ResourceGrantItem>> ListAsync(
        string resourceType, long resourceId, CancellationToken ct = default);

    /// <summary>
    /// 全量替换某资源的直接授权（物理删除后插入）。会按描述符校验主体类型与动作位，
    /// 并校验用户/角色/部门的启用状态；调用方负责事务与资源版本校验。
    /// </summary>
    Task ReplaceAsync(
        string resourceType, long resourceId,
        IReadOnlyList<ResourceGrantItem> items, CancellationToken ct = default);

    /// <summary>资源删除/彻底删除时清理授权行（批量）。</summary>
    Task DeleteAsync(
        string resourceType, IReadOnlyCollection<long> resourceIds, CancellationToken ct = default);

    /// <summary>资源复制/版本迁移时复制直接授权（不含继承）。</summary>
    Task CopyAsync(
        string resourceType, long sourceResourceId, long targetResourceId, CancellationToken ct = default);

    /// <summary>批量求值：返回每个资源在指定动作上的判定（含继承）。</summary>
    Task<IReadOnlyDictionary<long, ResourceGrantDecision>> EvaluateAsync(
        ResourceAccessDescriptor descriptor,
        IReadOnlyCollection<long> resourceIds,
        ResourceAccessContext context,
        long actionBit,
        CancellationToken ct = default);

    /// <summary>
    /// 返回当前主体在指定动作上被显式授权的资源 ID 集合（数组，可直接用于 FreeSql IN 表达式）。
    /// 内部委托 <see cref="EvaluateAsync"/>，不复制主体匹配逻辑。
    /// </summary>
    Task<long[]> GetGrantedResourceIdsAsync(
        ResourceAccessDescriptor descriptor,
        ResourceAccessContext context,
        long actionBit,
        CancellationToken ct = default);
}
