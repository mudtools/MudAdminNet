using System.Reflection;
using System.Text.RegularExpressions;

using Mediator;

namespace MudAdmin.ArchTests;

/// <summary>
/// Mediator 注册闭包门禁（docs/adr/0009-1.0-additional-advance-plan.md §四 P9 / ADR-0000 §五规则1）：
/// 1) <c>MudAdmin.Api</c> 的 <c>options.Assemblies</c> 必须显式列出全部“含 Handler 的生产程序集”与“被这些 Handler 消费的通知消息所在程序集”，不得留空（留空=扫描全部引用程序集）；
///    且与 <c>MediatorAssemblyMarkers</c> 标记清单逐项一致，防止两份清单漂移；
/// 2) 闭包必须精确等于上述两个集合的并集——多一个（Jobs/模块 Api）或少一个（漏注册）都报错；
/// 3) 四宿主的闭包均须覆盖其处理器消费的全部消息（请求/命令/查询/流式/通知）所在程序集（漏列即静默短路）；
/// 4) 负向夹具自证判据：静态字段实参、漏 Handler 程序集、漏消息程序集、混入 Jobs 均被判红。
/// </summary>
public sealed class MediatorAssemblyClosureArchitectureTests
{
    private static readonly Assembly Api = typeof(MudAdmin.Api.Composition.ApiCompositionExtensions).Assembly;

    [Fact]
    public void Api的Mediator闭包应与标记清单逐项一致()
    {
        var source = ReadApiCompositionSource();
        var options = ParseTypeofNames(source, "options.Assemblies");
        var markers = ParseTypeofNames(source, "MediatorAssemblyMarkers");

        Assert.False(options.Count == 0, "Api 未设置 options.Assemblies（留空即扫描全部引用程序集，注册面会随引用漂移）");
        Assert.Equal(options, markers);
    }

    [Fact]
    public void Api的Mediator闭包应覆盖含Handler程序集及其通知消息程序集()
    {
        var closure = ClosureAssemblyNames();
        var expected = ExpectedClosureAssemblies();

        var missing = expected.Except(closure, StringComparer.Ordinal).ToList();
        var extra = closure.Except(expected, StringComparer.Ordinal).ToList();

        Assert.True(missing.Count == 0,
            "以下含 Handler 的程序集或其消费的消息程序集未纳入 Mediator 闭包"
            + "（源生成器不登记消息不在扫描集的处理器，发送/发布会静默短路）：\n  "
            + string.Join("\n  ", missing));
        Assert.True(extra.Count == 0,
            "闭包含入了既无 Handler、也不定义被消费消息的程序集（多为 Jobs/模块 Api，属注册面漂移）：\n  "
            + string.Join("\n  ", extra));
    }

    [Fact]
    public void 闭包内的消息程序集应被闭包内处理器真实消费()
    {
        var handlerAssemblies = ClosureAssemblyNames()
            .Where(name => HasHandlers(LoadAssembly(name)))
            .ToList();
        var consumedMessageAssemblies = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in handlerAssemblies)
        {
            CollectMessageAssemblies(LoadAssembly(name)!, consumedMessageAssemblies);
        }

