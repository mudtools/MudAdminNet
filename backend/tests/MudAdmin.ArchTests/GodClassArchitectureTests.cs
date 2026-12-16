using System.Reflection;
using System.Text.RegularExpressions;
using MudAdmin.Install;

namespace MudAdmin.ArchTests;

/// <summary>
/// 上帝类重构结构门禁：只作用于安装切片（MudAdmin.Install），与后端总则的拆分形态、预算一致。
/// 每条规则附金丝雀用例，先证明判据能命中违规样本，再断言生产源码已达标。
/// </summary>
public sealed class GodClassArchitectureTests
{
    private const string InstallProjectDir = @"framework\MudAdmin.Install";

    /// <summary>G-GOD-3：旧上帝类 partial 文件名标记。</summary>
    [Fact]
    public void 安装模块不得保留旧上帝类实现文件()
    {
        var offenders = InstallSourceFiles()
            .Select(Path.GetFileName)
            .Where(IsOldGodClassFile)
            .ToList();
        Assert.True(offenders.Count == 0, "安装切片仍存在旧上帝类文件：\n  " + string.Join("\n  ", offenders));
    }

    [Fact]
    public void 旧上帝类标记命中金丝雀()
    {
        Assert.True(IsOldGodClassFile("InstallService.Probes.cs"));
        Assert.True(IsOldGodClassFile("InstallService.Seeding.cs"));
        Assert.True(IsOldGodClassFile("InstallService.VectorStore.cs"));
        Assert.True(IsOldGodClassFile("InstallService.Quartz.cs"));
        Assert.False(IsOldGodClassFile("InstallService.cs"));
        Assert.False(IsOldGodClassFile("InstallProbeModels.cs"));
    }

    /// <summary>G-GOD-2：服务定位仅允许出现在白名单文件；其他位置命中即红。</summary>
    [Fact]
    public void 服务定位调用点必须在白名单文件中()
    {
        var whiteList = new[] { "InstallRuntimeScope.cs", "DocumentRegionDescriberAdapter.cs", "InstallExtensions.cs" };
        var offenders = InstallSourceFiles()
            .Where(file => !whiteList.Contains(Path.GetFileName(file), StringComparer.Ordinal))
            .SelectMany(ServiceLocatorCallsInFile)
            .ToList();
        Assert.True(offenders.Count == 0, "服务定位只能出现在白名单文件：\n  " + string.Join("\n  ", offenders));
    }

    [Fact]
    public void 服务定位违规命中金丝雀()
    {
        var hits = ServiceLocatorCalls("var connection = services.GetRequiredService<IFreeSql>();");
        Assert.Equal(1, hits.Count());

        Assert.Single(ServiceLocatorCalls("var probe = provider.GetService(typeof(IDatabaseProbe));"));
        Assert.Single(ServiceLocatorCalls("private readonly IServiceProvider _services;"));
        // 普通服务引用不是服务定位
        Assert.Empty(ServiceLocatorCalls("services.AddSingleton<IInstallStateReader, InstallStateStore>();"));
    }

    /// <summary>G-GOD-5：被 DI 注册的安装编排类型不得持有实例可变字段。</summary>
    [Fact]
    public void 安装编排类不得保存请求级或执行级可变状态()
    {
        var offenders = InstallDiRegisteredTypes()
            .SelectMany(type => RuntimeMutableFields(
                type,
                InstallSourceFiles().Where(file => BelongsToType(file, type.Name)).ToArray()))
            .ToList();
        Assert.True(offenders.Count == 0, "安装编排类出现运行态可变字段：\n  " + string.Join("\n  ", offenders));
    }

    [Fact]
    public void 运行态可变字段命中金丝雀()
    {
        const string source = """
            private IFreeSql? _database;
            private InstallState? _currentState;
            private int _retryCount;
            private string? _lastToken;
            private static readonly ILogger Log = null!;
            private const string Prefix = "install";
            """;

        var fields = MutableInstanceFields(source);
        Assert.Equal(4, fields.Count());
        Assert.All(fields, field => Assert.DoesNotContain("static", field, StringComparison.Ordinal));
    }

    /// <summary>
    /// G-GOD-1：构造依赖数量上限（门面 6 / 协调器与阶段 8），且无默认值、无可空引用参数。
    /// 依赖预算只统计业务协作者：ILogger/IOptions/IConfiguration/TimeProvider 属框架基础设施，不计入。
    /// </summary>
    [Fact]
    public void 安装模块构造依赖符合预算且均为必选()
    {
        var offenders = InstallDiRegisteredTypes()
            .SelectMany(type => ConstructorDependencyOffenses(type, type.Name == nameof(InstallService) ? 6 : 8))
            .ToList();
        Assert.True(offenders.Count == 0, "安装模块构造约束违规：\n  " + string.Join("\n  ", offenders));
    }

