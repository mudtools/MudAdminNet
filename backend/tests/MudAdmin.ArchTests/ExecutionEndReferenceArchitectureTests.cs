using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace MudAdmin.ArchTests;

/// <summary>
/// 执行端引用面门禁（docs/需求说明-01-系统基础设施.md §4.1 / §9.7 D18）：
/// 执行端只允许引用本端会用到的能力，禁止把 Web 专属能力（Identity 认证、Platform 序列化/MQTT）
/// 或无关注入成本的重适配器（Persistence/Caching/组合根 Infrastructure）拖进执行进程；
/// 模块三拆后执行端只能引 Core/Jobs，不得引 Api 程序集。
/// 事实来源是各执行端 csproj 的 ProjectReference（禁止硬编码"实际引用了什么"，只维护禁用清单）。
/// </summary>
public sealed class ExecutionEndReferenceArchitectureTests
{
    /// <summary>宿主内定义端口实现（<c>internal [sealed] class X : IXxx</c>）的识别式</summary>
    private static readonly Regex PortStubPattern =
        new(@"internal\s+(?:sealed\s+)?class\s+\w+\s*:\s*I\w+", RegexOptions.Compiled);

    /// <summary>宿主 → 禁止的直接项目引用程序集名（精确匹配）；所有宿主另禁 *.Api 模块程序集</summary>
    private static readonly (string Host, string[] Forbidden)[] Rules =
    [
        ("MudAdmin.JobWorker",
        [
            "MudAdmin.Identity",
            "MudAdmin.Documents",
            "MudAdmin.Ai",
            "MudAdmin.Infrastructure",
            "MudAdmin.Install",
            "MudAdmin.Seeding",
            // 持久化/缓存由 Hosting 传递引入；直接引用会把适配器选择权交给执行端
            "MudAdmin.Caching.Redis",
            "MudAdmin.Persistence.FreeSql",
            "MudAdmin.Platform"
        ]),
        ("MudAdmin.AiWorker",
        [
            "MudAdmin.Identity",
            "MudAdmin.Infrastructure",
            "MudAdmin.Install",
            "MudAdmin.Seeding",
            "MudAdmin.Caching.Redis",
            "MudAdmin.Persistence.FreeSql",
            "MudAdmin.Platform",
            "MudAdmin.Modules.Workflow.Core",
            "MudAdmin.Modules.Workflow.Jobs",
            "MudAdmin.Modules.DocumentLibrary.Core",
            "MudAdmin.Modules.DocumentLibrary.Jobs",
            "MudAdmin.Modules.Demo.Core",
            "MudAdmin.Modules.Demo.Jobs"
        ]),
        ("MudAdmin.Worker",
        [
            "MudAdmin.Identity",
            "MudAdmin.Infrastructure",
            "MudAdmin.Install",
            "MudAdmin.Seeding",
            "MudAdmin.Caching.Redis",
            "MudAdmin.Persistence.FreeSql",
            "MudAdmin.Platform"
        ]),
    ];

