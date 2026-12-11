using System.Reflection;
using System.Text.RegularExpressions;

using Mediator;
using MudAdmin.Modules.Demo.Domain;
using MudAdmin.Modules.Demo.Notifications;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.ArchTests;

/// <summary>
/// 事件归属门禁（docs/design/JobWorker执行端拆分方案 §9.6.4）：
/// 1) 同一通知类型的消费者不得同时出现在两个执行端白名单（跨端分布意味着任何进程都凑不齐消费者）；
/// 2) 执行端白名单程序集内定义的领域事件，Api 侧必须存在 Handler（防中继抢到行却无人处理）；
/// 3) Jobs 程序集不得定义消息与 Handler（执行器只消费调度上下文，不参与消息链路）。
/// 白名单事实来源为各宿主 Program.cs 的 <c>options.Assemblies</c>（禁止硬编码清单）。
/// </summary>
public sealed class EventOwnershipArchitectureTests
{
    /// <summary>执行端宿主目录（批次 4 落地 AiWorker 后自动纳入；缺失时不误报）</summary>
    private static readonly string[] ExecutionEndHosts = ["MudAdmin.JobWorker", "MudAdmin.AiWorker"];

    private static readonly Assembly Api = typeof(MudAdmin.Api.Controllers.AuthController).Assembly;
    private static readonly Assembly Infrastructure = typeof(MudAdmin.Infrastructure.InfrastructureExtensions).Assembly;
    private static readonly Assembly Persistence =
        typeof(MudAdmin.Persistence.FreeSql.Persistence.FreeSqlConfigurator).Assembly;
    private static readonly Assembly Platform =
        typeof(MudAdmin.Platform.Serialization.Translation.TranslationService).Assembly;

    [Fact]
    public void 同一通知的消费者不得跨执行端重复注册()
    {
        var handledByHost = LoadExecutionEndWhitelists()
            .Select(host => (host.Host, Notifications: HandledNotifications(ResolveWhitelistAssemblies(host.Types).ToArray())))
            .Where(host => host.Notifications.Count > 0)
            .ToList();

        var duplicates = new List<string>();
        for (var i = 0; i < handledByHost.Count; i++)
        {
            for (var j = i + 1; j < handledByHost.Count; j++)
            {
                duplicates.AddRange(handledByHost[i].Notifications
                    .Intersect(handledByHost[j].Notifications)
                    .Select(type => $"{handledByHost[i].Host} / {handledByHost[j].Host} → {type.FullName}"));
            }
        }

        Assert.True(duplicates.Count == 0,
            "同一通知的消费者同时出现在两个执行端时，任一进程都无法独立派发完整：\n  "
            + string.Join("\n  ", duplicates));
    }

