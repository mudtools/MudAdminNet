using System.Reflection;

using FreeSql;

using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;

using NetArchTest.Rules;

using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence;

using MudAdmin.AI.Models;
namespace MudAdmin.ArchTests;

/// <summary>
/// 依赖门禁（方案 B，docs/需求说明-01-系统基础设施.md + docs/需求说明-01-系统基础设施.md）：
/// LayeringTests 只守 MudAdmin.* 命名空间方向，本类补充"第三方程序集 + 实现归属"约束，
/// 防止 ORM/Redis/Web 类型重新渗入内层，以及读侧实现回流到应用层，并强制模块边界。
/// </summary>
public class DependencyTests
{
    private static readonly Assembly Contracts = typeof(MudAdmin.Api.Contracts.Dtos.Auth.LoginVo).Assembly;
    private static readonly Assembly Application = typeof(MudAdmin.Application.ApplicationExtensions).Assembly;
    private static readonly Assembly Infrastructure = typeof(MudAdmin.Install.InstallExtensions).Assembly;
    private static readonly Assembly Persistence = typeof(MudAdmin.Persistence.FreeSql.Persistence.FreeSqlConfigurator).Assembly;
    private static readonly Assembly Platform = typeof(MudAdmin.Platform.Serialization.Translation.TranslationService).Assembly;
    private static readonly Assembly Domain = typeof(MudAdmin.Domain.System.SysUser).Assembly;
    private static readonly Assembly SharedKernel = typeof(MudAdmin.SharedKernel.Domain.R<>).Assembly;
    private static readonly Assembly Api = typeof(MudAdmin.Api.Controllers.Auth.AuthController).Assembly;
    private static readonly Assembly JobWorker = Assembly.Load("MudAdmin.JobWorker");
    private static readonly Assembly AiWorker = Assembly.Load("MudAdmin.AIWorker");

    /// <summary>
    /// 模块程序集运行时发现（而非编译期引用）：裁剪契约（docs/需求说明-01-系统基础设施.md）要求
    /// 删除宿主模块引用后解决方案与门禁仍编译全绿，故门禁不得硬依赖任何模块；
    /// 模块被裁剪且产物清除后，发现集为空，模块门禁自动退化为仅守核心。
    /// </summary>
    internal static readonly Assembly[] ModuleAssemblies = DiscoverModules();

