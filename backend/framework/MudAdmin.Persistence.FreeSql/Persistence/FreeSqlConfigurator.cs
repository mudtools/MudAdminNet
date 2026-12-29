using System.Globalization;
using System.Reflection;

using FreeSql.Aop;

using Microsoft.Extensions.DependencyInjection.Extensions;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Messaging;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Outbox;
using MudAdmin.Persistence.FreeSql.Persistence.UnitOfWork;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Persistence.FreeSql.Persistence;

/// <summary>
/// FreeSql 基础设施装配（docs/需求说明-01-系统基础设施.md + docs/需求说明-01-系统基础设施.md，适配 FreeSql 3.5.311）：
/// keyed 原始单例（FreeSqlRawKey，白名单消费）+ Scoped UnitOfWorkManager 事务引擎
/// + 默认 Scoped IFreeSql = uowm.Orm 代理（有事务自动加入，无事务等价默认连接）
/// + **显式实体映射**（EntityMappings：表名/列名/长度/可空/主键全部声明并自检）
/// + del_flag 全局过滤器 + 审计自动填充（Aop.AuditValue）+ 雪花主键 + postBuild 钩子（加密 AOP）。
/// 说明：不再使用 UseNameConvert 的隐式蛇形转换——命名完全由映射声明，避免"约定推断"造成的
/// 表/列错配在运行期才暴露。Aop/GlobalFilter/CodeFirst 经代理透传原始实例，横切不受事务环境影响。
/// Schema 由 **FreeSql CodeFirst 自动同步**（UseAutoSyncStructure(true)）：表/列/类型/索引均以
/// <see cref="EntityMappings"/> 的显式映射为准，由各数据库 Provider 生成方言 DDL，不再维护手写建表脚本。
/// </summary>
public static class FreeSqlConfigurator
{
    /// <summary>
    /// 原始单例的 keyed 键：仅供白名单消费者（确需绕过请求事务环境的后台任务）显式使用；
    /// 当前无消费者（翻译回填按请求注册），业务代码一律注入默认 Scoped IFreeSql（ArchTests 门禁约束）。
    /// </summary>
    public const string FreeSqlRawKey = "fsql-raw";

    /// <summary>
    /// 从库原始单例的 keyed 键：仅供 <see cref="ReadOnlyDatabase"/> 消费；
    /// 未启用读写分离时与主库原始实例是同一个对象（零行为变化）。
    /// </summary>
    public const string FreeSqlSlaveKey = "fsql-slave";

