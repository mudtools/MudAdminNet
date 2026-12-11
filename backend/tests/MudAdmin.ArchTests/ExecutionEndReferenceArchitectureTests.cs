using System.Xml.Linq;

namespace MudAdmin.ArchTests;

/// <summary>
/// 执行端引用面门禁（docs/design/JobWorker执行端拆分方案 §7 D15 / §9.5.2）：
/// 执行端只允许引用本端会用到的能力，禁止把 Web 专属能力（Identity 认证、Platform 序列化/MQTT）
/// 或无关注入成本的重适配器（Persistence/Caching/组合根 Infrastructure）拖进执行进程；
/// 模块三拆后执行端只能引 Core/Jobs，不得引 Api 程序集。
/// </summary>
public sealed class ExecutionEndReferenceArchitectureTests
{
    /// <summary>宿主 → 禁止的直接项目引用程序集名（精确匹配）；所有宿主另禁 *.Api 模块程序集</summary>
    private static readonly (string Host, string[] Forbidden)[] Rules =
    [
        ("MudAdmin.JobWorker",
        [
            "MudAdmin.Identity",
            "MudAdmin.Documents",
            "MudAdmin.Ai",
            "MudAdmin.Infrastructure",
            "MudAdmin.Caching",
            "MudAdmin.Persistence",
            "MudAdmin.Platform"
        ]),
        ("MudAdmin.AiWorker",
        [
            "MudAdmin.Identity",
            "MudAdmin.Infrastructure",
            "MudAdmin.Caching",
            "MudAdmin.Persistence",
            "MudAdmin.Platform",
            "MudAdmin.Modules.Workflow.Core",
            "MudAdmin.Modules.Workflow.Jobs",
            "MudAdmin.Modules.DocumentLibrary.Core",
            "MudAdmin.Modules.DocumentLibrary.Jobs",
            "MudAdmin.Modules.Demo.Core",
            "MudAdmin.Modules.Demo.Jobs"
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

    /// <summary>金丝雀自证：判据必须命中典型违规并不误伤合法引用，否则门禁会静默失效</summary>
    [Fact]
    public void 引用面判据应命中典型样本()
    {
        Assert.True(IsForbidden("MudAdmin.JobWorker", "MudAdmin.Identity"));
        Assert.True(IsForbidden("MudAdmin.JobWorker", "MudAdmin.Documents"));
        Assert.True(IsForbidden("MudAdmin.JobWorker", "MudAdmin.Ai"));
        Assert.False(IsForbidden("MudAdmin.JobWorker", "MudAdmin.Application"));
        Assert.False(IsForbidden("MudAdmin.JobWorker", "MudAdmin.Platform.Scheduling"));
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