    internal static Assembly[] DiscoverModules()
    {
        // bin/Debug/net10.0/ 向上 5 级 = backend/
        var backendRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var modulesRoot = Path.Combine(backendRoot, "modules");
        if (!Directory.Exists(modulesRoot))
        {
            return [];
        }

        var modules = new List<Assembly>();
        foreach (var csproj in Directory.EnumerateFiles(modulesRoot, "*.csproj", SearchOption.AllDirectories))
        {
            // 三拆后工程位于 modules/X/{Core,Api,Jobs}/，需递归发现
            if (csproj.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || csproj.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            var name = Path.GetFileNameWithoutExtension(csproj);
            var directory = Path.GetDirectoryName(csproj)!;
            var path = Directory.GetFiles(directory, name + ".dll", SearchOption.AllDirectories)
                .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}ref{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                         && !p.Contains($"{Path.DirectorySeparatorChar}refint{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                         && !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                .OrderBy(p => p.Contains("Release") ? 1 : 0)
                .FirstOrDefault();
            if (path is not null)
            {
                modules.Add(Assembly.LoadFrom(path));
            }
        }
        return modules.ToArray();
    }

    /// <summary>取模块根名（去掉三拆后缀 <c>.Core</c> / <c>.Api</c> / <c>.Jobs</c>）。</summary>
    internal static string ModuleFamily(string assemblyName)
    {
        foreach (var suffix in new[] { ".Core", ".Api", ".Jobs" })
        {
            if (assemblyName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return assemblyName[..^suffix.Length];
            }
        }

        return assemblyName;
    }

    /// <summary>发现机制自检：宿主编译期引用的模块必须被门禁发现（防止探测路径失效导致门禁空转）</summary>
    [Fact]
    public void 宿主引用的模块必须被门禁发现()
    {
        var referenced = new[] { Api, JobWorker, AiWorker }
            .SelectMany(a => a.GetReferencedAssemblies())
            .Where(n => n.Name is not null && n.Name.StartsWith("MudAdmin.Modules.", StringComparison.Ordinal))
            .Select(n => n.Name!)
            .Distinct()
            .ToList();
        var discovered = ModuleAssemblies.Select(a => a.GetName().Name).ToHashSet();

        var missing = referenced.Where(n => !discovered.Contains(n)).ToList();
        Assert.Empty(missing);
    }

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
                "MudAdmin.Infrastructure",
                "MudAdmin.Hosting",
                "MudAdmin.Install",
                "MudAdmin.Seeding")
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

    /// <summary>应用层不得直接含查询处理器：读侧实现必须位于适配器 ReadModels（方案 B 的核心约束）</summary>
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

    [Fact]
    public void 模块应用命名空间不得包含查询处理器()
    {
        var offending = ModuleAssemblies.SelectMany(assembly => assembly.GetTypes())
            .Where(t => t.Namespace?.Contains(".Application.", StringComparison.Ordinal) == true)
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
            .HaveDependencyOnAny("FreeSql", "StackExchange.Redis", "Microsoft.AspNetCore", "MudAdmin.Api.Contracts")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    /// <summary>
    /// 端口归属：仓储/读模型端口必须定义在应用层（Clean Architecture 端口/适配器），
    /// Domain 只保留实体、值对象、领域行为与领域事件。模块 Domain 命名空间同样适用。
    /// </summary>
    [Fact]
    public void 领域层不得包含仓储与读模型端口()
    {
        var offenders = DomainEntitiesAndEvents()
            .Where(t => t.IsInterface && t.Name.StartsWith('I'))
            .Where(t => t.Name.EndsWith("Repository", StringComparison.Ordinal)
                        || t.Name.EndsWith("Reader", StringComparison.Ordinal)
                        || t.Name.EndsWith("Store", StringComparison.Ordinal)
                        || t.Name.EndsWith("UnitOfWork", StringComparison.Ordinal))
            .Select(t => t.FullName)
            .ToList();

        Assert.Empty(offenders);
    }

    /// <summary>仓储端口必须位于应用层，且在持久化适配器存在实现（避免"端口无实现"或"实现层定义端口"）</summary>
    [Fact]
    public void 仓储端口必须定义在应用层并有基础设施实现()
    {
        var ports = Application.GetTypes()
            .Where(t => t.IsInterface && t.Name.EndsWith("Repository", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(ports);

        var misplaced = ports.Where(p => p.Namespace is null
                                         || !p.Namespace.StartsWith("MudAdmin.Application.", StringComparison.Ordinal))
            .Select(p => p.FullName)
            .ToList();
        Assert.Empty(misplaced);

        var implementations = Persistence.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false })
            .ToList();
        var missing = ports.Where(port => !implementations.Any(impl => port.IsAssignableFrom(impl)))
            .Select(p => p.Name)
            .ToList();
        Assert.Empty(missing);
    }

    /// <summary>模块变体：模块内 *Repository 端口必须位于模块 Application 命名空间且有同模块实现</summary>
    [Fact]
    public void 模块仓储端口必须定义在模块应用层并有同模块实现()
    {
        foreach (var familyGroup in ModuleAssemblies.GroupBy(
                     a => ModuleFamily(a.GetName().Name!), StringComparer.OrdinalIgnoreCase))
        {
            var family = familyGroup.Key;
            var implementations = familyGroup
                .SelectMany(module => module.GetTypes())
                .Where(t => t is { IsClass: true, IsAbstract: false })
                .ToList();

            foreach (var module in familyGroup)
            {
                var ports = module.GetTypes()
                    .Where(t => t.IsInterface && t.Name.EndsWith("Repository", StringComparison.Ordinal))
                    .ToList();

                var misplaced = ports.Where(p => p.Namespace is null
                                                 || !p.Namespace.StartsWith(family + ".Application", StringComparison.Ordinal))
                    .Select(p => p.FullName)
                    .ToList();
                Assert.Empty(misplaced);

                var missing = ports.Where(port => !implementations.Any(impl => port.IsAssignableFrom(impl)))
                    .Select(p => $"{family}: {p.Name}")
                    .ToList();
                Assert.Empty(missing);
            }
        }
    }

    /// <summary>领域层：不得依赖技术实现库（加密/ID 生成/数据访问）</summary>
    [Fact]
    public void 领域层不得依赖技术实现库()
    {
        var result = Types.InAssembly(Domain)
            .ShouldNot()
            .HaveDependencyOnAny("BCrypt", "BouncyCastle", "IdGen", "System.Data")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    /// <summary>聚合根必须继承 EntityBase（获得领域事件收集能力）；扫描 Domain + 全部模块</summary>
    [Fact]
    public void 聚合根必须继承实体基类()
    {
        var offenders = DomainEntitiesAndEvents()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(MudAdmin.SharedKernel.Domain.IAggregateRoot).IsAssignableFrom(t))
            .Where(t => !typeof(MudAdmin.SharedKernel.Domain.EntityBase).IsAssignableFrom(t))
            .Select(t => t.FullName)
            .ToList();

        Assert.Empty(offenders);
    }

    /// <summary>领域事件命名约定：以 Event 结尾（便于识别与消费者检索）；扫描 Domain + 全部模块</summary>
    [Fact]
    public void 领域事件命名应以Event结尾()
    {
        var offenders = DomainEntitiesAndEvents()
            .Where(t => t is { IsClass: true, IsAbstract: false }
                        && typeof(MudAdmin.SharedKernel.Domain.IDomainEvent).IsAssignableFrom(t))
            .Where(t => !t.Name.EndsWith("Event", StringComparison.Ordinal))
            .Select(t => t.FullName)
            .ToList();

        Assert.Empty(offenders);
    }

    /// <summary>每个领域事件必须有消费者（避免"僵尸事件"与 MSG0005 告警）；事件与消费者均含模块</summary>
    [SkippableFact]
    public void 每个领域事件必须有消费者()
    {
        var events = DomainEntitiesAndEvents()
            .Where(t => t is { IsClass: true, IsAbstract: false }
                        && typeof(MudAdmin.SharedKernel.Domain.IDomainEvent).IsAssignableFrom(t))
            .ToList();
        Skip.If(events.Count == 0, "未发现任何领域事件（模块可能已裁剪），事件消费者门禁显式跳过");

        var handled = new[] { Infrastructure, Persistence, Platform, Api }.Concat(ModuleAssemblies)
            .SelectMany(assembly => assembly.GetTypes())
            .SelectMany(type => type.GetInterfaces())
            .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(Mediator.INotificationHandler<>))
            .Select(i => i.GetGenericArguments()[0])
            .ToHashSet();

        var missing = events.Where(e => !handled.Contains(e)).Select(e => e.Name).ToList();
        Assert.Empty(missing);
    }

    /// <summary>
    /// 持久化适配器边界：只允许依赖 Domain/Application/Contracts/SharedKernel/Abstractions，
    /// 不得反向依赖其它适配器或组合根（否则拆分后的程序集边界立即失效）。
    /// </summary>
    [Fact]
    public void 持久化适配器不得依赖其它适配器与组合根()
    {
        var forbidden = new[]
        {
            "MudAdmin.Identity",
            "MudAdmin.Platform",
            "MudAdmin.AI",
            "MudAdmin.Documents",
            "MudAdmin.Caching.Redis",
            "MudAdmin.Infrastructure",
            "MudAdmin.Hosting",
            "MudAdmin.Install",
            "MudAdmin.Seeding",
        };
        var offenders = Persistence.GetReferencedAssemblies()
            .Select(assembly => assembly.Name!)
            .Where(name => forbidden.Contains(name, StringComparer.Ordinal)
                           || name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal))
            .ToList();

        Assert.Empty(offenders);
    }

