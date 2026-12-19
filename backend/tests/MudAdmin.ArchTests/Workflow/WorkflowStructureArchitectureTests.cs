using System.Reflection;
using System.Text.RegularExpressions;

namespace MudAdmin.ArchTests;

/// <summary>
/// 工作流模块内部结构门禁（docs/需求说明-03-工作流.md）：
/// ① 文件规模棘轮——单文件行数上限 + 存量超限白名单只减不增；
/// ② 表单用例不得注入流程引擎具体类型——跨子域只允许经 <c>IWorkflowInstanceFacade</c>。
/// 门禁只读源码与反射，不依赖数据库；模块被裁剪时自动退化为空集合。
/// </summary>
public sealed class WorkflowStructureArchitectureTests
{
    /// <summary>单文件行数上限（第二阶段棘轮：查询处理器/仓储/规则器拆分完成后由 700 降到 600）。</summary>
    private const int MaxFileLines = 600;

    private const string ModuleName = "Workflow";

    /// <summary>
    /// 存量超限白名单（只减不增）：值为本次登记时的行数。
    /// 文件降到上限以内后必须从白名单移除，否则门禁失败——避免"拆了却忘了摘牌"。
    /// </summary>
    private static readonly Dictionary<string, int> SizeWhitelist = [];

    [SkippableFact]
    public void 工作流模块单文件不得超过行数上限且白名单只减不增()
    {
        var moduleRoot = Path.Combine(LocateBackendRoot(), "modules", ModuleName);
        Skip.If(!Directory.Exists(moduleRoot), "Workflow 模块已被裁剪，文件行数门禁显式跳过");

        var offenders = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in ArchScan.Snapshots(moduleRoot))
        {
            var relative = Path.GetRelativePath(moduleRoot, source.Path).Replace('\\', '/');
            var lines = source.Lines.Length;
            if (SizeWhitelist.TryGetValue(relative, out var registered))
            {
                seen.Add(relative);
                if (lines > registered)
                {
                    offenders.Add($"{relative}: {lines} 行，超过白名单登记值 {registered}（白名单只减不增）");
                }
                if (lines <= MaxFileLines)
                {
                    offenders.Add($"{relative}: 已降到 {lines} 行（上限 {MaxFileLines}），请从白名单移除");
                }
                continue;
            }

            if (lines > MaxFileLines)
            {
                offenders.Add($"{relative}: {lines} 行，超过上限 {MaxFileLines}，请拆分文件");
            }
        }

        foreach (var stale in SizeWhitelist.Keys.Where(key => !seen.Contains(key)))
        {
            offenders.Add($"{stale}: 白名单项已不存在（文件被删除或重命名），请清理白名单");
        }

        Assert.True(offenders.Count == 0,
            "工作流模块文件规模门禁未通过：" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    /// <summary>
    /// 流程引擎必须保持"纯门面"：只做委派，不承载流转逻辑。
    /// 一旦这里开始增长或重新出现分支/异常处理，说明逻辑又回流到门面——应立即抽到 <c>Application/Engine/</c>。
    /// </summary>
    [SkippableFact]
    public void 流程引擎必须保持纯门面()
    {
        var engineFile = Path.Combine(LocateBackendRoot(), "modules", ModuleName, "Core", "Application", "WorkflowEngine.cs");
        Skip.If(!File.Exists(engineFile), "Workflow 模块已被裁剪，流程引擎门面门禁显式跳过");

        var source = File.ReadAllText(engineFile);
        var lines = source.Split('\n').Length;
        Assert.True(lines <= 300, $"WorkflowEngine.cs 已增至 {lines} 行（上限 300）：逻辑又回流到门面，请抽协作者");

        string[] forbidden = ["catch (", "foreach (", "while (", "switch (", "for ("];
        var hits = forbidden.Where(token => source.Contains(token, StringComparison.Ordinal)).ToList();
        Assert.True(hits.Count == 0,
            "WorkflowEngine 只能是委派门面，禁止出现流程控制结构：" + string.Join('、', hits));
    }

    [SkippableFact]
    public void 表单用例不得注入流程引擎具体类型()
    {
        var assembly = WorkflowModuleAssembly();
        Skip.If(assembly is null, "Workflow 模块已被裁剪，表单注入门禁显式跳过");

        var engine = assembly.GetType($"MudAdmin.Modules.{ModuleName}.Application.WorkflowEngine", throwOnError: false);
        var facade = assembly.GetType($"MudAdmin.Modules.{ModuleName}.Application.Ports.IWorkflowInstanceFacade", throwOnError: false);
        Assert.NotNull(engine);
        Assert.NotNull(facade);

        // 表单侧用例/服务按命名前缀识别：FlowForm*、StartOnlineForm*、WorkflowForm*（表单应用服务与规则器）
        var formTypes = assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false }
                           && type.Namespace == $"MudAdmin.Modules.{ModuleName}.Application"
                           && (type.Name.StartsWith("FlowForm", StringComparison.Ordinal)
                               || type.Name.StartsWith("StartOnlineForm", StringComparison.Ordinal)
                               || type.Name.StartsWith("WorkflowForm", StringComparison.Ordinal)))
            .ToList();
        Assert.NotEmpty(formTypes);

