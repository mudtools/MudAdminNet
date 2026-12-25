using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;

namespace MudAdmin.Infrastructure.Abstractions.Persistence;

/// <summary>
/// 模块实体映射贡献点（docs/需求说明-01-系统基础设施.md）：业务模块程序集实现本接口声明自己的实体映射，
/// 并在 <c>Add{Module}</c> 中以 <c>TryAddEnumerable</c> 注册进 DI；组合根构建 FreeSql 实例时统一汇聚执行并自检。
/// 无组合根的宿主（工具/测试直建实例）仍可由持久化适配器按程序集清单扫描发现。
/// 本契约不出现 ORM 类型，模块无需依赖 FreeSql 即可声明映射。
/// </summary>
public interface IEntityMappingContributor
{
    void Configure(IEntityMappingContext mappings);
}

/// <summary>实体映射上下文：由持久化适配器实现，负责把声明落到具体 ORM。</summary>
public interface IEntityMappingContext
{
    /// <summary>声明单个实体的表名、忽略属性与列映射。</summary>
    void Map<T>(string table, IReadOnlyList<string> ignored,
        Action<IEntityMappingBuilder<T>> configure) where T : class;
}

/// <summary>单实体映射构建器。</summary>
public interface IEntityMappingBuilder<T> where T : class
{
    /// <summary>声明某一列的映射。</summary>
    [SuppressMessage("Naming", "CA1716:标识符不应与关键字冲突",
        Justification = "Property 是映射 DSL 的既有语义，与 FreeSql Fluent API 保持一致")]
    IEntityPropertyBuilder Property<TProperty>(Expression<Func<T, TProperty>> property);

    /// <summary>声明索引；<paramref name="fields"/> 为逗号分隔的列名。</summary>
    void Index(string name, string fields, bool isUnique = false);
}

/// <summary>单列映射构建器（链式）。</summary>
public interface IEntityPropertyBuilder
{
    IEntityPropertyBuilder Name(string name);

    IEntityPropertyBuilder IsPrimary(bool value);

    IEntityPropertyBuilder IsIdentity(bool value);

    IEntityPropertyBuilder IsNullable(bool value);

    IEntityPropertyBuilder StringLength(int length);

    IEntityPropertyBuilder Position(int position);
}