    /// <summary>
    /// 实体映射完整性：Domain 与模块中的每个持久化实体都必须经映射贡献点显式配置，
    /// 避免"新增实体忘记配置映射"退化为隐式推断（表名/列名/主键错配）。
    /// </summary>
    [Fact]
    public void 所有领域实体必须显式配置映射()
    {
        var fsql = MappedFreeSql.Value;

        var configured = fsql.ConfiguredTypes().ToHashSet();

        var domainEntities = DomainEntitiesAndEvents()
            .Where(t => t is { IsClass: true, IsAbstract: false })
            // 排除编译器生成的闭包/匿名类型（<>c、<>c__DisplayClass 等）：它们不是实体
            .Where(t => t.GetCustomAttribute<System.Runtime.CompilerServices.CompilerGeneratedAttribute>() is null)
            .Where(t => !typeof(MudAdmin.SharedKernel.Domain.IDomainEvent).IsAssignableFrom(t))
            .Where(t => t.GetCustomAttribute<MudAdmin.SharedKernel.Domain.NonPersistentDomainTypeAttribute>() is null)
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
        var fsql = MappedFreeSql.Value;

        foreach (var type in fsql.ConfiguredTypes())
        {
            var table = fsql.CodeFirst.GetTableByEntity(type);
            Assert.NotNull(table);
            Assert.False(string.IsNullOrWhiteSpace(table!.DbName), $"{type.Name}: 表名未声明");
            Assert.NotEmpty(table.Primarys);

            foreach (var column in table.Columns.Values)
            {
                Assert.False(string.IsNullOrWhiteSpace(column.Attribute.Name),
                    $"{type.Name}.{column.CsName}: 列名未声明");
                if (column.Attribute.Name is null ||
                    !System.Text.RegularExpressions.Regex.IsMatch(column.Attribute.Name, "^[a-z][a-z0-9_]*$"))
                {
                    Assert.Fail($"{type.Name}.{column.CsName}: 列名必须显式声明为小写蛇形，实际 \"{column.Attribute.Name}\"");
                }
            }
        }
    }