    public static IServiceCollection AddMudAdminFreeSql(this IServiceCollection services, Action<FreeSqlOptions>? configure = null,
        Action<IFreeSql, IServiceProvider>? postBuild = null, Assembly[]? moduleAssemblies = null)
    {
        // 配置唯一来源是 IOptions<FreeSqlOptions>（宿主从 "FreeSql" 节绑定）；configure 只作为
        // 追加的代码内配置动作（测试指定 SQLite 连接），不再在注册期快照成局部变量——
        // 否则安装向导写入配置并重载后，工厂闭包里仍是启动期的空连接串。
        if (configure is not null)
        {
            services.AddOptions<FreeSqlOptions>().Configure(configure);
        }

        services.AddSingleton(new FreeSqlBuildContext(moduleAssemblies ?? [], postBuild));

        // 核心映射贡献者经 DI 汇聚（TryAddEnumerable 幂等）：组合根构建实例时一次性取用，
        // 不再由静态扫描隐式决定装配内容；模块贡献者由各自 Add{Module} 注册。
        foreach (var contributorType in typeof(FreeSqlEntityMappings).Assembly
            .GetTypes()
            .Where(type => type is { IsAbstract: false, IsInterface: false }
                && typeof(FreeSqlEntityMappingsContributor).IsAssignableFrom(type)
                && type.GetConstructor(Type.EmptyTypes) is not null))
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton(typeof(FreeSqlEntityMappingsContributor), contributorType));
        }

        // 实例句柄：主库/从库的唯一持有者，安装完成后由组合根调用 Reload 热替换
        services.AddSingleton<FreeSqlHandle>();

        // 延迟构建（首个使用者触发）：句柄按 IOptionsMonitor 的当前值构建实例，
        // 因此"安装向导写入配置 → 重载配置 → 首次解析"能直接拿到新连接（首次安装的主路径）。
        services.AddKeyedSingleton<IFreeSql>(FreeSqlRawKey, (sp, _) =>
            sp.GetRequiredService<FreeSqlHandle>().Primary);

        // 从库（只读）：未开启读写分离或未配置连接串时复用主库原始实例，读侧代码无需分支
        services.AddKeyedSingleton<IFreeSql>(FreeSqlSlaveKey, (sp, _) =>
            sp.GetRequiredService<FreeSqlHandle>().Replica);

        // 事务引擎（Scoped）：必须从 keyed 原始实例构建——解析默认 IFreeSql 会形成循环依赖
        services.AddScoped<UnitOfWorkManager>(sp =>
            new UnitOfWorkManager(sp.GetRequiredKeyedService<IFreeSql>(FreeSqlRawKey)));

        // 默认 IFreeSql（Scoped）= uowm.Orm 代理：CRUD 逐次解析当前工作单元事务（异步安全）；
        // 无事务时等价默认连接。业务仓储/读侧只注入它，事务边界由 Mediator 管道统一开启。
        services.AddScoped<IFreeSql>(sp => sp.GetRequiredService<UnitOfWorkManager>().Orm);

        // 只读入口（Scoped）：无活动事务时走从库，事务中回退主库（读己之写）；
        // 日志/监控类读模型使用它，核心业务读仍走默认 IFreeSql（主库）。
        services.AddScoped<ReadOnlyDatabase>();

        // 事务状态端口（Scoped）：需要 ForUpdate 的仓储只读确认事务已开启，不参与事务控制。
        services.AddScoped<ITransactionState, FreeSqlTransactionState>();

        // 聚合事件环境注册表（Scoped）：仓储写成功后经 AggregateEvents.MarkSaved 登记，
        // 由 FreeSqlUnitOfWork 在根事务期间安装/卸载（docs/需求说明-01-系统基础设施.md）
        services.AddScoped<AggregateEventRegistry>();

        // 发件箱（Outbox）：写入与业务同事务、提交后立即派发、失败由中继重试。
        // 选项默认值在此注册，宿主可经 Outbox 配置节覆盖（InfrastructureExtensions）。
        services.AddOptions<DomainEventOutboxOptions>();
        services.AddScoped<DomainEventOutboxWriter>();
        services.AddScoped<OutboxDispatcher>();
        services.AddScoped<OutboxCleaner>();

        // 跨进程集成事件传输（WP-E 方案 C：自研发件箱/收件箱不变，只补"出进程"这一维）：
        // 默认空实现即零行为变化；接入真实 RabbitMQ/HTTP 投递时先于本方法注册，或不注册后 services.Replace(...)。

        // 消费者收件箱（Inbox）：幂等通知发布器依赖（与消费副作用同事务登记）
        services.AddScoped<Inbox.EventInbox>();

        // 注意：不注册泛型仓储。仓储按聚合在 Domain 定义端口、Infrastructure 实现（方案 B），
        // 泛型仓储会把 ORM 类型重新引到应用层，且无法覆盖真实用例。
        return services;
    }

    /// <summary>
    /// 构建 FreeSql 实例（主库/从库共用）：显式映射 + 逻辑删除过滤器 + 审计/UTC AOP + 宿主横切。
    /// 从库 <paramref name="autoSyncStructure"/>=false，避免对只读副本执行 DDL。
    /// 由 <see cref="FreeSqlHandle"/> 调用（单例句柄负责持有与运行期替换）。
    /// </summary>
    internal static IFreeSql Build(FreeSqlOptions options, IServiceProvider sp, Assembly[]? moduleAssemblies,
        Action<IFreeSql, IServiceProvider>? postBuild, string connectionString, bool autoSyncStructure)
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
            .UseConnectionString(dataType, connectionString)
            // CodeFirst：按显式映射自动同步表/列/索引，DDL 由各数据库 Provider 生成（多库统一）
            .UseAutoSyncStructure(autoSyncStructure)
            .UseNoneCommandParameter(true)
            // 池释放只交给 FreeSqlHandle.Dispose 随容器停机执行：FreeSql 默认在 Ctrl+C 回调中提前关闭连接池，
            // 会导致优雅停机尚未完成时后台轮询（如发件箱中继）报 ObjectPool has been disposed。
            .UseExitAutoDisposePool(false)
            .Build();

        // 1) 显式实体映射（核心 + 模块贡献者），配置后立即自检并预热元数据（不连库）。
        // 贡献者优先取自 DI 汇聚（组合根一次性装配）；容器未注册任何贡献者时（无组合根的
        // 测试/工具直接构建实例）回退到程序集清单扫描，两条路径的登记与门禁语义一致。
        var coreContributors = sp.GetServices<FreeSqlEntityMappingsContributor>().ToList();
        var moduleContributors = sp.GetServices<IEntityMappingContributor>().ToList();
        if (coreContributors.Count > 0 || moduleContributors.Count > 0)
        {
            fsql.ConfigureEntityMappings(coreContributors, moduleContributors);
        }
        else
        {
            fsql.ConfigureEntityMappings(
                typeof(MudAdmin.Persistence.FreeSql.Persistence.FreeSqlEntityMappings).Assembly,
                moduleAssemblies ?? []);
        }

        // 2) del_flag 逻辑删除全局过滤器（覆盖 LogicalDeleteEntity）
        fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");

        // 3) 审计字段 + 雪花主键自动填充（Aop.AuditValue 逐列拦截），时钟取统一 TimeProvider
        // 雪花生成器显式初始化（IdGen 单例，幂等）；NextId 亦有懒初始化兜底
        SnowflakeId.Initialize();
        AuditAop.Register(fsql, sp.GetService<TimeProvider>() ?? TimeProvider.System);

        // 3.1) 存储基准 UTC：写前归一（时刻）、读后标 Kind；[CalendarDate] 日历字段两向跳过
        UtcAop.Register(fsql);

        // 4) 挂载依赖容器服务的横切（加密字段 AOP 等）
        postBuild?.Invoke(fsql, sp);

        return fsql;
    }
}

