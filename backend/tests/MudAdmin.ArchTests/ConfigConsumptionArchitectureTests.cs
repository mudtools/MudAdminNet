using System.Text.Json;
using System.Text.RegularExpressions;

namespace MudAdmin.ArchTests;

/// <summary>
/// 配置消费门禁（docs/需求说明-01-系统基础设施.md）：
/// 1) 业务代码禁止用字符串索引器裸读配置节（<c>configuration["Section:Key"]</c>），必须走 IOptions 绑定
///    或 <c>GetSection(...).Get&lt;T&gt;()</c>；扫描范围 = framework + modules + 两个宿主（模块代码同样是业务代码）；
///    白名单只保留启动期守卫与安装探测这三处"必须看原始字符串"的位置。
/// 2) 跨宿主公共节必须只存在于 <c>backend/appsettings.Shared.json</c>，禁止在宿主 appsettings.json 里再抄一份。
/// </summary>
public sealed class ConfigConsumptionArchitectureTests
{
    /// <summary>允许裸读配置原文的文件（启动期守卫/自检/安装探测，其语义就是"看部署实际写了什么"）</summary>
    private static readonly string[] RawReadWhitelist =
    [
        "/Configuration/ConfigConsistencyValidator.cs",
        "/MudAdmin.Install/InstallService.Probes.cs",
        // 向量存储为启动期快照：必须比对部署文件里的现值才能判定是否需要重启提示
        "/MudAdmin.Install/InstallService.VectorStore.cs"
    ];

    /// <summary>整节仅允许出现在 backend/appsettings.Shared.json（宿主重复整段即为漂移）</summary>
    private static readonly string[] SharedOnlySections = ["Outbox", "Display"];

