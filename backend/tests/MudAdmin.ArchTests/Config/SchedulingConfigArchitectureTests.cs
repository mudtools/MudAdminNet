using System.Runtime.CompilerServices;
using System.Reflection;
using System.Text.Json;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Filters;
using MudAdmin.Application.AI;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Platform.Scheduling.Execution;

using Quartz;

using MudAdmin.Modules.AiKnowledge;
using MudAdmin.Modules.AiKnowledge.Jobs;
using MudAdmin.Modules.Demo;
using MudAdmin.Modules.Demo.Jobs;
using MudAdmin.Modules.DocumentLibrary;
using MudAdmin.Modules.DocumentLibrary.Jobs;
using MudAdmin.Modules.Workflow;
using MudAdmin.Modules.Workflow.Jobs;
using MudAdmin.AI.Automation;
using MudAdmin.SharedKernel.Attributes;

using MudAdmin.AI.Tools.Sources;
namespace MudAdmin.ArchTests;

/// <summary>
/// 调度注册配置门禁（docs/需求说明-01-系统基础设施.md）：
/// 1) 任务清单唯一来源 <c>appsettings.Shared.json</c> 的 <c>SchedulingSlices:{Job|Ai}:Jobs</c>，
///    每项必须指到真实存在的 <c>[JobExecutor]</c>，Cron 必须合法（否则启动期才崩）；
/// 2) Demo 演示执行器不得出现在切片清单（生产每 60s 跑一次演示任务并写调度日志）；
/// 3) Job 与 Ai 切片不得共享同一执行器（两个执行端会重复触发）。
/// <para>
/// 清单上移共享文件后，本门禁必须跟着改读取位置：否则 <c>ReadJobs</c> 读不到任何项，
/// 三条断言会全部变成空断言的"假绿"（历史教训）。
/// </para>
/// </summary>
public sealed class SchedulingConfigArchitectureTests
{
    /// <summary>金丝雀自证：执行器名集合与 Cron 判据必须命中/排除典型样本</summary>
    [Fact]
    public void 调度判据应命中典型样本()
    {
        var executors = AllKnownExecutors();
        Assert.Contains("jobLogClean", executors);
        Assert.Contains("workflowEventTimer", executors);
        // JobWorker 自带执行器同样受调度门禁约束（如技能回收）
        Assert.Contains("skillRecycle", executors);

        Assert.True(IsValidCron("0 30 3 * * ?"));
        Assert.False(IsValidCron("每天三点半"));
    }

