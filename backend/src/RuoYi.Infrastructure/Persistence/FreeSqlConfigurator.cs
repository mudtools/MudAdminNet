using System.Reflection;

using FreeSql;
using FreeSql.Aop;

using Microsoft.Extensions.DependencyInjection;

using RuoYi.Api.Contracts.Context;
using RuoYi.SharedKernel.Domain;
using RuoYi.Infrastructure.Persistence.EntityMappings;

namespace RuoYi.Infrastructure.Persistence;

/// <summary>FreeSql 连接配置（对应源 dynamic-datasource；多数据源按 key 注册 IdleBus）</summary>
public sealed class FreeSqlOptions
{
    /// <summary>默认数据源 provider：mysql/sqlserver/postgresql/oracle</summary>
    public string Provider { get; set; } = "mysql";

    /// <summary>默认连接串</summary>
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>从库（只读）连接串，选配</summary>
    public string? SlaveConnectionString { get; set; }
}

/// <summary>
/// FreeSql 基础设施装配（docs §5.2，适配 FreeSql 3.5.311）：
/// 单例 IFreeSql + **显式实体映射**（EntityMappings：表名/列名/长度/可空/主键全部声明并自检）
/// + del_flag 全局过滤器 + 审计自动填充（Aop.AuditValue）+ 雪花主键 + 多数据源注册点 + postBuild 钩子（加密 AOP）。
/// 说明：不再使用 UseNameConvert 的隐式蛇形转换——命名完全由映射声明，避免"约定推断"造成的
/// 表/列错配在运行期才暴露。
/// </summary>
public static class FreeSqlConfigurator
{
    public static IServiceCollection AddRuoYiFreeSql(this IServiceCollection services, Action<FreeSqlOptions>? configure = null,
        Action<IFreeSql, IServiceProvider>? postBuild = null, Assembly[]? moduleAssemblies = null)
    {
        var options = new FreeSqlOptions();
        configure?.Invoke(options);

        // 延迟构建（首个使用者触发）：确保 postBuild（如加密字段 AOP）可解析容器内全部已注册服务
        services.AddSingleton<IFreeSql>(sp =>
        {
            var dataType = options.Provider.ToLowerInvariant() switch
            {
                "mysql" => DataType.MySql,
                "sqlserver" => DataType.SqlServer,
                "postgresql" => DataType.PostgreSQL,
                "oracle" => DataType.Oracle,
                "sqlite" => DataType.Sqlite,
                _ => throw new NotSupportedException($"不支持的数据库 provider: {options.Provider}")
            };

            var fsql = new FreeSqlBuilder()
                .UseConnectionString(dataType, options.ConnectionString)
                // DbFirst：既有 Schema 原样保留，禁止自动建表/改表
                .UseAutoSyncStructure(false)
                .UseNoneCommandParameter(true)
                .Build();

            // 1) 显式实体映射（核心 + 模块贡献者），配置后立即自检并预热元数据（不连库）
            fsql.ConfigureEntityMappings(moduleAssemblies ?? []);

            // 2) del_flag 逻辑删除全局过滤器（覆盖 LogicalDeleteEntity）
            fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");

            // 3) 审计字段 + 雪花主键自动填充（Aop.AuditValue 逐列拦截）
            // Yitter 静态生成器须先初始化，否则任何 Insert 主键填充即抛 ApplicationException
            SnowflakeId.Initialize();
            AuditAop.Register(fsql);

            // 4) 挂载依赖容器服务的横切（加密字段 AOP 等）
            postBuild?.Invoke(fsql, sp);

            return fsql;
        });

        // 注意：不注册泛型仓储。仓储按聚合在 Domain 定义端口、Infrastructure 实现（方案 B），
        // 泛型仓储会把 ORM 类型重新引到应用层，且无法覆盖真实用例。
        return services;
    }
}

/// <summary>
/// 审计 AOP（对应源 MetaObjectHandler 自动填充；适配 FreeSql Aop.AuditValue 逐列事件）：
/// Insert → create_dept/create_by/create_time（+雪花主键）；Update/InsertOrUpdate → update_by/update_time。
/// 当前用户取自 AsyncLocal 上下文（Authentication 管道填充，docs §3.4）。
/// </summary>
public static class AuditAop
{
    public static void Register(IFreeSql fsql)
    {
        fsql.Aop.AuditValue += (_, e) =>
        {
            var now = DateTime.Now;
            // AOP 是进程级回调，无法按请求注入 ICurrentUser；读取契约层环境值属受控例外
            // （环境值定义在 Contracts，避免持久化层依赖 Identity）
            var ambient = CurrentUserAmbient.Current;
            var userId = ambient?.UserId;
            var deptId = ambient?.DeptId;

            switch (e.AuditValueType)
            {
                case AuditValueType.Insert:
                case AuditValueType.InsertOrUpdate:
                    if (e.Property.Name == nameof(AuditableEntity.CreateTime) && e.Value is null)
                    {
                        e.Value = now;
                    }
                    if (e.Property.Name == nameof(AuditableEntity.CreateBy) && e.Value is null or 0L or 0)
                    {
                        e.Value = userId;
                    }
                    if (e.Property.Name == nameof(AuditableEntity.CreateDept) && e.Value is null or 0L or 0)
                    {
                        e.Value = deptId;
                    }
                    break;

                case AuditValueType.Update:
                    if (e.Property.Name == nameof(AuditableEntity.UpdateTime))
                    {
                        e.Value = now;
                    }
                    if (e.Property.Name == nameof(AuditableEntity.UpdateBy))
                    {
                        e.Value = userId;
                    }
                    break;
            }

            // 雪花主键：Insert 且主键未赋值（long 0）时自动填充（workerId 分段，双跑期不与 Java 冲突）
            if (e.AuditValueType == AuditValueType.Insert
                && e.Column.Attribute?.IsPrimary == true
                && e.Property.PropertyType == typeof(long)
                && e.Value is 0L)
            {
                e.Value = SnowflakeId.NextId();
            }
        };
    }
}