    /// <summary>
    /// 共享节下的整块嵌套子节：宿主不得再声明（两宿主结构完全相同的块上移共享文件）。
    /// 例：<c>Scheduling:Broadcast</c> 的 9 个 RabbitMQ 参数在 Api / JobWorker 完全一致。
    /// </summary>
    private static readonly Dictionary<string, string[]> NestedSharedOnlySections = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Scheduling"] = ["Broadcast"]
    };

    /// <summary>共享节下设"宿主差异键"：宿主只允许声明这些子键，其余必须留在共享文件</summary>
    private static readonly Dictionary<string, string[]> HostSpecificKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Observability"] = ["ServiceName"],
        ["Mqtt"] = ["ClientId", "Subscriptions"]
    };

    /// <summary>匹配 configuration["Section:Key"] 形式的裸读（含 _configuration / builder.Configuration）</summary>
    private static readonly Regex RawReadPattern = new(
        "\\b_?[Cc]onfiguration\\[\"[A-Za-z][A-Za-z0-9]*:[A-Za-z]",
        RegexOptions.Compiled);

    /// <summary>金丝雀自证：判据本身必须在样本上命中，否则门禁会静默失效</summary>
    [Fact]
    public void 裸读判据应命中典型样本()
    {
        Assert.Matches(RawReadPattern, "var key = configuration[\"Jwt:IssuerSigningKey\"];");
        Assert.Matches(RawReadPattern, "if (_configuration[\"Redis:Configuration\"] is null)");
        Assert.Matches(RawReadPattern, "builder.Configuration[\"Message:Enabled\"]");
        // 允许的形态：Getting typed options / GetSection 绑定不参与判定
        Assert.DoesNotMatch(RawReadPattern, "services.Configure<JwtOptions>(configuration.GetSection(\"Jwt\"));");
        Assert.DoesNotMatch(RawReadPattern, "var value = configuration.GetValue<int>(\"Oss:MaxFileSize\");");
    }

    [Fact]
    public void 业务代码不得裸读配置节()
    {
        var root = FindRepositoryRoot();
        // 业务代码 = 核心层 + 扩展模块 + 宿主装配；hosts/ 扫 Api 与两个执行端 JobWorker/AiWorker（AppHost 是 Aspire 编排，不属于配置治理范围）
        string[] sourceDirectories =
        [
            Path.Combine(root, "backend", "framework"),
            Path.Combine(root, "backend", "modules"),
            Path.Combine(root, "backend", "hosts", "MudAdmin.Api"),
            Path.Combine(root, "backend", "hosts", "MudAdmin.JobWorker"),
            Path.Combine(root, "backend", "hosts", "MudAdmin.AiWorker")
        ];
        var offenders = new List<string>();

        foreach (var sourceDirectory in sourceDirectories.Where(Directory.Exists))
        {
            foreach (var file in Directory.EnumerateFiles(sourceDirectory, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                {
                    continue;
                }

                var normalized = file.Replace('\\', '/');
                if (RawReadWhitelist.Any(allowed => normalized.EndsWith(allowed, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                var lines = File.ReadAllLines(file);
                for (var index = 0; index < lines.Length; index++)
                {
                    if (RawReadPattern.IsMatch(lines[index]))
                    {
                        offenders.Add($"{Path.GetRelativePath(root, file).Replace('\\', '/')}:{index + 1} {lines[index].Trim()}");
                    }
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "配置节必须经 IOptions 绑定读取（GetSection(...).Get<T>() 或注入 IOptions<T>），" +
            "禁止 configuration[\"Section:Key\"] 裸读；确有启动期守卫需要时加入白名单：\n  " +
            string.Join("\n  ", offenders));
    }

    [Fact]
    public void 跨宿主公共配置只允许存在于共享文件()
    {
        var root = FindRepositoryRoot();
        var sharedPath = Path.Combine(root, "backend", "appsettings.Shared.json");
        Assert.True(File.Exists(sharedPath), $"缺少跨宿主公共配置文件：{sharedPath}");

        var shared = ReadJsonKeys(sharedPath);
        foreach (var section in SharedOnlySections)
        {
            Assert.Contains(section, shared);
        }

        string[] hosts =
        [
            Path.Combine(root, "backend", "hosts", "MudAdmin.Api", "appsettings.json"),
            Path.Combine(root, "backend", "hosts", "MudAdmin.JobWorker", "appsettings.json"),
            Path.Combine(root, "backend", "hosts", "MudAdmin.AiWorker", "appsettings.json")
        ];

        var duplicated = new List<string>();
        foreach (var host in hosts.Where(File.Exists))
        {
            var hostName = Path.GetFileName(Path.GetDirectoryName(host));
            foreach (var section in ReadJsonKeys(host))
            {
                if (SharedOnlySections.Contains(section, StringComparer.OrdinalIgnoreCase))
                {
                    duplicated.Add($"{hostName}/appsettings.json → {section}（整节应上移到共享文件）");
                    continue;
                }

                var sectionKeys = ReadSectionKeys(host, section);
                if (NestedSharedOnlySections.TryGetValue(section, out var nestedSections))
                {
                    foreach (var nested in sectionKeys.Where(key =>
                                 nestedSections.Contains(key, StringComparer.OrdinalIgnoreCase)))
                    {
                        duplicated.Add($"{hostName}/appsettings.json → {section}:{nested}（整块应上移到共享文件）");
                    }
                }

                if (!HostSpecificKeys.TryGetValue(section, out var allowed))
                {
                    continue;
                }

                foreach (var key in sectionKeys.Where(key => !allowed.Contains(key, StringComparer.OrdinalIgnoreCase)))
                {
                    duplicated.Add($"{hostName}/appsettings.json → {section}:{key}（非宿主差异键，应上移到共享文件）");
                }
            }
        }

        Assert.True(duplicated.Count == 0,
            "以下配置应只在 backend/appsettings.Shared.json 声明一次（宿主只保留差异键）：\n  " +
            string.Join("\n  ", duplicated));
    }

    /// <summary>读取 JSON 文件顶层键（允许注释与尾随逗号：配置文件刻意使用 JSONC 风格注释）</summary>
    private static HashSet<string> ReadJsonKeys(string path)
    {
        var options = new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        using var document = JsonDocument.Parse(File.ReadAllText(path), options);
        return document.RootElement.EnumerateObject()
            .Select(property => property.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>读取指定节的直接子键（节不存在或非对象返回空集合）</summary>
    private static HashSet<string> ReadSectionKeys(string path, string section)
    {
        var options = new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        using var document = JsonDocument.Parse(File.ReadAllText(path), options);
        var target = document.RootElement.EnumerateObject()
            .FirstOrDefault(property => string.Equals(property.Name, section, StringComparison.OrdinalIgnoreCase));
        if (target.Value.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        return target.Value.EnumerateObject().Select(property => property.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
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
