using System.Data;
using System.Reflection;

using FreeSql;

using Microsoft.Extensions.DependencyInjection;

using RuoYi.Persistence.FreeSql.Persistence;

namespace RuoYi.ArchTests;

/// <summary>
/// 事务机制架构门禁（transaction-refactor-plan §4.1）：
/// 1) keyed 原始 IFreeSql 白名单（当前为空：翻译回填已改为请求作用域，走默认 Scoped 代理）；
/// 2) Persistence 签名禁 DbTransaction/IDbTransaction（事务细节收敛进官方引擎）；
/// 3) 全部 RuoYi.* 程序集禁泛型仓储与 DbContext 编程模型（含签名/字段/基类）。
/// </summary>
public class TransactionArchitectureTests
{
    /// <summary>
    /// keyed 原始实例白名单：确需绕过请求事务环境的后台消费者在此登记。
    /// 当前无消费者——翻译回填按请求注册，查询经默认 Scoped IFreeSql 代理参与当前工作单元。
    /// </summary>
    private static readonly Type[] RawInstanceWhitelist = [];

    private static readonly Assembly[] AllAssemblies =
    [
        typeof(RuoYi.Api.Contracts.Dtos.LoginVo).Assembly,
        typeof(RuoYi.Application.ApplicationExtensions).Assembly,
        typeof(RuoYi.Infrastructure.InfrastructureExtensions).Assembly,
        typeof(RuoYi.Domain.System.SysUser).Assembly,
        typeof(RuoYi.SharedKernel.Domain.R<>).Assembly,
        typeof(RuoYi.Api.Controllers.AuthController).Assembly,
        Assembly.Load("RuoYi.JobWorker"),
        .. DependencyTests.ModuleAssemblies
    ];

    /// <summary>keyed 原始实例白名单：构造参数标注 [FromKeyedServices(FreeSqlRawKey)] 的类型必须在白名单内</summary>
    [Fact]
    public void keyed原始实例仅允许白名单消费者()
    {
        var offenders = AllAssemblies
            .SelectMany(a => a.GetTypes())
            .Where(t => t.IsClass && !t.IsAbstract)
            .Where(t => t.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Any(c => c.GetParameters().Any(p => p.ParameterType == typeof(IFreeSql)
                    && p.GetCustomAttribute<FromKeyedServicesAttribute>() is { } attr
                    && Equals(attr.Key, FreeSqlConfigurator.FreeSqlRawKey))))
            .Where(t => !RawInstanceWhitelist.Contains(t))
            .Select(t => t.FullName)
            .ToList();

        Assert.Empty(offenders);
    }

    /// <summary>Persistence 命名空间（核心 + 模块 + 契约端口）的方法/构造签名不得出现 DbTransaction/IDbTransaction</summary>
    [Fact]
    public void 持久化签名不得出现DbTransaction()
    {
        var offending = PersistenceTypes()
            .Where(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                     | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Any(m => MentionsDbTransaction(m.ReturnType)
                          || m.GetParameters().Any(p => MentionsDbTransaction(p.ParameterType)))
                || t.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                    .Any(c => c.GetParameters().Any(p => MentionsDbTransaction(p.ParameterType))))
            .Select(t => t.FullName)
            .ToList();

        Assert.Empty(offending);
    }

    /// <summary>
    /// 仓储实现不得构造注入 IUnitOfWork（aggregate-event-registry-plan §5.1）：
    /// 领域事件登记经 AggregateEvents 环境注册表，事务边界只由管道 Behavior 承载。
    /// 同时覆盖 Contracts 端口与 FreeSql 原生同名接口（按类型名匹配），
    /// 仓储识别同时看类名与实现的端口接口名，避免改名绕过。
    /// </summary>
    [Fact]
    public void 仓储实现不得构造注入IUnitOfWork()
    {
        var offenders = PersistenceTypes()
            .Where(t => t.IsClass && !t.IsAbstract && IsRepository(t))
            .Where(t => t.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Any(c => c.GetParameters().Any(p => p.ParameterType.Name == "IUnitOfWork")))
            .Select(t => t.FullName)
            .ToList();

        Assert.Empty(offenders);
    }

    private static bool IsRepository(Type type)
        => type.Name.EndsWith("Repository", StringComparison.Ordinal)
           || type.GetInterfaces().Any(i => i.Name.EndsWith("Repository", StringComparison.Ordinal));

    /// <summary>全部 RuoYi.* 程序集不得依赖泛型仓储（IBaseRepository/BaseRepository）与 DbContext 编程模型</summary>
    [Fact]
    public void 全部程序集不得依赖泛型仓储与DbContext编程模型()
    {
        var offenders = new List<string>();
        foreach (var assembly in AllAssemblies)
        {
            foreach (var type in assembly.GetTypes())
            {
                var signatures = new List<Type>();
                if (type.BaseType is not null)
                {
                    signatures.Add(type.BaseType);
                }
                signatures.AddRange(type.GetInterfaces());
                signatures.AddRange(type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                    | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .SelectMany(m => new[] { m.ReturnType }.Concat(m.GetParameters().Select(p => p.ParameterType))));
                signatures.AddRange(type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                    .SelectMany(c => c.GetParameters().Select(p => p.ParameterType)));
                signatures.AddRange(type.GetFields(BindingFlags.Public | BindingFlags.NonPublic
                                                   | BindingFlags.Instance | BindingFlags.Static)
                    .Select(f => f.FieldType));
                signatures.AddRange(type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic
                                                       | BindingFlags.Instance | BindingFlags.Static)
                    .Select(p => p.PropertyType));

                if (signatures.Any(ForbiddenOrmType))
                {
                    offenders.Add($"{assembly.GetName().Name}: {type.FullName}");
                }
            }
        }

        Assert.Empty(offenders);
    }

    private static IEnumerable<Type> PersistenceTypes()
        => AllAssemblies.SelectMany(a => a.GetTypes())
            .Where(t => t.Namespace is not null
                        && (t.Namespace.StartsWith("RuoYi.Infrastructure.Persistence", StringComparison.Ordinal)
                            || t.Namespace.Contains(".Persistence", StringComparison.Ordinal)));

    private static bool MentionsDbTransaction(Type type)
    {
        type = UnwrapAsync(type);
        if (type.IsGenericType)
        {
            return type.GetGenericArguments().Any(MentionsDbTransaction);
        }
        return typeof(IDbTransaction).IsAssignableFrom(type);
    }

    private static bool ForbiddenOrmType(Type type)
    {
        type = UnwrapAsync(type);
        if (type.IsGenericType && !type.IsGenericTypeDefinition)
        {
            return ForbiddenOrmType(type.GetGenericTypeDefinition())
                   || type.GetGenericArguments().Any(ForbiddenOrmType);
        }
        if (type.Namespace == "FreeSql.DbContext")
        {
            return true;
        }
        // UnitOfWorkManager/FreeSql.IUnitOfWork/Propagation 属官方事务引擎（FreeSql 命名空间），放行；
        // 禁的是泛型仓储与 DbContext 编程模型本身。
        return type.Namespace == "FreeSql"
               && type.Name is "IBaseRepository" or "BaseRepository" or "DbContext" or "DbContextScopedFreeSql";
    }

    private static Type UnwrapAsync(Type type)
        => type.IsGenericType
           && (type.GetGenericTypeDefinition() == typeof(Task<>) || type.GetGenericTypeDefinition() == typeof(ValueTask<>))
            ? type.GetGenericArguments()[0]
            : type;
}