    /// <summary>
    /// 映射唯一性门禁金丝雀：同一 FreeSql 实例内重复映射同一实体或复用同一表名都必须装配期失败，
    /// 防止 SysUserDevice 式“后一次静默覆盖前一次导致列长漂移”的缺陷重现。
    /// </summary>
    [Fact]
    public void 重复映射实体或表名必须在装配期失败()
    {
        // 复用全局共享实例：新增的验证样本类型也必须在本实例可解析，避免污染其他用例的表元数据断言。
        var fsql = MappedFreeSql.Value;

        FreeSqlEntityMappings.Map<MappingCanaryEntity>(fsql, "mapping_canary", [], a =>
            a.Property(entity => entity.Id).Name("id").IsPrimary(true).IsIdentity(false));

        var typeDuplicate = Assert.Throws<InvalidOperationException>(() =>
            FreeSqlEntityMappings.Map<MappingCanaryEntity>(fsql, "mapping_canary_type", [], a =>
                a.Property(entity => entity.Id).Name("id").IsPrimary(true).IsIdentity(false)));
        Assert.Contains("重复映射", typeDuplicate.Message);

        var tableDuplicate = Assert.Throws<InvalidOperationException>(() =>
            FreeSqlEntityMappings.Map<MappingCanaryOtherEntity>(fsql, "mapping_canary", [], a =>
                a.Property(entity => entity.Id).Name("id").IsPrimary(true).IsIdentity(false)));
        Assert.Contains("已被实体", tableDuplicate.Message);
    }

