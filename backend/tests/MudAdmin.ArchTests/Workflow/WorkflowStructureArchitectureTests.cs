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
        var engineFile = Path.Combine(LocateBackendRoot(), "modules", ModuleName, "Core", "Application", "WorkflowEngine.cs");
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

    [Fact]
    public void 表单用例应通过端口启动与办理()
    {
        var assembly = WorkflowModuleAssembly();
        if (assembly is null)
        {
            return;
        }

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

    /// <summary>方法声明识别：标识符 + 可选泛型实参，位于签名片段结尾。</summary>
    private static readonly Regex MethodNamePattern = new(
        @"(?<name>[A-Za-z_]\w*)\s*(?:<[^<>]*>)?\s*$", RegexOptions.Compiled);

    private static readonly Regex AttributePattern = new(@"\[[^\]]*\]", RegexOptions.Compiled);

    private static readonly HashSet<string> MethodModifierTokens = new(StringComparer.Ordinal)
    {
        "public", "private", "protected", "internal", "static", "async", "virtual",
        "override", "sealed", "partial", "extern", "unsafe", "required", "readonly", "ref",
    };

    /// <summary>控制流关键字：同名花括号块不是方法体。</summary>
    private static readonly HashSet<string> ControlFlowNames = new(StringComparer.Ordinal)
    {
        "if", "for", "foreach", "while", "switch", "catch", "using", "lock", "fixed",
        "return", "else", "do", "try", "finally", "delegate", "checked", "unchecked",
    };

    /// <summary>类型声明关键字：主构造函数与嵌套类型声明不按方法统计。</summary>
    private static readonly HashSet<string> TypeDeclarationTokens = new(StringComparer.Ordinal)
    {
        "class", "record", "struct", "interface", "enum",
    };

    [Fact]
    public void 工作流模块单文件Handler数不得超过上限()
    {
        var moduleRoot = Path.Combine(LocateBackendRoot(), "modules", ModuleName);
        if (!Directory.Exists(moduleRoot))
        {
            return;
        }

        var offenders = Directory.EnumerateFiles(moduleRoot, "*.cs", SearchOption.AllDirectories)
            .Where(file => !IsBuildOutput(file))
            .Select(file => (relative: Path.GetRelativePath(moduleRoot, file).Replace('\\', '/'),
                count: CountHandlerDeclarations(File.ReadAllText(file))))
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

    [Fact]
    public void 工作流模块单方法有效行数不超过上限且白名单只减不增()
    {
        var coreDir = Path.Combine(LocateBackendRoot(), "modules", ModuleName, "Core");
        if (!Directory.Exists(coreDir))
        {
            return;
        }

        var offenders = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(coreDir, "*.cs", SearchOption.AllDirectories))
        {
            if (IsBuildOutput(file))
            {
                continue;
            }

            var relative = Path.GetRelativePath(coreDir, file).Replace('\\', '/');
            foreach (var method in FindOversizedMethods(file))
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

        var oversized = FindOversizedMethodsInSource(sample);
        var hit = Assert.Single(oversized);
        Assert.Equal("Big", hit.Name);
        Assert.True(hit.EffectiveLines > MaxMethodLines);
    }

    /// <summary>超长方法样本：方法名与有效代码行数（含签名首行与闭合括号行）。</summary>
    private readonly record struct OversizedMethod(string Name, int EffectiveLines);

    private static int CountHandlerDeclarations(string source)
        => HandlerDeclarationPattern.Matches(source).Count;

    /// <summary>
    /// 提取源码中有效代码行超过上限的方法：先剔除字符串/注释内容避免花括号误计，
    /// 再对每个花括号块回看签名判定是否为方法声明。
    /// </summary>
    private static IReadOnlyList<OversizedMethod> FindOversizedMethods(string path)
        => FindOversizedMethodsInSource(File.ReadAllText(path));

    private static IReadOnlyList<OversizedMethod> FindOversizedMethodsInSource(string source)
    {
        var lines = source.Split('\n').Select(line => line.TrimEnd('\r')).ToArray();
        var blanked = BlankCommentsAndStrings(source);
        var results = new List<OversizedMethod>();
        var openBraces = new Stack<(int SignatureStart, string? Name)>();

        for (var i = 0; i < blanked.Length; i++)
        {
            if (blanked[i] == '{')
            {
                var start = ResolveSignatureStart(blanked, i);
                openBraces.Push((start, ResolveMethodName(blanked, start, i)));
            }
            else if (blanked[i] == '}' && openBraces.Count > 0)
            {
                var (signatureStart, name) = openBraces.Pop();
                if (name is null)
                {
                    continue;
                }

                var startLine = LineOf(source, signatureStart);
                var endLine = LineOf(source, i);
                var effective = GodClassArchitectureTests.CountEffectiveLines(
                    lines.Skip(startLine - 1).Take(endLine - startLine + 1).ToArray());
                if (effective > MaxMethodLines)
                {
                    results.Add(new OversizedMethod(name, effective));
                }
            }
        }

        return results;
    }

    /// <summary>签名起点：自花括号向前回溯到最近的分号或花括号。</summary>
    private static int ResolveSignatureStart(char[] blanked, int braceIndex)
    {
        for (var i = braceIndex - 1; i >= 0; i--)
        {
            if (blanked[i] is ';' or '{' or '}')
            {
                return i + 1;
            }
        }
        return 0;
    }

    private static string? ResolveMethodName(char[] blanked, int start, int braceIndex)
    {
        // 先剔除特性：特性实参里的圆括号不是方法参数列表（如 [JsonConverter(typeof(X))]）
        var signature = AttributePattern.Replace(new string(blanked, start, braceIndex - start), "");
        var paren = signature.IndexOf('(');
        if (paren <= 0)
        {
            return null;
        }

        var beforeParen = signature.Substring(0, paren);
        var match = MethodNamePattern.Match(beforeParen);
        if (!match.Success)
        {
            return null;
        }

        var name = match.Groups["name"].Value;
        var prefix = AttributePattern.Replace(beforeParen.Substring(0, match.Groups["name"].Index), "");
        var tokens = prefix.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var index = 0;
        while (index < tokens.Length && MethodModifierTokens.Contains(tokens[index]))
        {
            index++;
        }

        var rest = tokens.Skip(index).ToArray();
        if (rest.Length == 0 || rest.Any(token => token == "new" || token.Contains('=')))
        {
            return null;
        }
        if (TypeDeclarationTokens.Contains(rest[^1]) || prefix.Contains("=>", StringComparison.Ordinal))
        {
            return null;
        }
        return ControlFlowNames.Contains(name) ? null : name;
    }

    /// <summary>把注释与字符串字面量内容替换为空格（保留长度与换行），避免其中的花括号干扰配对。</summary>
    private static char[] BlankCommentsAndStrings(string source)
    {
        var chars = source.ToCharArray();
        var i = 0;
        while (i < chars.Length)
        {
            var c = chars[i];
            if (c == '/' && i + 1 < chars.Length && chars[i + 1] == '/')
            {
                chars[i] = ' ';
                chars[i + 1] = ' ';
                i += 2;
                while (i < chars.Length && chars[i] != '\n')
                {
                    chars[i++] = ' ';
                }
                continue;
            }
            if (c == '/' && i + 1 < chars.Length && chars[i + 1] == '*')
            {
                chars[i] = ' ';
                chars[i + 1] = ' ';
                i += 2;
                while (i < chars.Length && !(chars[i] == '*' && i + 1 < chars.Length && chars[i + 1] == '/'))
                {
                    if (chars[i] != '\n')
                    {
                        chars[i] = ' ';
                    }
                    i++;
                }
                if (i + 1 < chars.Length)
                {
                    chars[i] = ' ';
                    chars[i + 1] = ' ';
                    i += 2;
                }
                continue;
            }
            if (c == '@' && i + 1 < chars.Length && chars[i + 1] == '"')
            {
                i = BlankVerbatimString(chars, i + 1);
                continue;
            }
            if (c == '$' && i + 1 < chars.Length && chars[i + 1] == '"')
            {
                i = BlankRegularString(chars, i + 1);
                continue;
            }
            if (c == '"')
            {
                i = BlankRegularString(chars, i);
                continue;
            }
            if (c == '\'')
            {
                i = BlankCharLiteral(chars, i);
                continue;
            }
            i++;
        }

        return chars;
    }

    private static int BlankRegularString(char[] chars, int start)
    {
        var i = start;
        while (i < chars.Length)
        {
            var c = chars[i];
            if (c == '\\' && i + 1 < chars.Length)
            {
                chars[i] = ' ';
                chars[i + 1] = ' ';
                i += 2;
                continue;
            }
            chars[i] = ' ';
            if (c == '"')
            {
                return i + 1;
            }
            i++;
        }
        return i;
    }

    private static int BlankVerbatimString(char[] chars, int start)
    {
        var i = start;
        while (i < chars.Length)
        {
            if (chars[i] == '"')
            {
                chars[i] = ' ';
                if (i + 1 < chars.Length && chars[i + 1] == '"')
                {
                    chars[i + 1] = ' ';
                    i += 2;
                    continue;
                }
                return i + 1;
            }
            if (chars[i] != '\n')
            {
                chars[i] = ' ';
            }
            i++;
        }
        return i;
    }

    private static int BlankCharLiteral(char[] chars, int start)
    {
        var i = start;
        while (i < chars.Length)
        {
            var c = chars[i];
            if (c == '\\' && i + 1 < chars.Length)
            {
                chars[i] = ' ';
                chars[i + 1] = ' ';
                i += 2;
                continue;
            }
            chars[i] = ' ';
            if (c == '\'')
            {
                return i + 1;
            }
            i++;
        }
        return i;
    }

    private static int LineOf(string source, int index)
    {
        var line = 1;
        for (var i = 0; i < index && i < source.Length; i++)
        {
            if (source[i] == '\n')
            {
                line++;
            }
        }
        return line;
    }

    private static ConstructorInfo[] Constructors(Type type)
        => type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

    /// <summary>模块程序集（裁剪后返回 null，门禁退化为通过）</summary>
    private static Assembly? WorkflowModuleAssembly()
        => DependencyTests.ModuleAssemblies.FirstOrDefault(
            a => string.Equals(a.GetName().Name, "MudAdmin.Modules." + ModuleName + ".Core", StringComparison.Ordinal));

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
