using System.Reflection;
using FreeSql;
using RuoYi.SharedKernel.Utils;

namespace RuoYi.Infrastructure.Persistence;

/// <summary>
/// FreeSql 实体映射注册（领域层零 ORM 依赖，映射统一在此登记，docs §5.2）。
/// 实体清单由各业务模块通过 <see cref="IPersistenceModule"/> 声明（<c>Persistence/Modules</c>），
/// 本类只负责合并清单并注入命名/主键规则，不再硬编码具体实体：
///   - 表名/列名：构建器 UseNameConvert(PascalCaseToUnderscoreWithLower) 全局自动蛇形；
///   - 主键：Aop.ConfigEntityProperty 事件按约定注入（Id / 首个 *Id；复合表为全部 *Id），
///     并构造一次 SELECT 解析做**无 DB 依赖**的元数据预热。
/// </summary>
public static class EntityModelMapper
{
    /// <summary>注册实体映射并预热元数据（纯内存计算，不触碰数据库）</summary>
    public static void RegisterAll(IFreeSql fsql, IEnumerable<IPersistenceModule> modules)
    {
        var moduleList = modules.ToList();
        var known = moduleList.SelectMany(module => module.Entities).ToHashSet();
        var compositeKeyTables = moduleList.SelectMany(module => module.CompositeKeyTables).ToHashSet();

        // 表名（通常由命名转换自动完成；此处保底 + 显式兜底）
        fsql.Aop.ConfigEntity += (_, e) =>
        {
            if (known.Contains(e.EntityType))
            {
                e.ModifyResult.Name ??= ToSnakeCase(e.EntityType.Name);
            }
        };

        // 主键约定注入
        fsql.Aop.ConfigEntityProperty += (_, e) =>
        {
            if (!known.Contains(e.EntityType))
            {
                return;
            }
            if (IsPrimaryKey(e.EntityType, e.Property, compositeKeyTables))
            {
                e.ModifyResult.IsPrimary = true;
            }
        };

        // 元数据预热（无 DB 依赖）：构造一个简单 SELECT 并解析其表达式树，
        // 触发 ConfigEntity/ConfigEntityProperty 事件使表名/主键映射冻结。
        // 注意：不能用 CodeFirst.GetComparisonDDLStatements —— 它会连库读取 Schema，启动阶段即失败。
        foreach (var type in known)
        {
            try
            {
                fsql.Select<object>().AsType(type).Limit(1).ToSql();
            }
            catch (Exception)
            {
                // 预热仅用于提前触发映射事件；个别实体（如缺少主键的关联表）失败不影响后续运行期解析
            }
        }
    }

    /// <summary>
    /// 主键判定：
    /// 复合表 → 所有 *Id 属性均为主键；
    /// 普通表 → 按声明顺序首个 Id/*Id（ParentId 等非主键在首主键之后，不会误判）。
    /// </summary>
    private static bool IsPrimaryKey(Type entityType, PropertyInfo property, IReadOnlySet<Type> compositeKeyTables)
    {
        if (compositeKeyTables.Contains(entityType))
        {
            return property.Name.EndsWith("Id", StringComparison.Ordinal);
        }

        var primary = entityType.GetProperties()
            .FirstOrDefault(p => p.Name == "Id" || p.Name.EndsWith("Id", StringComparison.Ordinal));
        return primary is not null && property == primary;
    }

    /// <summary>PascalCase → snake_case（兜底用，与构建器命名转换一致）</summary>
    public static string ToSnakeCase(string name) => StringUtils.ToUnderScoreCase(name);
}
