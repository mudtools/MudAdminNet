using System.Reflection;
using Mediator;
using NetArchTest.Rules;
using RuoYi.Infrastructure.Persistence.EntityMappings;

namespace RuoYi.ArchTests;

/// <summary>
/// 依赖门禁（方案 B，docs/layering-refactor-plan.md §6）：
/// LayeringTests 只守 RuoYi.* 命名空间方向，本类补充"第三方程序集 + 实现归属"约束，
/// 防止 ORM/Redis/Web 类型重新渗入内层，以及读侧实现回流到应用层。
/// </summary>
public class DependencyTests
{
    private static readonly Assembly Contracts = typeof(RuoYi.Api.Contracts.Dtos.LoginVo).Assembly;
    private static readonly Assembly Application = typeof(RuoYi.Application.ApplicationExtensions).Assembly;
    private static readonly Assembly Infrastructure = typeof(RuoYi.Infrastructure.InfrastructureExtensions).Assembly;
    private static readonly Assembly Domain = typeof(RuoYi.Domain.System.SysUser).Assembly;
    private static readonly Assembly SharedKernel = typeof(RuoYi.SharedKernel.Domain.R<>).Assembly;
    private static readonly Assembly Api = typeof(RuoYi.Api.Controllers.TestDemoController).Assembly;

    /// <summary>契约层：只允许纯抽象包（Mediator.Abstractions），不得出现任何基础设施实现包</summary>
    [Fact]
    public void 契约层不得依赖基础设施程序集()
    {
        var result = Types.InAssembly(Contracts)
            .ShouldNot()
            .HaveDependencyOnAny(
                "StackExchange.Redis",
                "FreeSql",
                "Microsoft.AspNetCore",
                "DotNetCore.CAP",
                "Quartz",
                "Npgsql",
                "MySqlConnector")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    /// <summary>应用层：不得直接依赖 ORM / Redis 客户端 / Web 框架</summary>
    [Fact]
    public void 应用层不得依赖基础设施程序集()
    {
        var result = Types.InAssembly(Application)
            .ShouldNot()
            .HaveDependencyOnAny(
                "FreeSql",
                "StackExchange.Redis",
                "Microsoft.AspNetCore",
                "RuoYi.Infrastructure")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    /// <summary>应用层：方法签名/字段中不得出现 ORM 类型（防"端口里塞 ISelect"的复发形态）</summary>
    [Fact]
    public void 应用层不得引用ORM类型()
    {
        var offending = Application.GetTypes()
            .Where(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
                                     | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Any(m => SignatureMentions(m.ReturnType) || m.GetParameters().Any(p => SignatureMentions(p.ParameterType))))
            .Select(t => t.FullName)
            .ToList();

        Assert.Empty(offending);
    }

    /// <summary>应用层：读侧实现必须位于 Infrastructure.ReadModels（方案 B 的核心约束）</summary>
    [Fact]
    public void 应用层不得包含查询处理器()
    {
        var offending = Application.GetTypes()
            .Where(t => t is { IsAbstract: false, IsInterface: false } && t.GetInterfaces()
                .Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IQueryHandler<,>)))
            .Select(t => t.FullName)
            .ToList();

        Assert.Empty(offending);
    }

