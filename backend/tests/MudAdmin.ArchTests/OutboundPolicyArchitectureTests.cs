namespace MudAdmin.ArchTests;

/// <summary>
/// 出站策略门禁（docs/需求说明-01-系统基础设施.md FR-2.5，方案 G-9）：
/// 主机白名单只允许在 <c>OutboundPolicyOptions</c>（声明）、<c>OutboundPolicyGuard</c>（唯一判定）、
/// <c>OutboundPolicyOptionsValidator</c>（启动校验）三处被触碰。
/// <para>
/// 背景：整改前 <c>WorkflowConnectorExecutor</c> / <c>HttpRemoteOptionSource</c> / <c>AiRemoteFileParser</c>
/// 各写一份白名单匹配与公网校验，改一处漏两处；本门禁防止"又长出一份自己的白名单"。
/// </para>
/// </summary>
public sealed class OutboundPolicyArchitectureTests
{
    private const string Member = "AllowedHosts";

    /// <summary>允许出现该成员的三个文件（声明 / 判定 / 启动校验）</summary>
    private static readonly string[] AllowedFiles =
    [
        "/MudAdmin.SharedKernel/Options/OutboundPolicyOptions.cs",
        "/MudAdmin.SharedKernel/Security/OutboundPolicyGuard.cs",
        "/MudAdmin.Infrastructure.Hosting/Configuration/OutboundPolicyOptionsValidator.cs"
    ];

    [Fact]
    public void 出站白名单成员只允许出现在声明与唯一判定点()
    {
        var root = FindRepositoryRoot();
        var offenders = new List<string>();

        foreach (var sourceDirectory in SourceDirectories(root).Where(Directory.Exists))
        {
            foreach (var file in Directory.EnumerateFiles(sourceDirectory, "*.cs", SearchOption.AllDirectories))
            {
                var normalized = file.Replace('\\', '/');
                if (normalized.Contains("/obj/", StringComparison.Ordinal)
                    || normalized.Contains("/bin/", StringComparison.Ordinal)
                    || AllowedFiles.Any(allowed => normalized.EndsWith(allowed, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                var lines = File.ReadAllLines(file);
                for (var index = 0; index < lines.Length; index++)
                {
                    if (lines[index].Contains(Member, StringComparison.Ordinal))
                    {
                        offenders.Add($"{Path.GetRelativePath(root, file).Replace('\\', '/')}:{index + 1} {lines[index].Trim()}");
                    }
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "出站白名单必须经 OutboundPolicyGuard 判定，禁止在业务代码里自建白名单读取：\n  " +
            string.Join("\n  ", offenders));
    }

    /// <summary>金丝雀自证：判据必须在"自建白名单"样本上命中</summary>
    [Fact]
    public void 白名单判据应命中典型样本()
    {
        const string sample = "var allowed = options.CurrentValue.AllowedHosts.Any(host => host == uri.Host);";
        Assert.Contains(Member, sample, StringComparison.Ordinal);

        // 允许的三处：声明 / 唯一判定 / 启动校验
        Assert.True(IsAllowedPath("/MudAdmin.SharedKernel/Options/OutboundPolicyOptions.cs"));
        Assert.True(IsAllowedPath("/MudAdmin.SharedKernel/Security/OutboundPolicyGuard.cs"));
        Assert.True(IsAllowedPath("/MudAdmin.Infrastructure.Hosting/Configuration/OutboundPolicyOptionsValidator.cs"));

        // 整改前各自实现白名单的三个调用点：必须被判为违规
        Assert.False(IsAllowedPath("/MudAdmin.Ai/Tools/AiRemoteFileParser.cs"));
        Assert.False(IsAllowedPath("/MudAdmin.Platform/Integration/RemoteOptions/HttpRemoteOptionSource.cs"));
        Assert.False(IsAllowedPath("/MudAdmin.Modules.Workflow.Core/Application/Integration/WorkflowConnectorExecutor.cs"));
    }

    private static bool IsAllowedPath(string normalizedPath)
        => AllowedFiles.Any(allowed => normalizedPath.EndsWith(allowed, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> SourceDirectories(string root)
    {
        yield return Path.Combine(root, "backend", "framework");
        yield return Path.Combine(root, "backend", "modules");
        yield return Path.Combine(root, "backend", "hosts", "MudAdmin.Api");
        yield return Path.Combine(root, "backend", "hosts", "MudAdmin.JobWorker");
        yield return Path.Combine(root, "backend", "hosts", "MudAdmin.AiWorker");
        yield return Path.Combine(root, "backend", "hosts", "MudAdmin.Worker");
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
