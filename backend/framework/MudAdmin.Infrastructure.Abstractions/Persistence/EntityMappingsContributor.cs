using FreeSql;
using FreeSql.DataAnnotations;

namespace MudAdmin.Infrastructure.Abstractions.Persistence;

/// <summary>
/// 实体映射贡献者基类：统一 <see cref="IEntityMappingContributor"/> 契约，
/// 并提供受保护的 <see cref="Map{T}"/> 转发，避免各适配器重复书写全名。
/// </summary>
public abstract class EntityMappingsContributor : IEntityMappingContributor
{
    public abstract void Configure(IFreeSql fsql);

    protected static void Map<T>(IFreeSql fsql, string table, string[] ignored, Action<TableFluent<T>> configure)
        where T : class
        => EntityMappings.Map(fsql, table, ignored, configure);
}