    /// <summary>
    /// 实例隔离门禁：两个独立 IFreeSql 各自完成同一套映射装配，登记表互不影响；
    /// 一侧追加的实体在另一侧不可见，且同表名可在各自实例下重复声明而不触发全局冲突。
    /// </summary>
    [Fact]
    public void 两独立FreeSql实例映射注册互不污染()
    {
        using var first = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, "Data Source=:memory:")
            .Build();
        using var second = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, "Data Source=:memory:")
            .Build();

        first.ConfigureCoreEntityMappings();
        second.ConfigureCoreEntityMappings();

        Assert.Contains(typeof(SysUser), first.ConfiguredTypes());
        Assert.Contains(typeof(SysUser), second.ConfiguredTypes());

        // 一侧登记金丝雀：另一侧快照不变；随后另一侧以同表名声明同名实体也不应触发重复门禁
        FreeSqlEntityMappings.Map<MappingCanaryEntity>(first, "mapping_canary_isolated", [], a =>
            a.Property(entity => entity.Id).Name("id").IsPrimary(true).IsIdentity(false));
        Assert.DoesNotContain(typeof(MappingCanaryEntity), second.ConfiguredTypes());

        FreeSqlEntityMappings.Map<MappingCanaryEntity>(second, "mapping_canary_isolated", [], a =>
            a.Property(entity => entity.Id).Name("id").IsPrimary(true).IsIdentity(false));
        Assert.Contains(typeof(MappingCanaryEntity), first.ConfiguredTypes());
        Assert.Contains(typeof(MappingCanaryEntity), second.ConfiguredTypes());
    }

    /// <summary>
    /// 系统映射按领域拆为 5 个贡献者；SysUserDevice 只保留一处定义，
    /// 列长与设备推送校验口径一致（100/50/50/50/2000）。
    /// </summary>
    [Fact]
    public void 系统映射贡献者拆分完整且设备列长唯一()
    {
        var contributors = typeof(FreeSqlEntityMappings).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false }
                && typeof(FreeSqlEntityMappingsContributor).IsAssignableFrom(type)
                && type.Name.StartsWith("System", StringComparison.Ordinal))
            .ToList();
        Assert.Equal(5, contributors.Count);
        Assert.DoesNotContain(contributors, type => type.Name == "SystemEntityMappings");

        using var fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, "Data Source=:memory:")
            .Build();
        foreach (var contributor in contributors)
        {
            ((FreeSqlEntityMappingsContributor)Activator.CreateInstance(contributor)!).Configure(fsql);
        }

        Assert.Single(fsql.ConfiguredTypes(), type => type == typeof(SysUserDevice));
        var device = fsql.CodeFirst.GetTableByEntity(typeof(SysUserDevice));
        Assert.NotNull(device);
        var columns = device!.Columns.Values.ToDictionary(column => column.CsName, StringComparer.Ordinal);
        Assert.Equal(100, columns["DeviceName"].Attribute.StringLength);
        Assert.Equal(50, columns["OsName"].Attribute.StringLength);
        Assert.Equal(50, columns["OsVersion"].Attribute.StringLength);
        Assert.Equal(50, columns["AppVersion"].Attribute.StringLength);
        Assert.Equal(2000, columns["PushToken"].Attribute.StringLength);
    }

    private sealed class MappingCanaryEntity
    {
        public long Id { get; set; }
    }

    private sealed class MappingCanaryOtherEntity
    {
        public long Id { get; set; }
    }

    /// <summary>映射自检：显式忽略的属性必须真实存在且不可写（防止忽略列表写错导致列缺失）</summary>
    [Fact]
    public void 映射忽略属性必须有效()
    {
        var fsql = MappedFreeSql.Value;

        foreach (var (type, ignored) in fsql.IgnoredProperties())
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
        var fsql = MappedFreeSql.Value;

        foreach (var (type, ignored) in fsql.IgnoredProperties())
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

    /// <summary>共享内核：通用原语，不得依赖任何 MudAdmin 业务程序集</summary>
    [Fact]
    public void 共享内核不得依赖业务程序集()
    {
        var result = Types.InAssembly(SharedKernel)
            .ShouldNot()
            .HaveDependencyOnAny("MudAdmin.Api", "MudAdmin.Application", "MudAdmin.Domain", "MudAdmin.Infrastructure", "MudAdmin.Hosting", "MudAdmin.Install", "MudAdmin.Seeding")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    /// <summary>共享内核：标记特性/领域原语归队后仍保持零 Web 框架依赖（MVC 件禁止渗入）</summary>
    [Fact]
    public void 共享内核不得依赖Web框架()
    {
        var result = Types.InAssembly(SharedKernel)
            .ShouldNot()
            .HaveDependencyOnAny("Microsoft.AspNetCore")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    /// <summary>核心程序集（宿主除外）不得依赖任何模块：模块是最外层叶子，核心对模块编译期不可见</summary>
    [Fact]
    public void 核心程序集不得依赖模块()
    {
        foreach (var core in new[] { Contracts, Application, Infrastructure, Domain, SharedKernel })
        {
            var result = Types.InAssembly(core)
                .ShouldNot()
                .HaveDependencyOnAny("MudAdmin.Modules")
                .GetResult();

            Assert.True(result.IsSuccessful, $"{core.GetName().Name}: {Describe(result)}");
        }
    }

    /// <summary>
    /// 模块边界：不得依赖系统聚合/系统用例/宿主专属命名空间/其他模块。
    /// 宿主边界用专属命名空间前缀（MudAdmin.Api 前缀会误伤横切的 MudAdmin.Api.Contracts）。
    /// </summary>
    [Fact]
    public void 模块不得依赖核心业务层与宿主或其他模块()
    {
        foreach (var module in ModuleAssemblies)
        {
            var forbidden = new List<string>
            {
                "MudAdmin.Domain",
                "MudAdmin.Application",
                "MudAdmin.Api.Controllers",
                "MudAdmin.Api.Filters",
                "MudAdmin.Api.Middleware",
                "MudAdmin.Api.OperLog"
            };
            // 三拆后同模块 Core/Api/Jobs 互引合法；只禁止跨模块依赖
            var family = ModuleFamily(module.GetName().Name!);
            forbidden.AddRange(ModuleAssemblies
                .Select(a => ModuleFamily(a.GetName().Name!))
                .Where(f => !f.Equals(family, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase));

            var result = Types.InAssembly(module)
                .ShouldNot()
                .HaveDependencyOnAny(forbidden.ToArray())
                .GetResult();

            Assert.True(result.IsSuccessful, $"{module.GetName().Name}: {Describe(result)}");
        }
    }

    /// <summary>宿主层与模块：控制器不得直接使用 ORM（查询/写入必须走 Command/Query）</summary>
    [Fact]
    public void 控制器不得依赖FreeSql()
    {
        var result = Types.InAssembly(Api)
            .That().ResideInNamespaceMatching("^MudAdmin\\.Api\\.Controllers")
            .ShouldNot()
            .HaveDependencyOnAny("FreeSql", "MudAdmin.Infrastructure", "MudAdmin.Hosting", "MudAdmin.Install", "MudAdmin.Seeding")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));

        foreach (var module in ModuleAssemblies)
        {
            var moduleResult = Types.InAssembly(module)
                .That().ResideInNamespaceMatching("^MudAdmin\\.Modules\\.[^.]+\\.Controllers")
                .ShouldNot()
                .HaveDependencyOnAny("FreeSql")
                .GetResult();

            Assert.True(moduleResult.IsSuccessful, $"{module.GetName().Name}: {Describe(moduleResult)}");
        }
    }

    /// <summary>
    /// 宿主层与模块：所有 Controller 动作必须显式返回 R&lt;T&gt;（含 Task/ValueTask 包装），
    /// 文件下载动作豁免（FileResult 及其子类）、SSE 流式端点豁免（[SseEndpoint]，直接写 text/event-stream）。
    /// 隐式包装会让 OpenAPI 文档与实际响应体不一致。
    /// </summary>
    [Fact]
    public void 控制器动作必须显式返回R包装()
    {
        var offenders = ControllerTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => m.GetCustomAttributes().Any(a => a is HttpMethodAttribute))
            .Where(m => !ReturnsROrFile(m.ReturnType))
            .Where(m => !m.IsDefined(typeof(MudAdmin.Api.Push.SseEndpointAttribute)))
            .Select(m => $"{m.DeclaringType?.Name}.{m.Name}")
            .ToList();

        Assert.Empty(offenders);
    }

    /// <summary>宿主层与模块：每个 Controller 动作必须有显式权限标注（类级或方法级 Authorize/AllowAnonymous）</summary>
    [Fact]
    public void 控制器动作必须显式标注权限()
    {
        var offenders = ControllerTypes()
            .Where(t => !t.IsDefined(typeof(AuthorizeAttribute)) && !t.IsDefined(typeof(AllowAnonymousAttribute)))
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => m.GetCustomAttributes().Any(a => a is HttpMethodAttribute))
            .Where(m => !m.IsDefined(typeof(AuthorizeAttribute)) && !m.IsDefined(typeof(AllowAnonymousAttribute)))
            .Select(m => $"{m.DeclaringType?.Name}.{m.Name}")
            .ToList();

        Assert.Empty(offenders);
    }

    /// <summary>
    /// 集成事件传输实现归属（WP-E）：端口在 Contracts、唯一实现必须在 Platform.Messaging，
    /// 禁止在 Application/宿主/模块/其他适配器定义实现——否则内层会直接绑定具体传输（MQ/HTTP），
    /// 也避免"某模块私自开一条跨进程通道"绕过发件箱的可靠投递语义。
    /// </summary>
    [Fact]
    public void 集成事件传输实现必须位于基础设施层()
    {
        var port = typeof(MudAdmin.Api.Contracts.Messaging.IIntegrationEventTransport);
        var platform = typeof(MudAdmin.Platform.Serialization.Translation.TranslationService).Assembly;
        var adapters = new[]
        {
            typeof(MudAdmin.Persistence.FreeSql.Persistence.FreeSqlConfigurator).Assembly,
            typeof(MudAdmin.Caching.Redis.RedisService).Assembly,
            typeof(MudAdmin.Documents.Excel.ExcelExporter).Assembly,
            typeof(MudAdmin.Identity.TokenService).Assembly,
            typeof(MudAdmin.AI.Models.AiModelRegistry).Assembly,
            platform,
        };
        var offenders = new[] { Contracts, Application, Infrastructure, Api, JobWorker, AiWorker }
            .Concat(adapters)
            .Distinct()
            .Concat(ModuleAssemblies)
            .SelectMany(assembly => assembly.GetTypes())
            .Where(t => t is { IsClass: true, IsAbstract: false } && port.IsAssignableFrom(t))
            .Where(t => t.Assembly != platform || t.Namespace != "MudAdmin.Platform.Messaging")
            .Select(t => t.FullName)
            .ToList();

        Assert.Empty(offenders);
    }

    /// <summary>核心 + 模块的 Domain 命名空间类型（实体/事件/原语判定统一走 SharedKernel）</summary>
    private static IEnumerable<Type> DomainEntitiesAndEvents()
        => new[] { Domain }.Concat(ModuleAssemblies)
            .SelectMany(a => a.GetTypes())
            .Where(t => t.Namespace is not null
                        && (t.Namespace.StartsWith("MudAdmin.Domain.", StringComparison.Ordinal)
                            || ModuleAssemblies.Any(m => t.Namespace!.StartsWith(
                                ModuleFamily(m.GetName().Name!) + ".Domain", StringComparison.Ordinal))));

    /// <summary>核心 + 模块的控制器类型（前缀匹配，覆盖 Controllers/System 等子命名空间）</summary>
    private static IEnumerable<Type> ControllerTypes()
        => new[] { Api }.Concat(ModuleAssemblies)
            .SelectMany(a => a.GetTypes())
            .Where(t => t.Namespace is not null
                        && (t.Namespace.StartsWith("MudAdmin.Api.Controllers", StringComparison.Ordinal)
                            || (t.Namespace.StartsWith("MudAdmin.Modules.", StringComparison.Ordinal)
                                && t.Namespace.Contains(".Controllers", StringComparison.Ordinal))));

    /// <summary>
    /// 含模块贡献点的映射容器（不连库）。首次访问时构建并缓存：
    /// <see cref="FreeSqlEntityMappings.ConfigureEntityMappings"/> 自带清空重建、结果与执行次数无关，
    /// 四个映射门禁无需各自重跑一遍反射扫描 + 全部贡献者实例化。
    /// </summary>
    private static readonly Lazy<IFreeSql> MappedFreeSql = new(BuildMappedFreeSql);

    private static IFreeSql BuildMappedFreeSql()
        => new FreeSql.FreeSqlBuilder()
            .UseConnectionString(FreeSql.DataType.MySql,
                "Server=127.0.0.1;Port=3306;Database=mudadmin;Uid=root;Pwd=root;")
            .UseAutoSyncStructure(false)
            .Build()
            .ConfigureEntityMappings(typeof(MudAdmin.Persistence.FreeSql.Persistence.FreeSqlEntityMappings).Assembly, ModuleAssemblies);

    /// <summary>解包 Task/ValueTask 后判断是否为 R&lt;T&gt; 或 FileResult（文件下载豁免）</summary>
    private static bool ReturnsROrFile(Type type)
    {
        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            if (definition == typeof(Task<>) || definition == typeof(ValueTask<>))
            {
                type = type.GetGenericArguments()[0];
            }
        }
        return (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(MudAdmin.SharedKernel.Domain.R<>))
               || typeof(FileResult).IsAssignableFrom(type);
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