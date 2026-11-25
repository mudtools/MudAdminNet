using System.Reflection;

namespace MudAdmin.ArchTests;

/// <summary>
/// 工作流模块内部结构门禁（docs/workflow-module-remediation-plan.md §4.6）：
/// ① 文件规模棘轮——单文件行数上限 + 存量超限白名单只减不增；
/// ② 表单用例不得注入流程引擎具体类型——跨子域只允许经 <c>IWorkflowInstanceFacade</c>。
/// 门禁只读源码与反射，不依赖数据库；模块被裁剪时自动退化为空集合。
/// </summary>
public sealed class WorkflowStructureArchitectureTests
{
    /// <summary>单文件行数上限（第一阶段棘轮：先卡 700，查询处理器拆分后再降到 600）。</summary>
    private const int MaxFileLines = 700;

    private const string ModuleName = "MudAdmin.Modules.Workflow";

    /// <summary>
    /// 存量超限白名单（只减不增）：值为本次登记时的行数。
    /// 文件降到上限以内后必须从白名单移除，否则门禁失败——避免"拆了却忘了摘牌"。
    /// </summary>
    private static readonly Dictionary<string, int> SizeWhitelist = new(StringComparer.Ordinal)
    {
        ["Application/WorkflowFormRuleValidator.cs"] = 2672,
        // 表达式内核：按设计保持单文件（拆分会把词法/语法/求值三态打散），登记为长期豁免而非待办
        ["Domain/WorkflowCondition.cs"] = 1033,
        ["ReadModels/FlowTaskQueryHandlers.cs"] = 808,
        ["ReadModels/DesignerQueryHandlers.cs"] = 786,
        ["ReadModels/FlowInstanceQueryHandlers.cs"] = 753,
        ["Persistence/FlowEngineRepository.cs"] = 738
    };

    [Fact]
    public void 工作流模块单文件不得超过行数上限且白名单只减不增()
    {
        var moduleRoot = Path.Combine(LocateBackendRoot(), "modules", ModuleName);
        if (!Directory.Exists(moduleRoot))
        {
            return;
        }

        var offenders = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(moduleRoot, "*.cs", SearchOption.AllDirectories))
        {
            if (IsBuildOutput(file))
            {
                continue;
            }

            var relative = Path.GetRelativePath(moduleRoot, file).Replace('\\', '/');
            var lines = File.ReadLines(file).Count();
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
    [Fact]
    public void 流程引擎必须保持纯门面()
    {
        var engineFile = Path.Combine(LocateBackendRoot(), "modules", ModuleName, "Application", "WorkflowEngine.cs");
        if (!File.Exists(engineFile))
        {
            return;
        }

        var source = File.ReadAllText(engineFile);
        var lines = source.Split('\n').Length;
        Assert.True(lines <= 300, $"WorkflowEngine.cs 已增至 {lines} 行（上限 300）：逻辑又回流到门面，请抽协作者");

        string[] forbidden = ["catch (", "foreach (", "while (", "switch (", "for ("];
        var hits = forbidden.Where(token => source.Contains(token, StringComparison.Ordinal)).ToList();
        Assert.True(hits.Count == 0,
            "WorkflowEngine 只能是委派门面，禁止出现流程控制结构：" + string.Join('、', hits));
    }

    [Fact]
    public void 表单用例不得注入流程引擎具体类型()
    {
        var assembly = WorkflowModuleAssembly();
        if (assembly is null)
        {
            return;
        }

        var engine = assembly.GetType($"{ModuleName}.Application.WorkflowEngine", throwOnError: false);
        var facade = assembly.GetType($"{ModuleName}.Application.Ports.IWorkflowInstanceFacade", throwOnError: false);
        Assert.NotNull(engine);
        Assert.NotNull(facade);

        // 表单侧用例/服务按命名前缀识别：FlowForm*、StartOnlineForm*、WorkflowForm*（表单应用服务与规则器）
        var formTypes = assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false }
                           && type.Namespace == $"{ModuleName}.Application"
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

    [Fact]
    public void 表单用例应通过端口启动与办理()
    {
        var assembly = WorkflowModuleAssembly();
        if (assembly is null)
        {
            return;
        }

        var facade = assembly.GetType($"{ModuleName}.Application.Ports.IWorkflowInstanceFacade", throwOnError: false);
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

    private static ConstructorInfo[] Constructors(Type type)
        => type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

    /// <summary>模块程序集（裁剪后返回 null，门禁退化为通过）</summary>
    private static Assembly? WorkflowModuleAssembly()
        => DependencyTests.ModuleAssemblies.FirstOrDefault(a => a.GetName().Name == ModuleName);

    private static bool IsBuildOutput(string path)
    {
        var normalized = path.Replace('\\', '/');
        return normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
               || normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>bin/Debug/net10.0/ 向上 5 级 = backend/（与 DependencyTests 保持一致）</summary>
    private static string LocateBackendRoot()
        => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}