    /// <summary>领域层：实体/值对象不得依赖 ORM、Web 框架或契约层</summary>
    [Fact]
    public void 领域层不得依赖基础设施与契约程序集()
    {
        var result = Types.InAssembly(Domain)
            .ShouldNot()
            .HaveDependencyOnAny("FreeSql", "StackExchange.Redis", "Microsoft.AspNetCore", "RuoYi.Api.Contracts")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    /// <summary>
    /// 端口归属：仓储/读模型端口必须定义在应用层（Clean Architecture 端口/适配器），
    /// Domain 只保留实体、值对象、领域行为与领域事件。
    /// </summary>
    [Fact]
    public void 领域层不得包含仓储与读模型端口()
    {
        var offenders = Domain.GetTypes()
            .Where(t => t.IsInterface && t.Name.StartsWith('I'))
            .Where(t => t.Name.EndsWith("Repository", StringComparison.Ordinal)
                        || t.Name.EndsWith("Reader", StringComparison.Ordinal)
                        || t.Name.EndsWith("Store", StringComparison.Ordinal)
                        || t.Name.EndsWith("UnitOfWork", StringComparison.Ordinal))
            .Select(t => t.FullName)
            .ToList();

        Assert.Empty(offenders);
    }

    /// <summary>仓储端口必须位于应用层，且在基础设施层存在实现（避免"端口无实现"或"实现层定义端口"）</summary>
    [Fact]
    public void 仓储端口必须定义在应用层并有基础设施实现()
    {
        var ports = Application.GetTypes()
            .Where(t => t.IsInterface && t.Name.EndsWith("Repository", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(ports);

        var misplaced = ports.Where(p => p.Namespace is null
                                         || !p.Namespace.StartsWith("RuoYi.Application.", StringComparison.Ordinal))
            .Select(p => p.FullName)
            .ToList();
        Assert.Empty(misplaced);

        var implementations = Infrastructure.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false })
            .ToList();
        var missing = ports.Where(port => !implementations.Any(impl => port.IsAssignableFrom(impl)))
            .Select(p => p.Name)
            .ToList();
        Assert.Empty(missing);
    }

    /// <summary>领域层：不得依赖技术实现库（加密/ID 生成/数据访问）</summary>
    [Fact]
    public void 领域层不得依赖技术实现库()
    {
        var result = Types.InAssembly(Domain)
            .ShouldNot()
            .HaveDependencyOnAny("BCrypt", "BouncyCastle", "Yitter", "System.Data")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    /// <summary>聚合根必须继承 EntityBase（获得领域事件收集能力）</summary>
    [Fact]
    public void 聚合根必须继承实体基类()
    {
        var offenders = Domain.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(RuoYi.Domain.Common.IAggregateRoot).IsAssignableFrom(t))
            .Where(t => !typeof(RuoYi.Domain.Common.EntityBase).IsAssignableFrom(t))
            .Select(t => t.FullName)
            .ToList();

        Assert.Empty(offenders);
    }

    /// <summary>领域事件命名约定：以 Event 结尾（便于识别与消费者检索）</summary>
    [Fact]
    public void 领域事件命名应以Event结尾()
    {
        var offenders = Domain.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false }
                        && typeof(RuoYi.Domain.Common.IDomainEvent).IsAssignableFrom(t))
            .Where(t => !t.Name.EndsWith("Event", StringComparison.Ordinal))
            .Select(t => t.FullName)
            .ToList();