    [Fact]
    public void 切片清单必须非空且指向真实执行器且Cron合法()
    {
        var executors = AllKnownExecutors();
        var offenders = new List<string>();

        foreach (var slice in Slices())
        {
            var jobs = ReadJobs(slice.File, slice.Name);
            if (jobs.Count == 0)
            {
                offenders.Add($"{slice.Name} 切片清单为空（SchedulingSlices:{slice.Name}:Jobs）");
                continue;
            }

            foreach (var job in jobs)
            {
                if (!executors.Contains(job.Type))
                {
                    offenders.Add($"{slice.Name} → Jobs[{job.Name}].Type={job.Type} 没有对应 [JobExecutor]");
                }

                if (!string.IsNullOrWhiteSpace(job.Cron) && !IsValidCron(job.Cron))
                {
                    offenders.Add($"{slice.Name} → Jobs[{job.Name}].Cron={job.Cron} 不是合法 Quartz 表达式");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "切片任务清单必须指向真实执行器且使用合法 Cron（否则启动期才暴露）：\n  " +
            string.Join("\n  ", offenders));
    }

    [Fact]
    public void Demo演示任务不得出现在切片清单()
    {
        var demoExecutors = CollectExecutorNames(DemoJobsModule.Assembly);
        var offenders = new List<string>();

        foreach (var slice in Slices())
        {
            foreach (var job in ReadJobs(slice.File, slice.Name).Where(job => demoExecutors.Contains(job.Type)))
            {
                offenders.Add($"{slice.Name} → Jobs[{job.Name}].Type={job.Type}");
            }
        }

        Assert.True(offenders.Count == 0,
            "Demo 演示任务不得出现在切片清单（生产会按默认频率长期运行并写调度日志）；" +
            "演示能力经 durable job + POST /monitor/job/trigger 保留：\n  " + string.Join("\n  ", offenders));
    }

    [Fact]
    public void 数据库方言驱动必须在FreeSql与Quartz之间统一()
    {
        // Quartz 4.x 的内置方言通过反射加载驱动类型（UseXxx → 固定程序集）：
        //   UseMySqlConnector → MySqlConnector；UseSqlite → Microsoft.Data.Sqlite；
        //   UseSqlServer → Microsoft.Data.SqlClient；UsePostgres → Npgsql；UseOracle → Oracle.ManagedDataAccess。
        // FreeSql 侧必须引用同一驱动，否则会出现"安装后切 AdoJobStore 缺包启动失败"或两套驱动并存（连接串语义/
        // 连接池/TLS/原生库分裂）；已知 FreeSql.Provider.MySql 带 MySql.Data，而 Quartz 需要 MySqlConnector。
        // 必须替换而不是追加：两个 provider 同时注册同一 DataType 会冲突。
        var root = FindRepositoryRoot();

        // Quartz 调度能力已下沉 MudAdmin.Platform.Scheduling，方言驱动随之迁移
        Assert.Contains("Include=\"MySqlConnector\"", ReadCsproj(root, "MudAdmin.Platform.Scheduling"), StringComparison.Ordinal);
        Assert.Contains("Include=\"Microsoft.Data.Sqlite\"", ReadCsproj(root, "MudAdmin.Platform.Scheduling"), StringComparison.Ordinal);

        var persistenceCsproj = ReadCsproj(root, "MudAdmin.Persistence.FreeSql");
        Assert.Contains("Include=\"FreeSql.Provider.MySqlConnector\"", persistenceCsproj, StringComparison.Ordinal);
        Assert.Contains("Include=\"FreeSql.Provider.SqliteCore\"", persistenceCsproj, StringComparison.Ordinal);

        var packages = File.ReadAllText(Path.Combine(root, "backend", "Directory.Packages.props"));
        Assert.Contains("Include=\"FreeSql.Provider.MySqlConnector\"", packages, StringComparison.Ordinal);
        Assert.Contains("Include=\"FreeSql.Provider.SqliteCore\"", packages, StringComparison.Ordinal);

        // 全仓扫描：旧 provider 不得出现在任何工程的直接引用中（闭引号避免匹配到 *Connector/*Core）
        var backendRoot = Path.Combine(root, "backend");
        foreach (var csprojPath in Directory.EnumerateFiles(backendRoot, "*.csproj", SearchOption.AllDirectories)
                     .Where(static path => !path.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                                           && !path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
        {
            var csproj = File.ReadAllText(csprojPath);
            Assert.DoesNotContain("Include=\"FreeSql.Provider.MySql\"", csproj, StringComparison.Ordinal);
            Assert.DoesNotContain("Include=\"FreeSql.Provider.Sqlite\"", csproj, StringComparison.Ordinal);
            Assert.DoesNotContain("Include=\"System.Data.SQLite\"", csproj, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void 同一执行器不得同时出现在两个切片()
    {
        var bySlice = Slices()
            .Select(slice => (slice.Name, Types: ReadJobs(slice.File, slice.Name).Select(job => job.Type).ToList()))
            .ToList();

        var duplicates = bySlice
            .SelectMany((first, index) => bySlice.Skip(index + 1)
                .SelectMany(second => first.Types.Intersect(second.Types, StringComparer.OrdinalIgnoreCase)
                    .Select(type => $"{first.Name} / {second.Name} → {type}")))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Assert.True(duplicates.Count == 0,
            "同一执行器同时出现在两个切片会重复触发（两个执行端并发跑同一任务）：\n  " +
            string.Join("\n  ", duplicates));
    }

    /// <summary>自定义调度开放名单门禁：默认关闭，仅首版九个清理/回收执行器显式开放。</summary>
    [Fact]
    public void 自定义调度开放必须显式标注且仅开放清理类样本()
    {
        var attributes = CollectExecutorAttributes(
            typeof(MudAdminJob).Assembly,
            typeof(MudAdmin.Platform.Scheduling.Persistence.QuartzSchemaInitializer).Assembly,
            WorkflowJobsModule.Assembly,
            AiKnowledgeJobsModule.Assembly,
            DocumentLibraryJobsModule.Assembly,
            DemoJobsModule.Assembly,
            typeof(AiAgentRunExecutor).Assembly);
        var open = attributes.Where(pair => pair.Value.CustomSchedulable)
            .Select(pair => pair.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // 内部扫描/心跳类重复调度会破坏触发器扫描与失败重试语义，禁止开放
        var internalForbidden = new[] { "workflowTrigger", "workflowEventTimer" };
        Assert.All(internalForbidden,
            name => Assert.False(open.Contains(name), $"内部执行器 {name} 不得开放自定义调度"));

        var demoOpen = CollectExecutorNames(DemoJobsModule.Assembly)
            .Where(open.Contains)
            .ToList();
        Assert.True(demoOpen.Count == 0,
            "Demo 演示执行器不得开放自定义调度：\n  " + string.Join("\n  ", demoOpen));

        var expected = new[]
        {
            "jobLogClean", "operLogClean", "loginInfoClean", "aiChatSessionClean",
            "aiAgentMemoryClean", "skillRecycle", "documentRecycleCleanup",
            "documentAccessLogCleanup", "workflowRetentionClean",
            // AI 自动运行触发器：策略随任务走，必须对自定义调度开放
            "aiAgentRun",
            // AI 自动运行记录保留期清理
            "aiAgentRunClean",
        };
        var missing = expected.Where(name => !open.Contains(name)).ToList();
        Assert.True(missing.Count == 0,
            "首版开放的清理/回收执行器必须显式标注 CustomSchedulable=true：\n  " +
            string.Join("\n  ", missing));
    }

    /// <summary>
    /// 自定义调度类执行器不得登记进系统任务切片清单：切片由固定 Cron 周期触发，
    /// 而自定义执行器的触发计划来自 sys_job（CustomJobSyncService 物化），
    /// 登记进切片会让它退化为「每 60s 全局空跑」并绕过任务级开关/身份校验。
    /// </summary>
    [Fact]
    public void 自动运行触发器不得出现在系统切片清单()
    {
        var attributes = CollectExecutorAttributes(
            typeof(MudAdminJob).Assembly,
            typeof(MudAdmin.Platform.Scheduling.Persistence.QuartzSchemaInitializer).Assembly,
            WorkflowJobsModule.Assembly,
            AiKnowledgeJobsModule.Assembly,
            DocumentLibraryJobsModule.Assembly,
            DemoJobsModule.Assembly,
            typeof(AiAgentRunExecutor).Assembly);
        var customSchedulable = attributes.Where(pair => pair.Value.CustomSchedulable)
            .Select(pair => pair.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // 金丝雀自证：判据集合非空且包含新执行器，避免反射读空导致断言假绿
        Assert.Contains("aiAgentRun", customSchedulable);

        var offenders = Slices()
            .SelectMany(slice => ReadJobs(slice.File, slice.Name)
                .Where(job => string.Equals(job.Type, AiAgentRunExecutor.ExecutorName, StringComparison.Ordinal))
                .Select(job => $"{slice.Name} → Jobs[{job.Name}].Type={job.Type}"))
            .ToList();

        Assert.True(offenders.Count == 0,
            "自动运行触发器不得出现在系统切片清单（触发计划只能来自 sys_job，否则会退化为全局周期空跑）：\n  " +
            string.Join("\n  ", offenders));
    }

    /// <summary>
    /// 宿主归属门禁：AI 自动运行的执行器由实际执行端装配并物化，Api 侧必须是 ManageOnly
    /// （只读写共享 JobStore、不启动调度器）。执行器漂移到 Api 会导致定时触发永不发生。
    /// </summary>
    [Fact]
    public void 自动运行执行器必须由执行端装配且Api不得启动调度器()
    {
        var root = FindRepositoryRoot();

        // 宿主服务装配已提取到 Composition 扩展，登记可能出现在 Program.cs 或组合根文件中
        var hostFiles = new (string Host, string[] Files)[]
        {
            ("MudAdmin.AIWorker", ["Program.cs"]),
            ("MudAdmin.Worker", ["Program.cs", "Composition/WorkerCompositionExtensions.cs"]),
            ("MudAdmin.Api", ["Program.cs", "Composition/ApiCompositionExtensions.cs"])
        };
        foreach (var (host, files) in hostFiles)
        {
            var text = string.Concat(files.Select(
                file => File.ReadAllText(Path.Combine(root, "backend", "hosts", host, file))));
            Assert.Contains("AiAgentRunExecutor", text, StringComparison.Ordinal);
        }

        // 运行时必须注册在常驻 Web 宿主（聊天栈与身份装配所在），否则运行记录无人消费
        var apiFiles = new[] { "Program.cs", "Composition/ApiCompositionExtensions.cs" };
        var api = string.Concat(apiFiles.Select(
            file => File.ReadAllText(Path.Combine(root, "backend", "hosts", "MudAdmin.Api", file))));
        Assert.Contains("AddHostedService<AiAgentRuntime>", api, StringComparison.Ordinal);

        var apiSettings = Path.Combine(root, "backend", "hosts", "MudAdmin.Api", "appsettings.json");
        using var document = JsonDocument.Parse(File.ReadAllText(apiSettings), JsonOptions);
        Assert.True(document.RootElement.TryGetProperty("Scheduling", out var scheduling)
            && scheduling.TryGetProperty("ManageOnly", out var manageOnly)
            && manageOnly.ValueKind == JsonValueKind.True,
            "Api 宿主的 Scheduling:ManageOnly 必须为 true，否则调度器会在管理端启动并重复执行作业");
    }

    /// <summary>调度写工具（C 层）：提案确认端点的权限映射必须逐个覆盖，缺一个就会回落默认权限误放行。</summary>
    private static readonly string[] SchedulingWriteTools =
    [
        AiSchedulingToolNames.ProposeTriggerJob,
        AiSchedulingToolNames.ProposePauseJob,
        AiSchedulingToolNames.ProposeResumeJob,
        AiSchedulingToolNames.ProposeAddCustomJob,
        AiSchedulingToolNames.ProposeUpdateCustomJob,
    ];

    /// <summary>开放自定义调度的执行器必须声明可解析的参数契约（AI 预检与表单校验共用同一判据）。</summary>
    [Fact]
    public void 开放自定义调度的执行器必须声明合法ParamsSchema()
    {
        var attributes = CollectExecutorAttributes(
            typeof(MudAdminJob).Assembly,
            typeof(MudAdmin.Platform.Scheduling.Persistence.QuartzSchemaInitializer).Assembly,
            WorkflowJobsModule.Assembly,
            AiKnowledgeJobsModule.Assembly,
            DocumentLibraryJobsModule.Assembly,
            DemoJobsModule.Assembly,
            typeof(AiAgentRunExecutor).Assembly);

        var offenders = new List<string>();
        foreach (var (name, attribute) in attributes.Where(pair => pair.Value.CustomSchedulable))
        {
            if (string.IsNullOrWhiteSpace(attribute.ParamsSchema))
            {
                offenders.Add($"{name} 已开放 CustomSchedulable 但未声明 ParamsSchema");
                continue;
            }

            if (!JobParameterSchemaValidator.TryParseSchema(attribute.ParamsSchema, out _, out var error))
            {
                offenders.Add($"{name} 的 ParamsSchema 无法解析：{error}");
            }
        }

        Assert.True(offenders.Count == 0,
            "AI 提案预检与表单校验共用 ParamsSchema，开放自定义调度的执行器必须声明合法契约：\n  " +
            string.Join("\n  ", offenders));
    }

    /// <summary>每个调度写工具都必须有提案确认权限映射（否则默认文档权限会错放行/错拒绝）。</summary>
    [Fact]
    public void 每个调度写工具都必须有提案确认权限映射()
    {
        var field = typeof(RequireAiToolActionPermissionAttribute).GetField("RequiredPermissions",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(field);

        var map = Assert.IsAssignableFrom<IReadOnlyDictionary<string, string>>(field!.GetValue(null));
        var missing = SchedulingWriteTools
            .Where(name => !map.ContainsKey(AiToolKeys.Business(name)))
            .ToList();

        Assert.True(missing.Count == 0,
            "写工具缺少确认端点权限映射会回落到默认权限造成误放行：\n  " +
            string.Join("\n  ", missing));
    }

    /// <summary>调度 AI 工具登记门禁：全部经业务描述符登记（需授权）、写工具标记可写，且只由内部来源产出（不进 MCP 暴露面）。</summary>
    [Fact]
    public void 调度AI工具必须全部需授权且只在内部业务清单登记()
    {
        var path = Path.Combine(FindRepositoryRoot(), "backend", "framework", "MudAdmin.AI", "Tools",
            "Sources", "SchedulingToolSource.cs");
        var text = File.ReadAllText(path);
        var block = text;
        // 登记侧引用的是目录内的别名常量（如 GetSchedulingOverviewToolName）或来源内同名调用，
        // 两者都包含字段名，因此按字段名匹配即可覆盖两种写法。
        var allFields = typeof(AiSchedulingToolNames)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => field.Name)
            .ToList();

        // 金丝雀自证：常量集合必须包含首尾样本，避免反射读空导致后续断言假绿
        Assert.Contains("GetSchedulingOverview", allFields);
        Assert.Contains("ProposeUpdateCustomJob", allFields);

        var missing = allFields
            .Where(name => !block.Contains(name, StringComparison.Ordinal))
            .ToList();
        Assert.True(missing.Count == 0,
            "调度工具常量必须在来源登记（不登记=不存在）：\n  " + string.Join("\n  ", missing));

        Assert.True(CountOccurrences(block, "AiToolDescriptors.Business(") == allFields.Count,
            "调度工具必须逐个经业务描述符登记；Builtin 会让角色授权被旁路");
        Assert.True(CountOccurrences(block, "writesData: true") == SchedulingWriteTools.Length,
            "写工具数量与写工具常量集合不一致（ask 模式硬过滤依赖该标记）");
        Assert.DoesNotContain("AddScoped<AIFunction>", block, StringComparison.Ordinal);
    }

    /// <summary>提案执行器 ToolKey 必须与工具名常量一致，否则确认端点路由不到实现或权限分流错位。</summary>
    [Fact]
    public void 调度提案执行器的ToolKey必须与工具名常量一致()
    {
        var expected = new (Type Type, string Name)[]
        {
            (typeof(SchedulingTriggerActionExecutor), AiSchedulingToolNames.ProposeTriggerJob),
            (typeof(SchedulingPauseActionExecutor), AiSchedulingToolNames.ProposePauseJob),
            (typeof(SchedulingResumeActionExecutor), AiSchedulingToolNames.ProposeResumeJob),
            (typeof(SchedulingAddJobActionExecutor), AiSchedulingToolNames.ProposeAddCustomJob),
            (typeof(SchedulingUpdateJobActionExecutor), AiSchedulingToolNames.ProposeUpdateCustomJob),
        };

        var offenders = new List<string>();
        foreach (var (type, name) in expected)
        {
            // ToolKey 只来自常量，不依赖构造参数；跳过构造可避免为只读断言注入无谓替身
            var instance = (IAiToolActionExecutor)RuntimeHelpers.GetUninitializedObject(type);
            if (instance.ToolKey != AiToolKeys.Business(name))
            {
                offenders.Add($"{type.Name} → {instance.ToolKey}（应为 {AiToolKeys.Business(name)}）");
            }
        }

        Assert.True(offenders.Count == 0,
            "提案执行器 ToolKey 与工具名常量失配会导致确认端点找不到实现：\n  " +
            string.Join("\n  ", offenders));
    }

    /// <summary>
    /// 单轮工具数预算必须发生在授权过滤之后：否则未授权工具会先占满名额，
    /// 把角色已授予的调度工具挤出本轮（授权形同虚设的静默缺陷）。
    /// </summary>
    [Fact]
    public void 授权过滤必须先于单轮工具数预算()
    {
        var path = Path.Combine(FindRepositoryRoot(), "backend", "framework", "MudAdmin.AI", "Tools", "AiToolCatalog.cs");
        var text = File.ReadAllText(path);

        // 授权过滤位于合并裁剪方法内，预算裁在解析入口：先定位两个方法体，再校验调用序，
        // 避免方法抽取后纯文本先后关系与真实执行序脱节。
        var coreStart = text.IndexOf(
            "private async Task<IReadOnlyList<AiToolEntry>> ResolveCoreAsync",
            StringComparison.Ordinal);
        var grantFilter = text.IndexOf(
            "!entry.Descriptor.RequiresGrant || granted.Contains(entry.Descriptor.ToolKey)",
            StringComparison.Ordinal);
        var resolveStart = text.IndexOf(
            "internal async Task<IReadOnlyList<AiToolEntry>> ResolveEntriesAsync",
            StringComparison.Ordinal);
        var coreCall = text.IndexOf("await ResolveCoreAsync(", resolveStart, StringComparison.Ordinal);
        var budget = text.IndexOf("ApplyToolBudget(entries)", resolveStart, StringComparison.Ordinal);

        Assert.True(coreStart >= 0 && grantFilter > coreStart,
            "未能在 AiToolCatalog.ResolveCoreAsync 定位授权过滤判据（结构变更后本门禁需同步）");
        Assert.True(resolveStart >= 0 && coreCall > resolveStart && budget > coreCall,
            "解析入口必须先完成授权过滤（ResolveCoreAsync）再做工具数预算裁剪，否则未授权工具会把已授权工具挤出本轮可见集合");
    }

    private static int CountOccurrences(string text, string token)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(token, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += token.Length;
        }

        return count;
    }

    private static string ReadCsproj(string root, string project)
        => File.ReadAllText(Path.Combine(root, "backend", "framework", project, $"{project}.csproj"));

    /// <summary>Quartz 在构造时校验表达式；非法直接抛 FormatException</summary>
    private static bool IsValidCron(string expression)
    {
        try
        {
            _ = new CronExpression(expression);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static HashSet<string> CollectExecutorNames(params Assembly[] assemblies)
        => assemblies.Distinct().SelectMany(assembly => assembly.GetTypes())
            .Select(type => type.GetCustomAttribute<JobExecutorAttribute>())
            .Where(attribute => attribute is not null)
            .Select(attribute => attribute!.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static Dictionary<string, JobExecutorAttribute> CollectExecutorAttributes(params Assembly[] assemblies)
    {
        var result = new Dictionary<string, JobExecutorAttribute>(StringComparer.OrdinalIgnoreCase);
        foreach (var assembly in assemblies.Distinct())
        {
            foreach (var type in assembly.GetTypes())
            {
                var attribute = type.GetCustomAttribute<JobExecutorAttribute>();
                if (attribute is not null)
                {
                    result.TryAdd(attribute.Name, attribute);
                }
            }
        }

        return result;
    }

    private static HashSet<string> AllKnownExecutors()
        => CollectExecutorAttributes(
            typeof(MudAdminJob).Assembly,
            // 平台清理执行器（含技能回收 SkillRecycleJob）随平台调度程序集
            typeof(MudAdmin.Platform.Scheduling.Persistence.QuartzSchemaInitializer).Assembly,
            WorkflowJobsModule.Assembly,
            AiKnowledgeJobsModule.Assembly,
            DocumentLibraryJobsModule.Assembly,
            DemoJobsModule.Assembly,
            typeof(AiAgentRunExecutor).Assembly).Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>任务清单的唯一来源：共享文件的 SchedulingSlices（宿主只声明用哪个切片）。</summary>
    private static IEnumerable<(string Name, string File)> Slices()
    {
        var root = FindRepositoryRoot();
        var shared = Path.Combine(root, "backend", "appsettings.Shared.json");
        yield return ("Job", shared);
        yield return ("Ai", shared);
    }

    private static List<(string Name, string Type, string? Cron)> ReadJobs(string path, string slice)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path), JsonOptions);
        if (!document.RootElement.TryGetProperty("SchedulingSlices", out var slices)
            || !slices.TryGetProperty(slice, out var sliceNode)
            || !sliceNode.TryGetProperty("Jobs", out var jobs)
            || jobs.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return jobs.EnumerateArray()
            .Select(job => (
                Name: job.TryGetProperty("Name", out var name) ? name.GetString() ?? string.Empty : string.Empty,
                Type: job.TryGetProperty("Type", out var type) ? type.GetString() ?? string.Empty : string.Empty,
                Cron: job.TryGetProperty("Cron", out var cron) ? cron.GetString() : null))
            .Where(job => !string.IsNullOrWhiteSpace(job.Name))
            .ToList();
    }

    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static string FindRepositoryRoot() => ArchScan.RepositoryRoot;
}
