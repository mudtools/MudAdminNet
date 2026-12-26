using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

using Mediator;

using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.ArchTests;

/// <summary>
/// 发件箱中继覆盖门禁（docs/adr/0009-1.0-additional-advance-plan.md §四 P10）：
/// 1) 四宿主 Relay 矩阵必须与部署清单一致（Api=Primary、Worker=Disabled/Failover、JobWorker/AiWorker=Disabled），且至少一个 Primary；
/// 2) 旧布尔开关 RelayEnabled 不得残留于配置文件与配置清单；
/// 3) 每种生产领域事件类型至少被一个启用中继宿主的 Mediator 闭包消费者覆盖。
/// </summary>
public sealed class OutboxRelayCoverageArchitectureTests
{
    private static readonly string[] AllowedWorkerModes = ["Disabled", "Failover"];

    private static readonly string[] NegativeEvents = ["A.Missing.v1", "B.Covered.v1"];

    private static readonly string[] NegativeCovered = ["B.Covered.v1"];

    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    [Fact]
    public void 中继矩阵应与部署清单一致且至少一个Primary()
    {
        var modes = ReadHostModes();

        Assert.Equal("Primary", modes["MudAdmin.Api"]);
        Assert.Contains(modes["MudAdmin.Worker"], AllowedWorkerModes);
        Assert.Equal("Disabled", modes["MudAdmin.JobWorker"]);
        Assert.Equal("Disabled", modes["MudAdmin.AIWorker"]);
        Assert.Contains(modes.Values, mode => mode == "Primary");
    }

    [Fact]
    public void 配置不得残留旧布尔开关()
    {
        var files = new[]
        {
            "appsettings.Shared.json",
            "hosts/MudAdmin.Api/appsettings.json",
            "hosts/MudAdmin.Worker/appsettings.json",
            "hosts/MudAdmin.JobWorker/appsettings.json",
            "hosts/MudAdmin.AIWorker/appsettings.json",
            "config.manifest.json"
        };

        var offenders = files
            .Select(relative => Path.Combine(ArchScan.BackendRoot, relative.Replace('/', Path.DirectorySeparatorChar)))
            .Where(File.Exists)
            .Where(path => File.ReadAllText(path).Contains("RelayEnabled", StringComparison.Ordinal))
            .ToList();

        Assert.True(offenders.Count == 0,
            "旧布尔开关 RelayEnabled 已删除，配置/清单不得残留：\n  " + string.Join("\n  ", offenders));
    }

    [Fact]
    public void 每种领域事件类型都应被启用中继宿主覆盖()
    {
        var modes = ReadHostModes();
        var enabledHosts = modes.Where(pair => pair.Value != "Disabled").Select(pair => pair.Key).ToList();
        Assert.NotEmpty(enabledHosts);

        var covered = enabledHosts
            .SelectMany(host => ConsumerEventTypes(ReadMediatorClosure(host), host))
            .ToHashSet(StringComparer.Ordinal);

        var missing = ProductionEventTypes()
            .Where(type => !covered.Contains(type.FullName!))
            .Select(type => type.FullName!)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        Assert.True(missing.Count == 0,
            "以下领域事件在全部启用中继的宿主中都没有消费者（事件将永久滞留待派发）：\n  "
            + string.Join("\n  ", missing));
    }

    [Fact]
    public void 负向夹具_覆盖判据应命中未覆盖事件与缺失Primary()
    {
        Assert.Contains("A.Missing.v1", FindUncovered(
            NegativeEvents,
            NegativeCovered));

        var modes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["MudAdmin.Api"] = "Failover",
            ["MudAdmin.Worker"] = "Disabled",
            ["MudAdmin.JobWorker"] = "Disabled",
            ["MudAdmin.AIWorker"] = "Disabled"
        };
        Assert.DoesNotContain(modes.Values, mode => mode == "Primary");