        Assert.Empty(offenders);
    }

    /// <summary>每个领域事件必须有消费者（避免"僵尸事件"与 MSG0005 告警）</summary>
    [Fact]
    public void 每个领域事件必须有消费者()
    {
        var events = Domain.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false }
                        && typeof(RuoYi.Domain.Common.IDomainEvent).IsAssignableFrom(t))
            .ToList();
        if (events.Count == 0)
        {
            return;
        }

        var handled = new[] { Infrastructure, Api }
            .SelectMany(assembly => assembly.GetTypes())
            .SelectMany(type => type.GetInterfaces())
            .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(Mediator.INotificationHandler<>))
            .Select(i => i.GetGenericArguments()[0])
            .ToHashSet();

        var missing = events.Where(e => !handled.Contains(e)).Select(e => e.Name).ToList();
        Assert.Empty(missing);
    }

    /// <summary>
    /// 持久化层边界（拆分就绪）：Persistence 只能依赖 Domain/Contracts/SharedKernel/FreeSql，
    /// 不得依赖 Identity / Notifications / Serialization —— 保证未来可整体平移为独立程序集。
    /// </summary>
    [Fact]
    public void 持久化层不得依赖身份通知与序列化()
    {
        var result = Types.InAssembly(Infrastructure)
            .That().ResideInNamespaceMatching("^RuoYi\\.Infrastructure\\.Persistence")
            .ShouldNot()
            .HaveDependencyOnAny(
                "RuoYi.Infrastructure.Identity",
                "RuoYi.Infrastructure.Notifications",
                "RuoYi.Infrastructure.Serialization",
                "RuoYi.Infrastructure.ReadModels",
                "Microsoft.AspNetCore")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    /// <summary>
    /// 实体映射完整性：Domain 中的每个持久化实体都必须在 EntityMappings 中显式配置，
    /// 避免"新增实体忘记配置映射"退化为隐式推断（表名/列名/主键错配）。
    /// </summary>
    [Fact]
    public void 所有领域实体必须显式配置映射()
    {
        // ConfiguredTypes 在首次构建映射后填充；这里显式构建一次，避免测试执行顺序依赖
        new FreeSql.FreeSqlBuilder()
            .UseConnectionString(FreeSql.DataType.MySql,
                "Server=127.0.0.1;Port=3306;Database=ruoyi;Uid=root;Pwd=root;")
            .UseAutoSyncStructure(false)
            .Build()
            .ConfigureEntityMappings();

        var configured = RuoYi.Infrastructure.Persistence.EntityMappings.EntityMappings.ConfiguredTypes.ToHashSet();

        var domainEntities = Domain.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false })
            // 排除编译器生成的闭包/匿名类型（<>c、<>c__DisplayClass 等）：它们不是实体
            .Where(t => t.GetCustomAttribute<System.Runtime.CompilerServices.CompilerGeneratedAttribute>() is null)
            .Where(t => t.Namespace is not null
                        && t.Namespace.StartsWith("RuoYi.Domain.", StringComparison.Ordinal)
                        && !t.Namespace.StartsWith("RuoYi.Domain.Common", StringComparison.Ordinal))
            .Where(t => !typeof(RuoYi.Domain.Common.IDomainEvent).IsAssignableFrom(t))
            .ToList();

        var missing = domainEntities.Where(e => !configured.Contains(e)).Select(e => e.Name).ToList();
        Assert.Empty(missing);
    }

    /// <summary>
    /// 映射自检：表名/主键/列名必须全部显式声明（ConfigureEntityMappings 内部会校验，这里再做一次外部断言）。
    /// </summary>
    [Fact]
    public void 实体映射必须声明表名主键与列名()
    {
        var fsql = new FreeSql.FreeSqlBuilder()
            .UseConnectionString(FreeSql.DataType.MySql,
                "Server=127.0.0.1;Port=3306;Database=ruoyi;Uid=root;Pwd=root;")
            .UseAutoSyncStructure(false)
            .Build()
            .ConfigureEntityMappings();

        foreach (var type in RuoYi.Infrastructure.Persistence.EntityMappings.EntityMappings.ConfiguredTypes)
        {
            var table = fsql.CodeFirst.GetTableByEntity(type);
            Assert.NotNull(table);
            Assert.False(string.IsNullOrWhiteSpace(table!.DbName), $"{type.Name}: 表名未声明");
            Assert.NotEmpty(table.Primarys);

            foreach (var column in table.Columns.Values)
            {
                Assert.False(string.IsNullOrWhiteSpace(column.Attribute.Name),
                    $"{type.Name}.{column.CsName}: 列名未声明");
                Assert.Matches("^[a-z][a-z0-9_]*$", column.Attribute.Name);
            }
        }
    }

    /// <summary>映射自检：显式忽略的属性必须真实存在且不可写（防止忽略列表写错导致列缺失）</summary>
    [Fact]
    public void 映射忽略属性必须有效()
    {
        foreach (var (type, ignored) in RuoYi.Infrastructure.Persistence.EntityMappings.EntityMappings.IgnoredProperties)
        {
            foreach (var name in ignored)
            {
                var property = type.GetProperty(name);
                Assert.NotNull(property);
                Assert.False(property!.CanWrite, $"{type.Name}.{name}: 忽略标记只能用于计算属性");
            }
        }
    }

    /// <summary>
    /// 映射自检：映射类型的只读（计算）属性必须显式忽略，
    /// 否则 FreeSql 会把它们当作列，生成不存在的列名导致运行期 SQL 失败。
    /// </summary>
    [Fact]
    public void 映射类型的计算属性必须显式忽略()
    {
        foreach (var (type, ignored) in RuoYi.Infrastructure.Persistence.EntityMappings.EntityMappings.IgnoredProperties)
        {
            var computed = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanRead && !p.CanWrite)
                .Select(p => p.Name);

            foreach (var name in computed)
            {
                Assert.Contains(name, ignored);
            }
        }
    }

    /// <summary>基础设施层：后端适配器，不得依赖 MVC 过滤器/Builder 等宿主类型</summary>
    [Fact]
    public void 基础设施层不得依赖MVC与宿主管道()
    {
        var result = Types.InAssembly(Infrastructure)
            .ShouldNot()
            .HaveDependencyOnAny("Microsoft.AspNetCore.Mvc", "Microsoft.AspNetCore.Builder", "Microsoft.AspNetCore.Http")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    /// <summary>共享内核：通用原语，不得依赖任何 RuoYi 业务程序集</summary>
    [Fact]
    public void 共享内核不得依赖业务程序集()
    {
        var result = Types.InAssembly(SharedKernel)
            .ShouldNot()
            .HaveDependencyOnAny("RuoYi.Api", "RuoYi.Application", "RuoYi.Domain", "RuoYi.Infrastructure")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    /// <summary>宿主层：控制器不得直接使用 ORM（查询/写入必须走 Command/Query）</summary>
    [Fact]
    public void 控制器不得依赖FreeSql()
    {
        var result = Types.InAssembly(Api)
            .That().ResideInNamespace("RuoYi.Api.Controllers")
            .ShouldNot()
            .HaveDependencyOnAny("FreeSql", "RuoYi.Infrastructure")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    /// <summary>
    /// 宿主层：所有 Controller 动作必须显式返回 R&lt;T&gt;（含 Task/ValueTask 包装）。
    /// 隐式包装会让 OpenAPI 文档与实际响应体不一致，且前端代码生成错误。
    /// </summary>
    [Fact]
    public void 控制器动作必须显式返回R包装()
    {
        var offenders = Api.GetTypes()
            .Where(t => t.Namespace == "RuoYi.Api.Controllers")
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => m.GetCustomAttributes().Any(a => a is Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute))
            .Where(m => !ReturnsR(m.ReturnType))
            .Select(m => $"{m.DeclaringType?.Name}.{m.Name}")
            .ToList();

        Assert.Empty(offenders);
    }

    /// <summary>解包 Task/ValueTask 后判断是否为 R&lt;T&gt;</summary>
    private static bool ReturnsR(Type type)
    {
        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            if (definition == typeof(Task<>) || definition == typeof(ValueTask<>))
            {
                type = type.GetGenericArguments()[0];
            }
        }
        return type.IsGenericType && type.GetGenericTypeDefinition() == typeof(RuoYi.SharedKernel.Domain.R<>);
    }

    private static bool SignatureMentions(Type type)
    {
        if (type.IsGenericType)
        {
            return type.Namespace == "FreeSql"
                   || type.GetGenericArguments().Any(SignatureMentions);
        }
        return type.Namespace == "FreeSql";
    }

    private static string Describe(TestResult result)
        => result.IsSuccessful
            ? string.Empty
            : "违规类型：" + string.Join(", ", result.FailingTypeNames ?? []);
}