    [Fact]
    public void 构造依赖违规命中金丝雀()
    {
        var offenses = ConstructorDependencyOffenses(typeof(GodClassCanary), 8);
        Assert.Equal(2, offenses.Count());
        Assert.True(offenses.Any(item => item.Contains("默认值", StringComparison.Ordinal)));
        Assert.True(offenses.Any(item => item.Contains("可空引用", StringComparison.Ordinal)));

        // 超限判定不能被基础设施豁免掩盖：7 个业务协作者必须被抓住
        Assert.True(ConstructorDependencyOffenses(typeof(GodClassOverLimitCanary), 6)
            .Any(item => item.Contains("依赖 7 > 6", StringComparison.Ordinal)));
    }

    /// <summary>G-GOD-4：按类别检查单类型有效代码行预算（合并同名 partial）。</summary>
    [Theory]
    [InlineData("InstallService", 200)]
    [InlineData("InstallAccessGate", 450)]
    [InlineData("InstallStatusService", 350)]
    [InlineData("InstallSpecNormalizer", 350)]
    [InlineData("InstallProbeService", 350)]
    [InlineData("InstallRunner", 350)]
    [InlineData("InstallJournal", 350)]
    [InlineData("InstallDatabaseProvisioner", 450)]
    [InlineData("InstallDataSeeder", 450)]
    [InlineData("InstallConfigPublisher", 450)]
    [InlineData("InstallVerifier", 450)]
    [InlineData("PgVectorProbe", 450)]
    [InlineData("QdrantProbe", 450)]
    [InlineData("RedisProbe", 450)]
    [InlineData("InstallStepCatalog", 350)]
    [InlineData("ValidateConfigStep", 450)]
    [InlineData("CreateDatabaseStep", 450)]
    [InlineData("ValidateVectorStoreStep", 450)]
    [InlineData("SynchronizeSchemaStep", 450)]
    [InlineData("SeedBaseDataStep", 450)]
    [InlineData("SeedAdminStep", 450)]
    [InlineData("PublishConfigStep", 450)]
    [InlineData("VerifyInstallStep", 450)]
    [InlineData("InstallConnectionString", 300)]
    [InlineData("InstallProbeSql", 300)]
    [InlineData("InstallStateEvaluator", 300)]
    [InlineData("InstallProbeErrorDescriber", 300)]
    [InlineData("InstallProbeModels", 600)]
    [InlineData("InstallModels", 600)]
    public void 单类型有效代码行不超过预算(string simpleName, int limit)
    {
        var lines = EffectiveCodeLines(simpleName);
        Assert.True(lines <= limit, $"类型 {simpleName} 有效代码行 {lines} 超过预算 {limit}");
    }

    internal static bool IsOldGodClassFile(string fileName)
        => fileName is "InstallService.Probes.cs" or "InstallService.Seeding.cs"
               or "InstallService.VectorStore.cs" or "InstallService.Quartz.cs";

    /// <summary>安装模块源码文件绝对路径（排除 obj/bin）。</summary>
    internal static IReadOnlyList<string> InstallSourceFiles()
    {
        var dir = Path.Combine(FindRepositoryRoot(), InstallProjectDir);
        Assert.True(Directory.Exists(dir), $"未找到安装模块目录：{dir}");
        return Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();
    }

