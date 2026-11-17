using FreeSql;
using FreeSql.DataAnnotations;
using RuoYi.Domain.Common;
using RuoYi.Domain.Demo;
using RuoYi.Domain.Gen;
using RuoYi.Domain.System;
using RuoYi.SharedKernel.Utils;

namespace RuoYi.Infrastructure.Persistence;

/// <summary>
/// FreeSql 实体映射注册（领域层零 ORM 依赖，映射统一在此登记，docs §5.2）。
/// FreeSql 3.5.311 命名机制：
///   - 表名/列名：构建器 UseNameConvert(PascalCaseToUnderscoreWithLower) 全局自动蛇形（SysUser→sys_user, NickName→nick_name）；
///   - 主键：Aop.ConfigEntityProperty 事件按约定注入（Id / 首个 *Id / 复合主键关联表），
///     并调用 GetComparisonDDLStatements(type) 做**无 DB 依赖**的元数据预热，冻结映射结果。
/// </summary>
public static class EntityModelMapper
{
    private static readonly IReadOnlyList<Type> Entities =
    [
        // System
        typeof(SysUser), typeof(SysRole), typeof(SysMenu), typeof(SysDept), typeof(SysPost),
        typeof(SysUserRole), typeof(SysRoleMenu), typeof(SysRoleDept), typeof(SysUserPost),
        typeof(SysDictType), typeof(SysDictData), typeof(SysConfig), typeof(SysNotice), typeof(SysMessage),
        typeof(SysOperLog), typeof(SysLoginInfo), typeof(SysClient), typeof(SysOss), typeof(SysOssConfig), typeof(SysSocial),
        // Gen / Demo
        typeof(GenTable), typeof(GenTableColumn), typeof(TestDemo), typeof(TestTree)
    ];

    /// <summary>复合主键关联表（两个 *Id 均为主键）</summary>
    private static readonly IReadOnlySet<Type> CompositeKeyTables = new HashSet<Type>
    {
        typeof(SysUserRole), typeof(SysRoleMenu), typeof(SysRoleDept), typeof(SysUserPost)
    };

    /// <summary>注册实体映射并预热元数据（纯内存计算，不触碰数据库）</summary>
    public static void RegisterAll(IFreeSql fsql)
    {
        var known = new HashSet<Type>(Entities);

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
            if (IsPrimaryKey(e.EntityType, e.Property))
            {
                e.ModifyResult.IsPrimary = true;
            }
        };

        // 元数据预热（无 DB 依赖）：构造一个简单 SELECT 并解析其表达式树，
        // 触发 ConfigEntity/ConfigEntityProperty 事件使表名/主键映射冻结。
        // 注意：不能用 CodeFirst.GetComparisonDDLStatements —— 它会连库读取 Schema，启动阶段即失败。
        foreach (var type in Entities)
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

    /// <summary>主键判定：复合表全部 *Id；普通表按声明顺序首个 Id/*Id（ParentId 等非主键在首主键之后，不会误判）</summary>
    private static bool IsPrimaryKey(Type entityType, System.Reflection.PropertyInfo property)
    {
        if (CompositeKeyTables.Contains(entityType))
        {
            return property.Name is nameof(SysUserRole.UserId) or nameof(SysUserRole.RoleId)
                        or nameof(SysRoleMenu.RoleId) or nameof(SysRoleMenu.MenuId)
                        or nameof(SysRoleDept.RoleId) or nameof(SysRoleDept.DeptId)
                        or nameof(SysUserPost.UserId) or nameof(SysUserPost.PostId);
        }

        // 首个 Id / *Id 即主键（与 FreeSql 的 {ClassName}Id 自动约定一致）
        var primary = entityType.GetProperties()
            .FirstOrDefault(p => p.Name == "Id" || p.Name.EndsWith("Id", StringComparison.Ordinal));
        return primary is not null && property == primary;
    }

    /// <summary>PascalCase → snake_case（兜底用，与构建器命名转换一致）</summary>
    public static string ToSnakeCase(string name) => StringUtils.ToUnderScoreCase(name);
}