/// <summary>
/// 审计 AOP（适配 FreeSql Aop.AuditValue 逐列事件）
/// Insert → create_dept/create_by/create_time（+雪花主键）；Update/InsertOrUpdate → update_by/update_time。
/// 当前用户取自 AsyncLocal 上下文。
/// </summary>
public static class AuditAop
{
    public static void Register(IFreeSql fsql, TimeProvider timeProvider)
    {
        fsql.Aop.AuditValue += (_, e) =>
        {
            var now = timeProvider.GetUtcNow().UtcDateTime;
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
                    // 仅补空：仓储显式赋值（如设计器保存链路写入操作人）不被环境值覆盖
                    if (e.Property.Name == nameof(AuditableEntity.UpdateBy)
                        && e.Value is null or 0L or 0)
                    {
                        e.Value = userId;
                    }
                    break;
            }

            // 雪花主键：Insert/InsertOrUpdate 且主键未赋值（long 0）时自动填充（workerId 分段，双跑期不与 Java 冲突）
            if (e.AuditValueType is AuditValueType.Insert or AuditValueType.InsertOrUpdate
                && e.Column.Attribute?.IsPrimary == true
                && e.Property.PropertyType == typeof(long)
                && e.Value is 0L)
            {
                e.Value = SnowflakeId.NextId();
            }
        };
    }
}

/// <summary>
/// 存储基准 UTC 的持久化 AOP：
/// 写侧把时刻型 <see cref="DateTime"/> 归一为 UTC；读侧把 DataReader 返回的 Unspecified 标记为 UTC
/// （实体与 DTO 投影共用同一读取管线）。带 <see cref="CalendarDateAttribute"/> 的日历字段两向跳过，
/// 保持浮空墙上时间，避免跨时区日期平移。
/// </summary>
public static class UtcAop
{
    public static void Register(IFreeSql fsql)
    {
        fsql.Aop.AuditValue += (_, e) =>
        {
            if (e.Value is not DateTime dt || IsCalendarDate(e.Property))
            {
                return;
            }

            e.Value = DateUtils.EnsureUtc(dt);
        };

        fsql.Aop.AuditDataReader += (_, e) =>
        {
            if (IsCalendarDate(e.Property) || !IsDateTimeProperty(e.Property))
            {
                return;
            }

            switch (e.Value)
            {
                // MySQL/PostgreSQL/SQL Server 的 reader 直接给 DateTime（Kind=Unspecified）
                case DateTime dt when dt.Kind == DateTimeKind.Unspecified:
                    e.Value = DateTime.SpecifyKind(dt, DateTimeKind.Utc);
                    break;

                // Microsoft.Data.Sqlite（SQLite 方言）按 TEXT 返回 string，FreeSql 会在本 AOP 之后
                // 才把它转成 DateTime；先解析成 Utc 再交给 FreeSql，否则读出的 Kind 永远是 Unspecified
                case string text when DateTime.TryParse(
                    text,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind | DateTimeStyles.AllowWhiteSpaces,
                    out var parsed):
                    e.Value = parsed.Kind == DateTimeKind.Local
                        ? parsed.ToUniversalTime()
                        : DateTime.SpecifyKind(parsed, DateTimeKind.Utc);
                    break;
            }
        };
    }

    private static bool IsDateTimeProperty(PropertyInfo? property)
    {
        var type = property?.PropertyType;
        if (type is not null && Nullable.GetUnderlyingType(type) is { } underlying)
        {
            type = underlying;
        }

        return type == typeof(DateTime);
    }

    private static bool IsCalendarDate(PropertyInfo? property)
        => property?.GetCustomAttribute<CalendarDateAttribute>() is not null;
}