        var offenders = ClosureAssemblyNames()
            .Where(name => !HasHandlers(LoadAssembly(name))
                           && !consumedMessageAssemblies.Contains(name))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        Assert.True(offenders.Count == 0,
            "闭包内程序集既无消息处理器、也不定义任何被消费的消息（标记可能已失效）：\n  "
            + string.Join("\n  ", offenders));
    }

    [Fact]
    public void 闭包不得包含Jobs或模块Api程序集()
    {
        var offenders = ClosureAssemblyNames()
            .Where(name => name.EndsWith(".Jobs", StringComparison.Ordinal)
                           || name.StartsWith("MudAdmin.Modules.", StringComparison.Ordinal)
                              && name.EndsWith(".Api", StringComparison.Ordinal))
            .ToList();

        Assert.True(offenders.Count == 0,
            "Jobs/模块 Api 只含执行器或控制器，不应进入 Mediator 扫描面：\n  " + string.Join("\n  ", offenders));

        // 金丝雀：Api 宿主自身确有处理器（AI 工具授权/列表），证明"含入口程序集"不是多余约束
        Assert.True(HasHandlers(Api), "Api 入口程序集未检出消息处理器，闭包判据可能已失真");
    }

    [Fact]
    public void 各宿主闭包都应覆盖其处理器消费的全部消息程序集()
    {
        foreach (var (host, relative) in HostClosures())
        {
            var sourcePath = Path.Combine(ArchScan.HostRoot(host), relative);
            Assert.True(File.Exists(sourcePath), $"缺少宿主组合根源码：{sourcePath}");
            var match = Regex.Match(File.ReadAllText(sourcePath),
                @"options\.Assemblies\s*=\s*\[(?<body>.*?)\];", RegexOptions.Singleline);
            Assert.True(match.Success, $"{host} 未声明 options.Assemblies");

            var closure = Regex.Matches(match.Groups["body"].Value, @"typeof\((?<name>[A-Za-z0-9_\.]+)\)")
                .Select(m => m.Groups["name"].Value)
                .Select(ResolveAssemblyName)
                .Where(name => !string.IsNullOrEmpty(name))
                .Select(name => name!)
                .Distinct(StringComparer.Ordinal)
                .ToHashSet(StringComparer.Ordinal);

            Assert.False(closure.Count == 0, $"{host} 的闭包未能解析出任何程序集");

            var missing = closure
                .SelectMany(name => MessageAssemblies(LoadAssembly(name)!))
                .Where(message => !closure.Contains(message))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToList();

            Assert.True(missing.Count == 0,
                $"{host} 的 Mediator 闭包未包含以下消息程序集（发送/发布会静默短路）：\n  "
                + string.Join("\n  ", missing));
        }
    }

    private static IEnumerable<(string Host, string Relative)> HostClosures()
    {
        yield return ("MudAdmin.Api", Path.Combine("Composition", "ApiCompositionExtensions.cs"));
        yield return ("MudAdmin.Worker", Path.Combine("Composition", "WorkerCompositionExtensions.cs"));
        yield return ("MudAdmin.JobWorker", "Program.cs");
        yield return ("MudAdmin.AIWorker", "Program.cs");
    }

    private static List<string> MessageAssemblies(Assembly assembly)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        CollectMessageAssemblies(assembly, result);
        return result.ToList();
    }

    [Fact]
    public void 负向夹具_闭包判据应命中静态字段_漏项_Jobs混入()
    {
        // 1) 静态字段实参：不是类型，必须解析失败（否则门禁可被"看起来像闭包"的写法绕过）
        const string staticFieldForm = "options.Assemblies = [typeof(MediatorAssemblyMarkers)];";
        Assert.Null(ParseClosureAssemblyNames(staticFieldForm).FirstOrDefault());

        // 2) 漏项判据：真实闭包去掉任一含 Handler 程序集后，必须被"漏注册"分支命中
        var closure = ClosureAssemblyNames();
        var expected = ExpectedClosureAssemblies();
        var withoutPlatform = closure.Where(name => name != "MudAdmin.Platform").ToList();
        Assert.Contains("MudAdmin.Platform", expected.Except(withoutPlatform, StringComparer.Ordinal));

        // 2b) 漏消息程序集判据：去掉 Api.Contracts 后，必须被"漏注册"分支命中（登录日志/操作日志会静默短路）
        var withoutContracts = closure.Where(name => name != "MudAdmin.Api.Contracts").ToList();
        Assert.Contains("MudAdmin.Api.Contracts", expected.Except(withoutContracts, StringComparer.Ordinal));

        // 3) 越界判据：混入 Jobs 程序集后，必须被"多出一个"分支命中
        var withJobs = closure.Concat(["MudAdmin.Modules.Workflow.Jobs"]).ToList();
        Assert.Contains("MudAdmin.Modules.Workflow.Jobs", withJobs.Except(expected, StringComparer.Ordinal));
    }

    // 解析与反射

    private static string ReadApiCompositionSource()
    {
        var path = Path.Combine(ArchScan.HostRoot("MudAdmin.Api"), "Composition", "ApiCompositionExtensions.cs");
        Assert.True(File.Exists(path), $"缺少 Api 组合根源码：{path}");
        return File.ReadAllText(path);
    }

    private static List<string> ParseTypeofNames(string source, string assignment)
    {
        var match = Regex.Match(source, $@"{Regex.Escape(assignment)}\s*=\s*\[(?<body>.*?)\];",
            RegexOptions.Singleline);
        if (!match.Success)
        {
            return [];
        }

        return Regex.Matches(match.Groups["body"].Value, @"typeof\((?<name>[A-Za-z0-9_\.]+)\)")
            .Select(match => match.Groups["name"].Value)
            .ToList();
    }

    private static List<string> ClosureAssemblyNames()
        => ParseClosureAssemblyNames(ReadApiCompositionSource());

    /// <summary>把闭包源码解析为程序集名清单（解析不到的类型忽略，由"漏注册"断言兜底）。</summary>
    private static List<string> ParseClosureAssemblyNames(string source)
        => ParseTypeofNames(source, "options.Assemblies")
            .Select(ResolveAssemblyName)
            .Where(name => !string.IsNullOrEmpty(name))
            .Select(name => name!)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

    /// <summary>把 typeof 实参的短名/全限定名解析为所属程序集名（找不到时返回 null，由调用方过滤）。</summary>
    private static string? ResolveAssemblyName(string expression)
    {
        var simple = expression.Split('.').Last();
        foreach (var assembly in CandidateAssemblies())
        {
            var type = assembly.GetType(expression, throwOnError: false)
                       ?? SafeGetTypes(assembly).FirstOrDefault(candidate => candidate.Name == simple);
            if (type is not null)
            {
                return type.Assembly.GetName().Name;
            }
        }

        return null;
    }

    /// <summary>候选程序集：Api 宿主自身 + 其全部引用（按需加载）+ 模块 Core，确保短名/全限定名都能解析。</summary>
    private static IEnumerable<Assembly> CandidateAssemblies()
    {
        var assemblies = new List<Assembly> { Api };
        assemblies.AddRange(Api.GetReferencedAssemblies()
            .Select(reference => LoadAssembly(reference.Name!))
            .Where(assembly => assembly is not null)
            .Select(assembly => assembly!));
        assemblies.AddRange(DependencyTests.ModuleAssemblies);

        return assemblies.DistinctBy(assembly => assembly.GetName().Name);
    }

    private static HashSet<string> ExpectedClosureAssemblies()
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in Api.GetReferencedAssemblies().Select(reference => reference.Name!))
        {
            var assembly = LoadAssembly(name);
            if (assembly is not null && HasHandlers(assembly))
            {
                result.Add(assembly.GetName().Name!);
            }
        }

        if (HasHandlers(Api))
        {
            result.Add(Api.GetName().Name!);
        }

        // 消息程序集：闭包内每个 Handler 消费的消息类型所在程序集必须一并登记，
        // 否则源生成器既不注册该处理器，也不生成对应的发送/发布分支。
        foreach (var name in result.ToList())
        {
            CollectMessageAssemblies(LoadAssembly(name)!, result);
        }

        return result;
    }

    /// <summary>收集程序集内全部消息处理器（请求/命令/查询/流式/通知）消费的消息类型所在程序集名。</summary>
    private static void CollectMessageAssemblies(Assembly assembly, HashSet<string> target)
    {
        foreach (var type in SafeGetTypes(assembly))
        {
            if (type.IsAbstract)
            {
                continue;
            }

            foreach (var interfaceType in type.GetInterfaces())
            {
                if (!interfaceType.IsGenericType
                    || !IsMessageHandlerInterface(interfaceType.GetGenericTypeDefinition().FullName ?? string.Empty))
                {
                    continue;
                }

                target.Add(interfaceType.GetGenericArguments()[0].Assembly.GetName().Name!);
            }
        }
    }

    /// <summary>
    /// 判定接口是否为 Mediator 消息处理器（请求/命令/查询/流式/通知）之一。
    /// 源生成器对这几类消息共用同一规则：消息类型不在 options.Assemblies 扫描闭包内即不生成处理器注册与派发代码。
    /// </summary>
    private static bool IsMessageHandlerInterface(string definitionFullName)
    {
        const string prefix = "Mediator.";
        if (!definitionFullName.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var name = definitionFullName[prefix.Length..];
        return name.StartsWith("INotificationHandler`", StringComparison.Ordinal)
               || name.StartsWith("IRequestHandler`", StringComparison.Ordinal)
               || name.StartsWith("ICommandHandler`", StringComparison.Ordinal)
               || name.StartsWith("IQueryHandler`", StringComparison.Ordinal)
               || name.StartsWith("IStreamRequestHandler`", StringComparison.Ordinal)
               || name.StartsWith("IStreamCommandHandler`", StringComparison.Ordinal)
               || name.StartsWith("IStreamQueryHandler`", StringComparison.Ordinal);
    }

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

    private static bool HasHandlers(Assembly? assembly)
    {
        if (assembly is null)
        {
            return false;
        }

        var types = SafeGetTypes(assembly);

        return types.Any(type =>
        {
            if (type.IsAbstract)
            {
                return false;
            }

            return type.GetInterfaces().Any(interfaceType =>
            {
                if (!interfaceType.IsGenericType)
                {
                    return false;
                }

                return IsMessageHandlerInterface(interfaceType.GetGenericTypeDefinition().FullName ?? string.Empty);
            });
        });
    }
}
