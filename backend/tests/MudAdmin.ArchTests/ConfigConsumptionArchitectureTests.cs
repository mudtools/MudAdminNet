using System.Text.Json;
using System.Text.RegularExpressions;

namespace MudAdmin.ArchTests;

/// <summary>
/// 配置消费门禁（docs/需求说明-01-系统基础设施.md FR-2）：
/// 1) 业务代码禁止裸读配置（<c>configuration["Section:Key"]</c> 与 <c>configuration.GetValue&lt;T&gt;("Section:Key")</c>），
///    必须走 IOptions 绑定或 <c>GetSection(...).Get&lt;T&gt;</c>；扫描范围 = framework + modules + 四个宿主
///    （Api / JobWorker / AiWorker / Worker —— 合并执行端曾因不在扫描范围内而漂移）；
///    白名单只保留启动期守卫、安装探测与配置基础设施这四处"必须看原始字符串"的位置。
/// 2) 跨宿主公共节必须只存在于 <c>backend/appsettings.Shared.json</c>，禁止在宿主 appsettings.json 里再抄一份。
/// 3) 任务清单只允许存在于共享文件（G-6）；共享环境覆盖的键不得出现在宿主基线（G-7）。
/// </summary>
public sealed class ConfigConsumptionArchitectureTests
{
    /// <summary>允许裸读配置原文的文件（启动期守卫/自检/安装探测/配置基础设施，其语义就是"看部署实际写了什么"）</summary>
    private static readonly string[] RawReadWhitelist =
    [
        // 启动自检上下文：全仓唯一允许直接读原始配置字符串的位置（规则类一律经它访问）
        "/Configuration/Consistency/ConfigCheckContext.cs",
        "/Configuration/ConfigFileExtensions.cs",
        // 安装探测必须比对部署文件里的现值（连接串/向量提供方）才能判定是否需要重启提示
        "/MudAdmin.Install/Probing/InstallSpecNormalizer.cs",
        // 安装期把开发/部署密钥写进 sys_config 快照，必须读原始值
        "/MudAdmin.Install/Execution/InstallConfigPublisher.cs"
    ];

    /// <summary>整节仅允许出现在 backend/appsettings.Shared.json（宿主重复整段即为漂移）</summary>
    private static readonly string[] SharedOnlySections =
    [
        "Outbox", "Display", "Retention", "Outbound", "SchedulingSlices", "Oss"
    ];

