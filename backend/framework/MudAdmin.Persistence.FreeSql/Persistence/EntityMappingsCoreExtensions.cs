using FreeSql;

using MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;

namespace MudAdmin.Persistence.FreeSql.Persistence;

/// <summary>
/// 适配器内置映射的便捷入口：只装配核心映射（System/Outbox/Inbox），
/// 不扫描业务模块；宿主与映射门禁需要模块贡献时走 Abstractions 的全参重载。
/// </summary>
public static class EntityMappingsCoreExtensions
{
    public static IFreeSql ConfigureCoreEntityMappings(this IFreeSql fsql)
        => MudAdmin.Infrastructure.Abstractions.Persistence.EntityMappings.ConfigureEntityMappings(
            fsql, typeof(SystemEntityMappings).Assembly);
}
