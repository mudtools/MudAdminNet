using FreeSql;
using FreeSql.DataAnnotations;

using MudAdmin.Infrastructure.Abstractions.Persistence;

namespace MudAdmin.Persistence.FreeSql.Persistence;

/// <summary>
/// 核心映射基类（仅 Persistence 内部使用）：核心映射保留完整 FreeSql Fluent 能力，
/// 不参与模块侧 ORM 无关的 <see cref="IEntityMappingContributor"/> 扫描。
/// </summary>
public abstract class FreeSqlEntityMappingsContributor
{
    public abstract void Configure(IFreeSql fsql);

    protected static void Map<T>(IFreeSql fsql, string table, string[] ignored,
        Action<TableFluent<T>> configure) where T : class
        => FreeSqlEntityMappings.Map(fsql, table, ignored, configure);
}