    [Fact]
    public void 执行端白名单内的领域事件在Api侧必须有消费者()
    {
        var whitelistAssemblies = LoadExecutionEndWhitelists()
            .SelectMany(host => ResolveWhitelistAssemblies(host.Types))
            .Distinct()
            .ToList();
        Assert.NotEmpty(whitelistAssemblies);

        var events = whitelistAssemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false }
                           && typeof(IDomainEvent).IsAssignableFrom(type))
            .ToList();
        Assert.NotEmpty(events);

        // Api 侧可见的程序集：宿主 + 全部模块（Core/Api；Jobs 按第 3 条不得含 Handler）
        var apiHandled = HandledNotifications(new[] { Api, Infrastructure, Persistence, Platform }
            .Concat(DependencyTests.ModuleAssemblies).ToArray());

        var missing = events.Where(evt => !apiHandled.Contains(evt)).Select(evt => evt.FullName!).ToList();
        Assert.True(missing.Count == 0,
            "以下领域事件只在执行端定义/消费，Api 中继抢到 Outbox 行后无人处理：\n  "
            + string.Join("\n  ", missing));

        // 金丝雀：Detector 必须真实命中已知消费者对，避免门禁空转
        var demoCore = DependencyTests.ModuleAssemblies.Single(a =>
            string.Equals(a.GetName().Name, "MudAdmin.Modules.Demo.Core", StringComparison.Ordinal));
        Assert.Contains(typeof(TestDemoValueChangedEvent),
            HandledNotifications(demoCore));
    }

    [Fact]
    public void Jobs程序集不得定义消息与处理器()
    {
        var jobsAssemblies = DependencyTests.ModuleAssemblies
            .Where(a => a.GetName().Name!.EndsWith(".Jobs", StringComparison.Ordinal))
            .ToList();
        Assert.NotEmpty(jobsAssemblies);

        var offenders = jobsAssemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(IsMessageOrHandler)
            .Select(type => type.FullName!)
            .ToList();

        Assert.True(offenders.Count == 0,
            "Jobs 程序集只能定义调度执行器，不得声明/消费消息（否则执行端会静默进入消息链路）：\n  "
            + string.Join("\n  ", offenders));
    }

    /// <summary>从宿主 Program.cs 提取 <c>options.Assemblies = [ ... ]</c> 的类型名清单。</summary>
    private static IReadOnlyList<(string Host, List<string> Types)> LoadExecutionEndWhitelists()
    {
        var root = FindRepositoryRoot();
        var result = new List<(string Host, List<string> Types)>();
        foreach (var host in ExecutionEndHosts)
        {
            var path = Path.Combine(root, "backend", "hosts", host, "Program.cs");
            if (!File.Exists(path))
            {
                continue;
            }

            var text = File.ReadAllText(path);
            var match = Regex.Match(text, @"options\.Assemblies\s*=\s*\[(?<body>.*?)\];",
                RegexOptions.Singleline);
            if (!match.Success)
            {
                continue;
            }

            var types = Regex.Matches(match.Groups["body"].Value, @"typeof\((?<name>[A-Za-z0-9_]+)\)")
                .Select(match => match.Groups["name"].Value)
                .ToList();
            result.Add((host, types));
        }

        // 金丝雀：事实来源解析必须命中典型样本，否则后续断言可能空转
        Assert.Contains(result, host => host.Host == "MudAdmin.JobWorker"
                                         && host.Types.Contains("WorkflowModule", StringComparer.Ordinal)
                                         && host.Types.Contains("DocumentLibraryModule", StringComparer.Ordinal));
        return result;
    }

    private static IEnumerable<Assembly> ResolveWhitelistAssemblies(IEnumerable<string> typeNames)
    {
        var candidates = DependencyTests.ModuleAssemblies
            .Concat(new[] { Infrastructure, Persistence, Platform })
            .SelectMany(assembly => assembly.GetTypes())
            .ToList();

        foreach (var name in typeNames)
        {
            var type = candidates.FirstOrDefault(type => type.Name == name);
            if (type is not null)
            {
                yield return type.Assembly;
            }
        }
    }

    private static HashSet<Type> HandledNotifications(params Assembly[] assemblies)
        => assemblies
            .DistinctBy(assembly => assembly.GetName().Name)
            .SelectMany(assembly => assembly.GetTypes())
            .SelectMany(type => type.GetInterfaces())
            .Where(interfaceType => interfaceType.IsGenericType
                                    && interfaceType.GetGenericTypeDefinition() == typeof(INotificationHandler<>))
            .Select(interfaceType => interfaceType.GetGenericArguments()[0])
            .ToHashSet();

    private static bool IsMessageOrHandler(Type type)
    {
        if (type.IsInterface || type.IsAbstract)
        {
            return false;
        }

        return type.GetInterfaces().Any(interfaceType =>
            interfaceType.IsGenericType
            && (interfaceType.GetGenericTypeDefinition() == typeof(IRequestHandler<,>)
                || interfaceType.GetGenericTypeDefinition() == typeof(INotificationHandler<>)
                || interfaceType.GetGenericTypeDefinition() == typeof(IRequest<>)));
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "backend", "MudAdmin.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException($"未能从 {AppContext.BaseDirectory} 向上定位仓库根（backend/MudAdmin.slnx）");
    }
}