    /// <summary>
    /// 共享节下的整块嵌套子节：宿主不得再声明（两宿主结构完全相同的块上移共享文件）。
    /// 例：<c>Scheduling:Broadcast</c> 的连接参数在 Api / 执行端完全一致。
    /// </summary>
    private static readonly Dictionary<string, string[]> NestedSharedOnlySections = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Scheduling"] = ["Broadcast"]
    };

    /// <summary>共享节下设"宿主差异键"：宿主只允许声明这些子键，其余必须留在共享文件</summary>
    private static readonly Dictionary<string, string[]> HostSpecificKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Observability"] = ["ServiceName"],
        ["Mqtt"] = ["ClientId", "Subscriptions"],
        // 调度接线项（实例名/调度器名/表前缀/管理端模式/心跳角色）必须由宿主声明，其余（注册表/AdoStore/广播）在共享文件
        ["Scheduling"] = ["InstanceId", "SchedulerName", "TablePrefix", "ManageOnly", "InstanceRole"]
    };

    /// <summary>
    /// 匹配配置裸读（<c>configuration["Section:Key"]</c> 与 <c>configuration.GetValue[&lt;T&gt;]("Section:Key", …)</c>）：
    /// 历史上只覆盖索引器形态，导致 <c>GetValue</c> 成为治理逃逸口（B-09）。
    /// </summary>
    private static readonly Regex RawReadPattern = new(
        "\\b_?[Cc]onfiguration(\\[[\"']|\\.GetValue(<[^>]+>)?\\(\\s*[\"'])[A-Za-z][A-Za-z0-9]*:[A-Za-z]",
        RegexOptions.Compiled);

    /// <summary>金丝雀自证：判据本身必须在样本上命中，否则门禁会静默失效</summary>
    [Fact]
    public void 裸读判据应命中典型样本()
    {
        Assert.Matches(RawReadPattern, "var key = configuration[\"Jwt:IssuerSigningKey\"];");
        Assert.Matches(RawReadPattern, "if (_configuration[\"Redis:Configuration\"] is null)");
        Assert.Matches(RawReadPattern, "builder.Configuration[\"Message:Enabled\"]");
        Assert.Matches(RawReadPattern, "var rows = configuration.GetValue(\"Workflow:FormData:ExportMaxRows\", 10000);");
        Assert.Matches(RawReadPattern, "var key = configuration.GetValue<string>(\"Jwt:IssuerSigningKey\");");
        // 允许的形态：Getting typed options / GetSection 绑定不参与判定
        Assert.DoesNotMatch(RawReadPattern, "services.Configure<JwtOptions>(configuration.GetSection(\"Jwt\"));");
        Assert.DoesNotMatch(RawReadPattern, "var value = configuration.GetSection(\"Oss\").Get<OssOptions>();");
    }

    [Fact]
    public void 业务代码不得裸读配置节()
    {
        var root = FindRepositoryRoot();
        // 业务代码 = 核心层 + 扩展模块 + 宿主装配；hosts/ 覆盖全部四个宿主（AppHost 是 Aspire 编排，不属于配置治理范围）
        string[] sourceDirectories =
        [
            Path.Combine(root, "backend", "framework"),
            Path.Combine(root, "backend", "modules"),
            Path.Combine(root, "backend", "hosts", "MudAdmin.Api"),
            Path.Combine(root, "backend", "hosts", "MudAdmin.JobWorker"),
            Path.Combine(root, "backend", "hosts", "MudAdmin.AiWorker"),
            Path.Combine(root, "backend", "hosts", "MudAdmin.Worker")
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
            "禁止 configuration[\"Section:Key\"] / configuration.GetValue(\"Section:Key\") 裸读；" +
            "确有启动期守卫需要时加入白名单：\n  " +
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

        var duplicated = new List<string>();
        foreach (var host in HostBaselineFiles(root).Where(File.Exists))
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

    /// <summary>G-6：任务清单唯一来源是共享文件的 SchedulingSlices，宿主文件出现 Jobs 数组即为回潮。</summary>
    [Fact]
    public void 宿主文件不得声明任务清单()
    {
        var root = FindRepositoryRoot();
        var offenders = new List<string>();

        foreach (var host in HostBaselineFiles(root).Where(File.Exists))
        {
            var hostName = Path.GetFileName(Path.GetDirectoryName(host));
            foreach (var section in new[] { "Scheduling", "SchedulingAi" })
            {
                if (ReadSectionKeys(host, section).Contains("Jobs", StringComparer.OrdinalIgnoreCase))
                {
                    offenders.Add($"{hostName}/appsettings.json → {section}:Jobs（任务清单只允许在 appsettings.Shared.json 的 SchedulingSlices 声明）");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "宿主文件不得声明任务清单（三份副本必然漂移）：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>
    /// G-7：共享环境覆盖（<c>appsettings.Shared.{Env}.json</c>）在配置链中低于宿主基线，
    /// 若同一键在宿主基线里出现，共享覆盖会被静默压掉（开发密钥失效且无人察觉）。
    /// </summary>
    [Fact]
    public void 共享环境覆盖的键不得出现在宿主基线()
    {
        var root = FindRepositoryRoot();
        var sharedEnvironmentFiles = Directory
            .EnumerateFiles(Path.Combine(root, "backend"), "appsettings.Shared.*.json", SearchOption.TopDirectoryOnly)
            .ToList();
        Assert.NotEmpty(sharedEnvironmentFiles);

        var offenders = new List<string>();
        foreach (var sharedEnvironment in sharedEnvironmentFiles)
        {
            var overridden = Flatten(sharedEnvironment, string.Empty).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var environmentName = Path.GetFileName(sharedEnvironment);
            foreach (var host in HostBaselineFiles(root).Where(File.Exists))
            {
                var hostName = Path.GetFileName(Path.GetDirectoryName(host));
                foreach (var key in Flatten(host, string.Empty))
                {
                    if (overridden.Contains(key))
                    {
                        offenders.Add($"{hostName}/appsettings.json → {key}（与 {environmentName} 冲突，共享覆盖会被压掉）");
                    }
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "共享环境覆盖的键不得出现在宿主基线（否则开发配置静默失效）：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>金丝雀自证：G-7 判据必须在样本上命中</summary>
    [Fact]
    public void 共享覆盖冲突判据应命中典型样本()
    {
        var sharedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Oss:RootPath", "Scheduling:UseAdoStore" };
        var hostKeys = new[] { "Oss:RootPath", "Scheduling:InstanceId" };

        Assert.Equal(["Oss:RootPath"], hostKeys.Where(sharedKeys.Contains));
    }

    private static IEnumerable<string> HostBaselineFiles(string root)
    {
        yield return Path.Combine(root, "backend", "hosts", "MudAdmin.Api", "appsettings.json");
        yield return Path.Combine(root, "backend", "hosts", "MudAdmin.JobWorker", "appsettings.json");
        yield return Path.Combine(root, "backend", "hosts", "MudAdmin.AiWorker", "appsettings.json");
        yield return Path.Combine(root, "backend", "hosts", "MudAdmin.Worker", "appsettings.json");
    }

    /// <summary>读取 JSON 文件顶层键（允许注释与尾随逗号：配置文件刻意使用 JSONC 风格注释）</summary>
    private static HashSet<string> ReadJsonKeys(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path), JsonOptions);
        return document.RootElement.EnumerateObject()
            .Select(property => property.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>读取指定节的直接子键（节不存在或非对象返回空集合）</summary>
    private static HashSet<string> ReadSectionKeys(string path, string section)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path), JsonOptions);
        var target = document.RootElement.EnumerateObject()
            .FirstOrDefault(property => string.Equals(property.Name, section, StringComparison.OrdinalIgnoreCase));
        if (target.Value.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        return target.Value.EnumerateObject().Select(property => property.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>扁平化叶子键（数组视为叶子，与 config.manifest.json 的登记粒度一致）</summary>
    private static IEnumerable<string> Flatten(string path, string prefix)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path), JsonOptions);
        foreach (var key in FlattenElement(document.RootElement, prefix))
        {
            yield return key;
        }
    }

    private static IEnumerable<string> FlattenElement(JsonElement element, string prefix)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    var key = string.IsNullOrEmpty(prefix) ? property.Name : $"{prefix}:{property.Name}";
                    foreach (var leaf in FlattenElement(property.Value, key))
                    {
                        yield return leaf;
                    }
                }

                break;
            case JsonValueKind.Array:
                yield return prefix;
                break;
            default:
                yield return prefix;
                break;
        }
    }

    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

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