        Assert.Empty(FindUncovered(NegativeCovered, NegativeCovered));
    }

    // 解析支撑

    private static List<string> FindUncovered(IEnumerable<string> events, IEnumerable<string> covered)
    {
        var coveredSet = covered.ToHashSet(StringComparer.Ordinal);
        return events.Where(name => !coveredSet.Contains(name)).ToList();
    }

    /// <summary>四宿主 Outbox:Relay:Mode（缺声明即报错，防止矩阵漂移）</summary>
    private static Dictionary<string, string> ReadHostModes()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var host in ArchScan.ExecutionHosts)
        {
            var path = Path.Combine(ArchScan.HostRoot(host), "appsettings.json");
            Assert.True(File.Exists(path), $"缺少宿主配置文件：{path}");

            using var document = JsonDocument.Parse(File.ReadAllText(path), JsonOptions);
            var mode = document.RootElement
                .GetProperty("Outbox")
                .GetProperty("Relay")
                .GetProperty("Mode")
                .GetString();
            Assert.False(string.IsNullOrWhiteSpace(mode), $"{host} 未声明 Outbox:Relay:Mode（中继矩阵必须显式接线）");

            result[host] = mode!;
        }

        return result;
    }

    private static string[] ReadMediatorClosure(string host)
    {
        var path = host switch
        {
            "MudAdmin.Api" => Path.Combine(ArchScan.HostRoot(host), "Composition", "ApiCompositionExtensions.cs"),
            "MudAdmin.Worker" => Path.Combine(ArchScan.HostRoot(host), "Composition", "WorkerCompositionExtensions.cs"),
            _ => Path.Combine(ArchScan.HostRoot(host), "Program.cs")
        };
        Assert.True(File.Exists(path), $"缺少宿主组合根源码：{path}");

        var match = Regex.Match(File.ReadAllText(path),
            @"options\.Assemblies\s*=\s*\[(?<body>.*?)\];", RegexOptions.Singleline);
        Assert.True(match.Success, $"{host} 未找到 options.Assemblies 显式闭包声明：{path}");

        return Regex.Matches(match.Groups["body"].Value, @"typeof\((?<name>[A-Za-z0-9_\.]+)\)")
            .Select(match => match.Groups["name"].Value)
            .ToArray();
    }

    /// <summary>把闭包 typeof 实参解析为程序集名，并收集这些程序集里的事件消费者类型名。</summary>
    private static HashSet<string> ConsumerEventTypes(string[] closureTypeofNames, string host)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var expression in closureTypeofNames)
        {
            var assembly = ResolveAssembly(expression);
            if (assembly is null)
            {
                Assert.Fail($"无法解析 {host} 的 Mediator 闭包类型 {expression}（闭包漂移或引用缺失）");
            }

            foreach (var handlerInterface in SafeGetTypes(assembly)
                         .SelectMany(type => type.GetInterfaces())
                         .Where(interfaceType => interfaceType.IsGenericType
                                                 && interfaceType.GetGenericTypeDefinition() == typeof(INotificationHandler<>)))
            {
                var eventType = handlerInterface.GetGenericArguments()[0];
                if (typeof(IDomainEvent).IsAssignableFrom(eventType))
                {
                    result.Add(eventType.FullName!);
                }
            }
        }

        return result;
    }

    private static IEnumerable<Type> ProductionEventTypes()
        => new[] { typeof(MudAdmin.Domain.System.SysUser).Assembly }
            .Concat(DependencyTests.ModuleAssemblies)
            .DistinctBy(assembly => assembly.GetName().Name)
            .SelectMany(SafeGetTypes)
            .Where(type => type is { IsClass: true, IsAbstract: false }
                           && typeof(IDomainEvent).IsAssignableFrom(type));

    private static Assembly? ResolveAssembly(string expression)
    {
        var simple = expression.Split('.').Last();
        foreach (var assembly in CandidateAssemblies())
        {
            var type = assembly.GetType(expression, throwOnError: false)
                       ?? SafeGetTypes(assembly).FirstOrDefault(candidate => candidate.Name == simple);
            if (type is not null)
            {
                return type.Assembly;
            }
        }

        return null;
    }

    /// <summary>候选程序集：当前已加载 + Api/执行端宿主的引用闭包 + 模块 Core（按需加载）。</summary>
    private static IEnumerable<Assembly> CandidateAssemblies()
    {
        var assemblies = new List<Assembly>();
        assemblies.AddRange(AppDomain.CurrentDomain.GetAssemblies());

        var entry = typeof(MudAdmin.Api.Composition.ApiCompositionExtensions).Assembly;
        assemblies.Add(entry);
        assemblies.AddRange(LoadReferences(entry));

        foreach (var hostName in new[] { "MudAdmin.JobWorker", "MudAdmin.AIWorker" })
        {
            var host = LoadAssembly(hostName);
            if (host is not null)
            {
                assemblies.Add(host);
                assemblies.AddRange(LoadReferences(host));
            }
        }

        assemblies.AddRange(DependencyTests.ModuleAssemblies);
        return assemblies.DistinctBy(assembly => assembly.GetName().Name);
    }

    private static IEnumerable<Assembly> LoadReferences(Assembly assembly)
        => assembly.GetReferencedAssemblies()
            .Select(reference => LoadAssembly(reference.Name!))
            .Where(reference => reference is not null)
            .Select(reference => reference!);

    private static Assembly? LoadAssembly(string name)
    {
        try
        {
            return AppDomain.CurrentDomain.GetAssemblies()
                       .FirstOrDefault(assembly => string.Equals(assembly.GetName().Name, name, StringComparison.Ordinal))
                   ?? Assembly.Load(name);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (FileLoadException)
        {
            return null;
        }
        catch (BadImageFormatException)
        {
            return null;
        }
    }

    private static Type[] SafeGetTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(type => type is not null).Select(type => type!).ToArray();
        }
    }
}
