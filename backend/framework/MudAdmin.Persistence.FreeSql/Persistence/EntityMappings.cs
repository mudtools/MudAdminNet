using System.Reflection;
using System.Runtime.CompilerServices;

using FreeSql.DataAnnotations;

using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;

namespace MudAdmin.Persistence.FreeSql.Persistence;

/// <summary>
/// FreeSql 实体映射注册表与自检（显式声明，替代原「全局蛇形命名 + 首个 *Id 推导主键」约定）。
/// 要点：实体显式声明表名与每列列名/可空性/长度/位置，主键与复合主键显式标注；主键为应用侧雪花 ID，
/// 故 IsIdentity(false)；计算属性（DomainEvents/IsAdmin 等）显式 IsIgnore；配置完立即校验表名/列名/主键，
/// 遗漏即启动失败而非运行期拼错 SQL；已配置类型集合供 ArchTests 交叉校验，漏配被门禁拦截。
/// 核心映射用 FreeSql Fluent，模块映射经 ORM 无关的 <c>IEntityMappingContributor</c> 声明并由
/// <see cref="FreeSqlEntityMappingContext"/> 适配落库。
/// 注册状态按 IFreeSql 实例隔离（ConditionalWeakTable）：多宿主/并行测试各建实例互不污染，
/// 重复映射在装配期 fail-fast；贡献者既可由组合根经 DI 汇聚，也可按程序集清单扫描发现（工具与测试路径）。
/// </summary>
public static class FreeSqlEntityMappings
{
    // 无状态锁：仅把 CodeFirst 元数据预热串行化，避免同进程并行构建多个实例时未预热类型被默认解析覆盖
    private static readonly object WarmupGate = new();

    /// <summary>单个 FreeSql 实例的映射登记表：本次装配已登记的实体、表名与忽略属性。</summary>
    private sealed class MappingRegistry
    {
        public readonly object Gate = new();
        public readonly HashSet<Type> Types = [];

        /// <summary>表名 → 占用实体（重复表名门禁）。</summary>
        public readonly Dictionary<string, Type> TableOwners = new(StringComparer.Ordinal);

        /// <summary>实体 → 表名（校验/诊断快照）。</summary>
        public readonly Dictionary<Type, string> TableNames = new();

        /// <summary>实体 → 显式忽略的属性。</summary>
        public readonly Dictionary<Type, string[]> Ignored = [];
    }

    private static readonly ConditionalWeakTable<IFreeSql, MappingRegistry> Registries = new();

    private static MappingRegistry RegistryOf(IFreeSql fsql)
        => Registries.GetValue(fsql, _ => new MappingRegistry());

    /// <summary>该实例已显式配置映射的实体类型（线程安全快照，供架构测试使用）</summary>
    public static IReadOnlyCollection<Type> ConfiguredTypes(this IFreeSql fsql)
    {
        ArgumentNullException.ThrowIfNull(fsql);
        var registry = RegistryOf(fsql);
        lock (registry.Gate)
        {
            return [.. registry.Types];
        }
    }

    /// <summary>该实例的实体 → 表名（供诊断/测试）</summary>
    public static IReadOnlyDictionary<Type, string> TableNames(this IFreeSql fsql)
    {
        ArgumentNullException.ThrowIfNull(fsql);
        var registry = RegistryOf(fsql);
        lock (registry.Gate)
        {
            return new Dictionary<Type, string>(registry.TableNames);
        }
    }

    /// <summary>该实例的实体 → 显式忽略的属性（计算属性/事件集合）</summary>
    public static IReadOnlyDictionary<Type, string[]> IgnoredProperties(this IFreeSql fsql)
    {
        ArgumentNullException.ThrowIfNull(fsql);
        var registry = RegistryOf(fsql);
        lock (registry.Gate)
        {
            return new Dictionary<Type, string[]>(registry.Ignored);
        }
    }

    /// <summary>
    /// 注册全部实体映射并执行一致性校验：核心映射（System/Outbox/Inbox，含代码生成）先配置，
    /// 再执行 <paramref name="moduleAssemblies"/> 中的 <see cref="IEntityMappingContributor"/>，最后统一自检。
    /// 每次调用都为该实例重建登记表，多次装配结果与执行次数无关。
    /// </summary>
    /// <param name="fsql">目标 FreeSql 实例。</param>
    /// <param name="coreMappingAssembly">核心映射所在程序集，用于扫描其中的 <see cref="FreeSqlEntityMappingsContributor"/>。</param>
    /// <param name="moduleAssemblies">模块程序集清单。</param>
    public static IFreeSql ConfigureEntityMappings(this IFreeSql fsql, Assembly coreMappingAssembly,
        params Assembly[] moduleAssemblies)
        => fsql.ConfigureEntityMappings(
            coreMappingAssembly
                .GetTypes()
                .Where(t => t is { IsAbstract: false, IsInterface: false }
                    && typeof(FreeSqlEntityMappingsContributor).IsAssignableFrom(t)
                    && t.GetConstructor(Type.EmptyTypes) is not null)
                .OrderBy(t => t.FullName, StringComparer.Ordinal)
                .Select(t => (FreeSqlEntityMappingsContributor)Activator.CreateInstance(t)!),
            moduleAssemblies
                .SelectMany(a => a.GetTypes())
                .Where(t => t is { IsAbstract: false, IsInterface: false }
                    && typeof(IEntityMappingContributor).IsAssignableFrom(t)
                    && t.GetConstructor(Type.EmptyTypes) is not null)
                .OrderBy(t => t.FullName, StringComparer.Ordinal)
                .Select(t => (IEntityMappingContributor)Activator.CreateInstance(t)!));

