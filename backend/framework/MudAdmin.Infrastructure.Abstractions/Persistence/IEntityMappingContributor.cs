namespace MudAdmin.Infrastructure.Abstractions.Persistence;

/// <summary>
/// 模块实体映射贡献点（docs §3 D6）：业务模块程序集实现本接口声明自己的实体映射，
/// 宿主把模块程序集清单传给 AddMudAdminInfrastructure → AddMudAdminFreeSql，
/// ConfigureEntityMappings 扫描并执行全部贡献者后统一自检（Validate）。
/// 依赖 FreeSql 类型，故定义在 Infrastructure 而非 Contracts；模块引用 Infrastructure 即可实现。
/// </summary>
public interface IEntityMappingContributor
{
    void Configure(IFreeSql fsql);
}