    private static IEnumerable<string> ServiceLocatorCalls(string source)
    {
        var lines = source.Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            if (line.Contains("GetRequiredService", StringComparison.Ordinal) ||
                line.Contains("GetService<", StringComparison.Ordinal) ||
                line.Contains(".GetService(", StringComparison.Ordinal) ||
                line.Contains("IServiceProvider", StringComparison.Ordinal))
            {
                yield return $"{index + 1}: {line.Trim()}";
            }
        }
    }

    private static IEnumerable<string> ServiceLocatorCallsInFile(string filePath)
    {
        foreach (var hit in ServiceLocatorCalls(File.ReadAllText(filePath)))
        {
            yield return $"{Path.GetFileName(filePath)}:{hit}";
        }
    }

    /// <summary>实例可变字段：非 static/const 的字段声明（常量与静态缓存不计）。</summary>
    private static IEnumerable<string> MutableInstanceFields(string source)
        => source.Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .Where(line => FieldDeclarationPattern.IsMatch(line))
            .Select(line => line.Trim());

    private static readonly System.Text.RegularExpressions.Regex FieldDeclarationPattern = new(
        "^\\s*(?:private|internal|protected)\\s+(?!static\\b|const\\b|readonly\\b)[A-Za-z_][A-Za-z0-9_<>,\\.\\?\\[\\] ]*\\s+[A-Za-z_][A-Za-z0-9_]*;",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    private static IEnumerable<string> RuntimeMutableFields(Type type, string[] files)
        => files.Select(file => File.ReadAllText(file)).SelectMany(text => MutableInstanceFields(text))
            .Select(field => $"{type.Name}.{field}");

    private static bool BelongsToType(string file, string typeName)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        return name.Equals(typeName, StringComparison.Ordinal) || name.StartsWith(typeName + ".", StringComparison.Ordinal);
    }

    /// <summary>解析程序集内安装类型的构造签名，返回违规描述。</summary>
    private static IEnumerable<string> ConstructorDependencyOffenses(Type type, int maxDependencies)
    {
        var ctor = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance)
            .OrderByDescending(item => item.GetParameters().Length)
            .FirstOrDefault();
        if (ctor is null)
        {
            return [$"{type.Name}: 缺少公共构造函数"];
        }

        var parameters = ctor.GetParameters();
        var counted = parameters.Where(IsCountedDependency).ToArray();
        var result = new List<string>();
        if (counted.Length > maxDependencies)
        {
            result.Add($"{type.Name}: 依赖 {counted.Length} > {maxDependencies}");
        }

        var nullability = new NullabilityInfoContext();
        foreach (var parameter in parameters)
        {
            if (parameter.HasDefaultValue)
            {
                result.Add($"{type.Name}.{parameter.Name}: 存在默认值");
            }

            if (nullability.Create(parameter).ReadState == NullabilityState.Nullable)
            {
                result.Add($"{type.Name}.{parameter.Name}: 可空引用依赖");
            }
        }

        return result;
    }

    /// <summary>框架基础设施参数不计入依赖预算（日志/选项/配置/时钟由宿主统一提供）。</summary>
    private static bool IsCountedDependency(ParameterInfo parameter)
    {
        var name = parameter.ParameterType.FullName ?? string.Empty;
        return !name.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal)
               && !name.Equals("System.Threading.TimeProvider", StringComparison.Ordinal);
    }

    /// <summary>DI 注册类型：从安装扩展源码提取注册的类型名并反射到实现程序集。</summary>
    private static IReadOnlyList<Type> InstallDiRegisteredTypes()
    {
        var file = Path.Combine(FindRepositoryRoot(), InstallProjectDir, "InstallExtensions.cs");
        var text = File.ReadAllText(file);
        var assembly = typeof(InstallService).Assembly;
        var types = new List<Type>();

        foreach (Match match in RegistrationCallPattern.Matches(text))
        {
            // 多参重载取最后一个类型参数（实现类型），单参重载即服务/实现同体
            var arguments = match.Groups["args"].Value.Split(',');
            var raw = arguments[^1].Trim();
            if (raw.StartsWith("typeof(", StringComparison.Ordinal))
            {
                raw = raw["typeof(".Length..^1];
            }

            var resolved = assembly.GetTypes()
                .FirstOrDefault(candidate => candidate.FullName == raw || candidate.Name == raw);
            if (resolved is null || resolved.IsInterface || resolved.IsAbstract)
            {
                continue;
            }

            types.Add(resolved);
        }

        Assert.NotEmpty(types);
        return types;
    }

    /// <summary>匹配 services.AddSingleton&lt;T&gt;() / TryAddSingleton&lt;TService, TImpl&gt;() / AddHostedService&lt;T&gt;() 形态。</summary>
    private static readonly System.Text.RegularExpressions.Regex RegistrationCallPattern = new(
        "(?:Try)?Add(?:Singleton|Scoped|HostedService)<(?<args>[A-Za-z_][A-Za-z0-9_\\.]+([ ]*,[ ]*[A-Za-z_][A-Za-z0-9_\\.]+)*)>",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    private static int EffectiveCodeLines(string simpleName)
    {
        var files = InstallSourceFiles().Where(file => BelongsToType(file, simpleName)).ToList();
        Assert.True(files.Count > 0, $"未找到类型源码：{simpleName}");

        var total = 0;
        foreach (var file in files)
        {
            total += File.ReadAllText(file).Split('\n')
                .Select(line => line.TrimEnd('\r'))
                .Count(line => line.Length > 0 && !line.TrimStart().StartsWith("//", StringComparison.Ordinal));
        }

        return total;
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "MudAdmin.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException($"未能从 {AppContext.BaseDirectory} 向上定位后端根（MudAdmin.slnx）");
    }
}

/// <summary>依赖超限判定的自证样本（不参与 DI，不进入生产程序集）。</summary>
file sealed class GodClassOverLimitCanary(
    InstallStateStore first,
    InstallStateStore second,
    InstallStateStore third,
    InstallStateStore fourth,
    InstallStateStore fifth,
    InstallStateStore sixth,
    InstallStateStore seventh)
{
}

/// <summary>规则自证用合成类型（不参与 DI，不进入生产程序集）。</summary>
file sealed class GodClassCanary
{
    public GodClassCanary(
        InstallStateStore store,
        Microsoft.Extensions.Options.IOptions<InstallOptions> options,
        Microsoft.Extensions.Configuration.IConfiguration configuration,
        Microsoft.Extensions.Logging.ILogger<GodClassCanary> logger,
        TimeProvider timeProvider,
        InstallStateStore secondStore,
        Microsoft.Extensions.Logging.ILoggerFactory loggerFactory,
        IServiceProvider? locator = null)
    {
        _ = store;
        _ = options;
        _ = configuration;
        _ = logger;
        _ = timeProvider;
        _ = secondStore;
        _ = loggerFactory;
        _ = locator;
    }
}
