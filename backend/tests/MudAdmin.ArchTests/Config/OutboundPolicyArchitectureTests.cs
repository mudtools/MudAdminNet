using System.Text.RegularExpressions;

namespace MudAdmin.ArchTests;

/// <summary>
/// 出站策略门禁（docs/需求说明-01-系统基础设施.md）：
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
        "/MudAdmin.Hosting/Configuration/OutboundPolicyOptionsValidator.cs"
    ];

    [Fact]
    public void 出站白名单成员只允许出现在声明与唯一判定点()
    {
        var offenders = new List<string>();
        var scanned = 0;

        foreach (var sourceDirectory in SourceDirectories().Where(Directory.Exists))
        {
            foreach (var file in ArchScan.Snapshots(sourceDirectory))
            {
                var normalized = file.Path.Replace('\\', '/');
                if (AllowedFiles.Any(allowed => normalized.EndsWith(allowed, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                scanned++;
                for (var index = 0; index < file.Lines.Length; index++)
                {
                    if (file.Lines[index].Contains(Member, StringComparison.Ordinal))
                    {
                        offenders.Add($"{Path.GetRelativePath(ArchScan.RepositoryRoot, file.Path).Replace('\\', '/')}:{index + 1} {file.Lines[index].Trim()}");
                    }
                }
            }
        }

        Assert.True(scanned > 300, $"扫描文件数异常（{scanned}），禁止「扫不到文件 = 通过」。");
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
        Assert.True(IsAllowedPath("/MudAdmin.Hosting/Configuration/OutboundPolicyOptionsValidator.cs"));

        // 整改前各自实现白名单的三个调用点：必须被判为违规
        Assert.False(IsAllowedPath("/MudAdmin.AI/Tools/AiRemoteFileParser.cs"));
        Assert.False(IsAllowedPath("/MudAdmin.Platform/Integration/RemoteOptions/HttpRemoteOptionSource.cs"));
        Assert.False(IsAllowedPath("/MudAdmin.Modules.Workflow.Core/Application/Integration/WorkflowConnectorExecutor.cs"));
    }

    /// <summary>
    /// 全仓出站只经唯一适配器：裸 <c>HttpClient</c> / <c>IHttpClientFactory</c> /
    /// <c>SocketsHttpHandler</c> / <c>AddHttpClient</c> 注册只允许出现在 <c>MudAdmin.Http.Outbound</c>；
    /// <c>PublicAddressGuard</c> 作为已验证 IP pinning 原语例外。防止统一收口旁路重生。
    /// </summary>
    private static readonly Regex OutboundConstruction = new(
        @"new\s+HttpClient\s*\(|AddHttpClient\s*\(|IHttpClientFactory|SocketsHttpHandler|HttpClientHandler|PrimaryHttpMessageHandler",
        RegexOptions.Compiled);

    /// <summary>允许构造出站管道的两处：统一适配器与公网 IP pinning 原语。</summary>
    private static bool IsOutboundConstructionAllowed(string normalizedPath)
        => normalizedPath.Contains("/MudAdmin.Http.Outbound/", StringComparison.Ordinal)
           || normalizedPath.EndsWith("/MudAdmin.SharedKernel/Security/PublicAddressGuard.cs", StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void 出站客户端构造只允许发生在统一适配器()
    {
        var offenders = new List<string>();
        var scanned = 0;

        foreach (var sourceDirectory in SourceDirectories().Where(Directory.Exists))
        {
            foreach (var file in ArchScan.Snapshots(sourceDirectory))
            {
                var normalized = file.Path.Replace('\\', '/');
                if (IsOutboundConstructionAllowed(normalized))
                {
                    continue;
                }

                scanned++;
                for (var index = 0; index < file.Lines.Length; index++)
                {
                    if (OutboundConstruction.IsMatch(file.Lines[index]))
                    {
                        offenders.Add($"{Path.GetRelativePath(ArchScan.RepositoryRoot, file.Path).Replace('\\', '/')}:{index + 1} {file.Lines[index].Trim()}");
                    }
                }
            }
        }

        Assert.True(scanned > 300, $"扫描文件数异常（{scanned}），禁止「扫不到文件 = 通过」。");
        Assert.True(offenders.Count == 0,
            "出站必须经唯一适配器 MudAdmin.Http.Outbound（注入 IOutboundHttpClient 按登记键取客户端），禁止裸 HttpClient / 工厂 / 处理器：" + Environment.NewLine
            + "  " + string.Join(Environment.NewLine + "  ", offenders));
    }

    /// <summary>金丝雀自证：判据必须在"裸构造"样本上命中，且豁免路径不被误判为违规</summary>
    [Fact]
    public void 裸构造判据应命中典型样本()
    {
        const string constructionPattern = @"new\s+HttpClient\s*\(|AddHttpClient\s*\(|IHttpClientFactory|SocketsHttpHandler|HttpClientHandler|PrimaryHttpMessageHandler";
        Assert.Matches(constructionPattern, "var client = new HttpClient();");
        Assert.Matches(constructionPattern, @"services.AddHttpClient(""legacy"");");
        Assert.Matches(constructionPattern, "private readonly IHttpClientFactory _factory;");

        // 统一适配器内部允许；pinning 原语允许
        Assert.True(IsOutboundConstructionAllowed("/MudAdmin.Http.Outbound/OutboundServiceCollectionExtensions.cs"));
        Assert.True(IsOutboundConstructionAllowed("/MudAdmin.SharedKernel/Security/PublicAddressGuard.cs"));

        // 业务侧同类构造必须被判为违规
        Assert.False(IsOutboundConstructionAllowed("/MudAdmin.AI/Tools/AiRemoteFileParser.cs"));
        Assert.False(IsOutboundConstructionAllowed("/MudAdmin.Modules.Workflow.Core/Application/Integration/WorkflowConnectorHttpSender.cs"));
    }
    private static bool IsAllowedPath(string normalizedPath)
        => AllowedFiles.Any(allowed => normalizedPath.EndsWith(allowed, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> SourceDirectories()
    {
        yield return Path.Combine(ArchScan.BackendRoot, "framework");
        yield return Path.Combine(ArchScan.BackendRoot, "modules");
        foreach (var host in ArchScan.ExecutionHosts)
        {
            yield return ArchScan.HostRoot(host);
        }
    }
}