    /// <summary>
    /// 以显式贡献者集合装配映射（组合根路径：贡献者由 DI 汇聚后传入）：
    /// 同一实例内实体与表名均唯一，重复即启动期失败；全部配置完成后统一自检。
    /// </summary>
    public static IFreeSql ConfigureEntityMappings(this IFreeSql fsql,
        IEnumerable<FreeSqlEntityMappingsContributor> coreContributors,
        IEnumerable<IEntityMappingContributor> moduleContributors)
    {
        ArgumentNullException.ThrowIfNull(fsql);
        ArgumentNullException.ThrowIfNull(coreContributors);
        ArgumentNullException.ThrowIfNull(moduleContributors);

        // 重建本会话登记表：清空操作不再是静态全局，旧登记随会话整体丢弃
        Registries.Remove(fsql);
        var registry = RegistryOf(fsql);

        foreach (var contributor in coreContributors.OrderBy(c => c.GetType().FullName, StringComparer.Ordinal))
        {
            contributor.Configure(fsql);
        }

        var context = new FreeSqlEntityMappingContext(fsql);
        foreach (var contributor in moduleContributors.OrderBy(c => c.GetType().FullName, StringComparer.Ordinal))
        {
            contributor.Configure(context);
        }

        Validate(fsql, registry);
        return fsql;
    }

    /// <summary>只装配核心映射（System/Outbox/Inbox），不扫描业务模块。</summary>
    public static IFreeSql ConfigureCoreEntityMappings(this IFreeSql fsql)
        => fsql.ConfigureEntityMappings(typeof(FreeSqlEntityMappings).Assembly);

    /// <summary>对单个模块映射贡献者执行配置（供宿主/测试在已构建的 FreeSql 实例上增量装配）。</summary>
    public static void Apply(this IEntityMappingContributor contributor, IFreeSql fsql)
        => contributor.Configure(new FreeSqlEntityMappingContext(fsql));

    /// <summary>
    /// 配置单个实体并登记：表名 + 忽略属性 + 业务列。
    /// 模块贡献者同样经上下文转发至此，保证统一自检与实例级快照覆盖模块实体。
    /// </summary>
    public static void Map<T>(IFreeSql fsql, string table, string[] ignored, Action<TableFluent<T>> configure,
        [CallerFilePath] string source = "")
        where T : class
    {
        var registry = RegistryOf(fsql);

        // 同一 FreeSql 实例的单次装配内，实体与表名都必须唯一：重复即列长/表结构漂移的根因，
        // 启动期直接失败而不是静默覆盖。登记表按实例隔离，不同测试/宿主实例互不干扰。
        lock (registry.Gate)
        {
            // 先校验后登记：任一门禁未过都不得留下半成品登记，否则失败路径会污染实例快照
            if (registry.Types.Contains(typeof(T)))
            {
                throw new InvalidOperationException(
                    $"实体 {typeof(T).Name} 在同一装配内被重复映射（表 {table}，来源 {source}）");
            }

            if (registry.TableOwners.TryGetValue(table, out var owner))
            {
                throw new InvalidOperationException(
                    $"表 {table} 已被实体 {owner.Name} 占用，{typeof(T).Name} 不得重复声明同一张表（来源 {source}）");
            }

            registry.Types.Add(typeof(T));
            registry.TableOwners[table] = typeof(T);
            registry.TableNames[typeof(T)] = table;
            registry.Ignored[typeof(T)] = ignored;
        }

        fsql.CodeFirst.ConfigEntity<T>(fluent =>
        {
            fluent.Name(table);

            foreach (var property in ignored)
            {
                fluent.Property(property).IsIgnore(true);
            }

            configure(fluent);
        });

        // 预热模型：ConfigEntity 只登记配置，表元数据在首次解析时固化；同进程并行构建多个实例时，
        // 未预热的类型可能被其他实例的默认解析覆盖。预热按全局串行执行（无状态锁），不引入共享可变状态。
        lock (WarmupGate)
        {
            _ = fsql.CodeFirst.GetTableByEntity(typeof(T));
        }
    }

    /// <summary>
    /// 映射自检：表名/列名/主键必须齐全，列数必须与实体可写属性数一致。
    /// 在 FreeSql 实例构建时执行（不连库），把映射错误提前到启动/测试阶段。
    /// </summary>
    private static void Validate(IFreeSql fsql, MappingRegistry registry)
    {
        var problems = new List<string>();

        foreach (var type in registry.Types)
        {
            var table = fsql.CodeFirst.GetTableByEntity(type);
            if (table is null)
            {
                problems.Add($"{type.Name}: 未生成表元数据");
                continue;
            }

            if (!string.Equals(table.DbName, registry.TableNames[type], StringComparison.Ordinal))
            {
                problems.Add($"{type.Name}: 表名不一致（期望 {registry.TableNames[type]}，实际 {table.DbName}）");
            }

            if (table.Primarys.Length == 0)
            {
                problems.Add($"{type.Name}: 未显式声明主键");
            }

            foreach (var column in table.Columns.Values)
            {
                if (string.IsNullOrWhiteSpace(column.Attribute.Name))
                {
                    problems.Add($"{type.Name}.{column.CsName}: 未显式声明列名");
                }
            }

            var writable = type.GetProperties()
                .Count(property => property.CanWrite && property.GetIndexParameters().Length == 0);
            if (writable != table.Columns.Count)
            {
                problems.Add($"{type.Name}: 可写属性 {writable} 个，但映射列 {table.Columns.Count} 个（请补齐或显式 IsIgnore）");
            }
        }

        if (problems.Count > 0)
        {
            throw new InvalidOperationException("实体映射校验失败：" + Environment.NewLine + string.Join(Environment.NewLine, problems));
        }
    }
}
