namespace MudAdmin.Api.Contracts.Security.ResourceAuthorization;

/// <summary>
/// 资源继承解析端口（模块实现）：把资源展开为“自身 + 继承目标”，可跨资源类型。
/// 只做向上并集，不做覆盖/优先级；实现必须批量查询，禁止逐资源查库（避免 N+1）。
/// </summary>
public interface IResourceGrantInheritanceResolver
{
    /// <summary>支持的资源类型（与描述符一一对应）。</summary>
    string ResourceType { get; }

    /// <summary>批量解析资源的继承目标（含自身）。</summary>
    Task<IReadOnlyDictionary<long, IReadOnlyList<ResourceGrantTarget>>> ResolveTargetsAsync(
        IReadOnlyCollection<long> resourceIds, CancellationToken ct = default);
}