        var offenders = formTypes
            .SelectMany(type => Constructors(type)
                .SelectMany(ctor => ctor.GetParameters())
                .Where(parameter => parameter.ParameterType == engine)
                .Select(parameter => $"{type.Name}({parameter.Name})"))
            .ToList();

        Assert.True(offenders.Count == 0,
            "表单用例必须经 IWorkflowInstanceFacade 调用引擎，禁止注入 WorkflowEngine："
            + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    [SkippableFact]
    public void 表单用例应通过端口启动与办理()
    {
        var assembly = WorkflowModuleAssembly();
        Skip.If(assembly is null, "Workflow 模块已被裁剪，端口调用门禁显式跳过");

        var facade = assembly.GetType($"MudAdmin.Modules.{ModuleName}.Application.Ports.IWorkflowInstanceFacade", throwOnError: false);
        Assert.NotNull(facade);

        var users = assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false })
            .Where(type => Constructors(type)
                .SelectMany(ctor => ctor.GetParameters())
                .Any(parameter => parameter.ParameterType == facade))
            .Select(type => type.Name)
            .ToList();

        Assert.True(users.Count > 0, "没有任何表单用例经 IWorkflowInstanceFacade 调用引擎，端口可能已被绕过");
    }

    /// <summary>单文件 Handler 实现数上限：命令侧按用例组拆分后，单文件不得超过该值。</summary>
    private const int MaxHandlersPerFile = 8;

    /// <summary>单方法有效代码行上限；存量超限方法登记在白名单内且只减不增。</summary>
    private const int MaxMethodLines = 120;

    /// <summary>
    /// 存量超长方法白名单（只减不增）：键为「文件相对路径#方法名」，值为登记时的有效行数。
    /// 方法降到上限内必须移除登记，防止白名单永久化。
    /// </summary>
    private static readonly Dictionary<string, int> MethodLengthWhitelist = new(StringComparer.Ordinal)
    {
        ["Persistence/WorkflowEntityMappings.cs#Configure"] = 504,
        ["ReadModels/GetFlowTaskCopyPageQueryHandler.cs#Handle"] = 122,
        ["ReadModels/GetHandlerResultQueryHandler.cs#Handle"] = 132,
        ["ReadModels/GetMobileTaskQueryHandler.cs#Handle"] = 145,
        ["ReadModels/WorkflowSimulationQueryHandlers.cs#WalkAsync"] = 133,
        ["ReadModels/WorkflowSimulationQueryHandlers.cs#Handle"] = 207,
        ["Application/Engine/WorkflowCompletionOutcomeWriter.cs#CompleteAsync"] = 121,
        ["Application/Engine/WorkflowMigrationValidator.cs#BuildAsync"] = 128,
        ["Application/Engine/WorkflowTaskAssignmentService.cs#ChangeHandlersAsync"] = 142,
        ["Application/Integration/FlowTriggerCommands.cs#ApplyAsync"] = 137,
        ["Domain/Conditions/WorkflowConditionExpressionLexer.cs#Tokenize"] = 149,
        ["Application/Forms/Validation/WorkflowFormSchemaValidator.Nodes.cs#ValidateNodes"] = 146,
    };

    private static readonly Regex HandlerDeclarationPattern = new(
        @":\s*I(?:Query|Command)Handler\s*<", RegexOptions.Compiled);

    [SkippableFact]
    public void 工作流模块单文件Handler数不得超过上限()
    {
        var moduleRoot = Path.Combine(LocateBackendRoot(), "modules", ModuleName);
        Skip.If(!Directory.Exists(moduleRoot), "Workflow 模块已被裁剪，Handler 数门禁显式跳过");

        var offenders = ArchScan.Snapshots(moduleRoot)
            .Select(source => (relative: Path.GetRelativePath(moduleRoot, source.Path).Replace('\\', '/'),
                count: CountHandlerDeclarations(string.Join('\n', source.Lines))))
            .Where(item => item.count > MaxHandlersPerFile)
            .Select(item => $"{item.relative}: {item.count} 个 Handler（上限 {MaxHandlersPerFile}）")
            .ToList();

        Assert.True(offenders.Count == 0,
            "工作流模块单文件 Handler 数门禁未通过：" + Environment.NewLine
            + string.Join(Environment.NewLine, offenders));
    }

    /// <summary>金丝雀自证：Handler 计数能命中超过上限的样本。</summary>
    [Fact]
    public void 单文件Handler数上限应命中超限样本()
    {
        var sample = string.Join('\n', Enumerable.Range(0, MaxHandlersPerFile + 1)
            .Select(i => $"public sealed class H{i} : IQueryHandler<Q{i}, R{i}> {{ }}"));
        Assert.Equal(MaxHandlersPerFile + 1, CountHandlerDeclarations(sample));
    }

    [SkippableFact]
    public void 工作流模块单方法有效行数不超过上限且白名单只减不增()
    {
        var coreDir = Path.Combine(LocateBackendRoot(), "modules", ModuleName, "Core");
        Skip.If(!Directory.Exists(coreDir), "Workflow 模块已被裁剪，方法行数门禁显式跳过");

        var offenders = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in ArchScan.Files(coreDir))
        {
            if (!file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var relative = Path.GetRelativePath(coreDir, file).Replace('\\', '/');
            foreach (var method in MethodLengthScan.OversizedInFile(file, MaxMethodLines))
            {
                var key = $"{relative}#{method.Name}";
                if (MethodLengthWhitelist.TryGetValue(key, out var registered))
                {
                    seen.Add(key);
                    if (method.EffectiveLines > registered)
                    {
                        offenders.Add($"{key}: {method.EffectiveLines} 行，超过白名单登记值 {registered}");
                    }
                    if (method.EffectiveLines <= MaxMethodLines)
                    {
                        offenders.Add($"{key}: 已降到 {method.EffectiveLines} 行（上限 {MaxMethodLines}），请从白名单移除");
                    }
                    continue;
                }

                offenders.Add($"{key}: {method.EffectiveLines} 行，超过上限 {MaxMethodLines}，请拆分方法或登记白名单");
            }
        }

        foreach (var stale in MethodLengthWhitelist.Keys.Where(key => !seen.Contains(key)))
        {
            offenders.Add($"{stale}: 白名单项已不存在（方法被删除或重命名），请清理白名单");
        }

        Assert.True(offenders.Count == 0,
            "工作流模块单方法行数门禁未通过：" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    /// <summary>金丝雀自证：方法行数判据能命中超长方法样本。</summary>
    [Fact]
    public void 单方法行数上限应命中超限样本()
    {
        var body = string.Join('\n', Enumerable.Repeat("    var x = 1;", MaxMethodLines));
        var sample = $"public sealed class S\n{{\n    public void Big()\n    {{\n{body}\n    }}\n}}\n";

        var oversized = MethodLengthScan.OversizedInSource(sample, MaxMethodLines);
        var hit = Assert.Single(oversized);
        Assert.Equal("Big", hit.Name);
        Assert.True(hit.EffectiveLines > MaxMethodLines);
    }

    private static int CountHandlerDeclarations(string source)
        => HandlerDeclarationPattern.Count(source);

    private static ConstructorInfo[] Constructors(Type type)
        => type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

    /// <summary>模块程序集（裁剪后返回 null，门禁退化为通过）</summary>
    private static Assembly? WorkflowModuleAssembly()
        => DependencyTests.ModuleAssemblies.FirstOrDefault(
            a => string.Equals(a.GetName().Name, "MudAdmin.Modules." + ModuleName + ".Core", StringComparison.Ordinal));

    /// <summary>统一以 ArchScan 的 slnx 锚点定位 backend/，目录深度变化不影响。</summary>
    private static string LocateBackendRoot() => ArchScan.BackendRoot;
}