    [Fact]
    public void 执行端引用面符合拆分约束()
    {
        var root = FindRepositoryRoot();
        var offenders = new List<string>();

        foreach (var (host, forbidden) in Rules)
        {
            var csproj = Path.Combine(root, "backend", "hosts", host, host + ".csproj");
            Assert.True(File.Exists(csproj), $"未找到执行端项目：{csproj}");

            foreach (var reference in ProjectReferences(csproj))
            {
                if (IsForbidden(host, reference))
                {
                    offenders.Add($"{host} → {reference}");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "执行端引用面违规（重能力/他端能力会拖入执行进程，且消息白名单与 DI 装配随之漂移）：\n  "
            + string.Join("\n  ", offenders));
    }

    /// <summary>
    /// 端口兜底必须集中在 Infrastructure.Hosting（docs/需求说明-01-系统基础设施.md §4.3 / §9.9-4）：
    /// 执行端宿主在 Program.cs 里自带端口占位实现会让兜底再次散落，且真实实现装配顺序难以核对。
    /// </summary>
    [Fact]
    public void 执行端宿主不得自带端口兜底实现()
    {
        var root = FindRepositoryRoot();
        var offenders = Rules
            .Select(rule => Path.Combine(root, "backend", "hosts", rule.Host, "Program.cs"))
            .Where(File.Exists)
            .Where(path => PortStubPattern.IsMatch(File.ReadAllText(path)))
            .Select(Path.GetFileName)
            .ToList();

        // 金丝雀：判据必须命中"宿主内定义端口实现"的典型形态，且不误伤顶层语句的日志类
        Assert.Matches(PortStubPattern, "internal sealed class UnavailableFoo : IFoo");
        Assert.DoesNotMatch(PortStubPattern, "internal static partial class StartupLog");

        Assert.True(offenders.Count == 0,
            "执行端宿主自带端口占位实现，端口兜底应统一放 MudAdmin.Infrastructure.Hosting：\n  "
            + string.Join("\n  ", offenders));
    }

    /// <summary>金丝雀自证：判据必须命中典型违规并不误伤合法引用，否则门禁会静默失效</summary>
    [Fact]
    public void 引用面判据应命中典型样本()
    {
        Assert.True(IsForbidden("MudAdmin.JobWorker", "MudAdmin.Identity"));
        Assert.True(IsForbidden("MudAdmin.JobWorker", "MudAdmin.Documents"));
        Assert.True(IsForbidden("MudAdmin.JobWorker", "MudAdmin.Ai"));
        // 适配器必须由 Hosting 传递引入，执行端直接引用即违规（含真实程序集名的全称匹配）
        Assert.True(IsForbidden("MudAdmin.JobWorker", "MudAdmin.Persistence.FreeSql"));
        Assert.True(IsForbidden("MudAdmin.JobWorker", "MudAdmin.Caching.Redis"));
        Assert.False(IsForbidden("MudAdmin.JobWorker", "MudAdmin.Application"));
        Assert.False(IsForbidden("MudAdmin.JobWorker", "MudAdmin.Platform.Scheduling"));
        Assert.False(IsForbidden("MudAdmin.JobWorker", "MudAdmin.Platform.Storage"));
        Assert.False(IsForbidden("MudAdmin.JobWorker", "MudAdmin.Modules.Workflow.Core"));
        // AiWorker 允许 Ai/Documents，禁止 Platform 与其他模块
        Assert.False(IsForbidden("MudAdmin.AiWorker", "MudAdmin.Ai"));
        Assert.False(IsForbidden("MudAdmin.AiWorker", "MudAdmin.Documents"));
        Assert.False(IsForbidden("MudAdmin.AiWorker", "MudAdmin.Modules.AiKnowledge.Jobs"));
        Assert.True(IsForbidden("MudAdmin.AiWorker", "MudAdmin.Platform"));
        Assert.True(IsForbidden("MudAdmin.AiWorker", "MudAdmin.Modules.Workflow.Core"));
        // 模块 Api 程序集对两个执行端一律禁止
        Assert.True(IsForbidden("MudAdmin.JobWorker", "MudAdmin.Modules.Demo.Api"));
        Assert.True(IsForbidden("MudAdmin.AiWorker", "MudAdmin.Modules.AiKnowledge.Api"));
    }

    private static bool IsForbidden(string host, string assemblyName)
    {
        if (assemblyName.EndsWith(".Api", StringComparison.Ordinal))
        {
            return true;
        }

        var rule = Rules.FirstOrDefault(r => string.Equals(r.Host, host, StringComparison.Ordinal));
        return rule.Forbidden.Contains(assemblyName, StringComparer.Ordinal);
    }

    private static List<string> ProjectReferences(string csproj)
    {
        var document = XDocument.Load(csproj);
        return document.Descendants()
            .Where(element => string.Equals(element.Name.LocalName, "ProjectReference", StringComparison.Ordinal))
            .Select(element => element.Attribute("Include")?.Value ?? string.Empty)
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => Path.GetFileNameWithoutExtension(path)!)
            .ToList();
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
