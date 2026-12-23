using System.Reflection;
using System.Text.RegularExpressions;

using MudAdmin.AI;

namespace MudAdmin.ArchTests;

/// <summary>
/// AI 对话编排架构门禁：入口构造收敛、禁止服务定位、单一实现点、MAF 类型围栏与旧入口清除。
/// 每条规则先用合成样本自证判据能命中，再扫描真实源码，避免空断言假绿。
/// </summary>
public sealed class AiChatArchitectureTests
{
    private const string TurnsNamespace = "MudAdmin.AI.Chat.Turns";

    [Fact]
    public void G_AI_1_编排类构造必须显式且参数受限()
    {
        var registered = RegisteredTurnsTypes();
        Assert.Contains("AiTurnEngine", registered.Keys);
        Assert.Contains("AiTurnPlanner", registered.Keys);
        Assert.Contains("AiResponseFinalizer", registered.Keys);
        Assert.Contains("AiChatUsageWriter", registered.Keys);

        var offenders = registered
            .SelectMany(pair => InspectConstructor(pair.Key, pair.Value,
                // 结束帧需要可测时钟，引擎已注入 TimeProvider，依赖上限 10 → 11
                pair.Value.Namespace == "MudAdmin.AI.Chat" ? 4 : 11))
            .ToList();

        Assert.True(offenders.Count == 0,
            "编排类构造必须无默认值、无可空引用参数且不超依赖上限：\n  " +
            string.Join("\n  ", offenders));
    }

    /// <summary>金丝雀：同一判据必须命中合成违规并接受合规样本。</summary>
    [Fact]
    public void G_AI_1_构造判据应命中合成违规并放行真实引擎()
    {
        Assert.NotEmpty(InspectConstructor(nameof(CanaryDefaultCtor), typeof(CanaryDefaultCtor), 10));
        Assert.NotEmpty(InspectConstructor(nameof(CanaryNullableCtor), typeof(CanaryNullableCtor), 10));
        Assert.NotEmpty(InspectConstructor(nameof(CanaryTooManyArgs), typeof(CanaryTooManyArgs), 1));

        var engine = typeof(AiServiceCollectionExtensions).Assembly.GetTypes()
            .First(type => type.Name == "AiTurnEngine");
        Assert.Empty(InspectConstructor("AiTurnEngine", engine, 11));
        Assert.Empty(InspectConstructor(nameof(CanaryCompliantCtor), typeof(CanaryCompliantCtor), 10));
    }

    [Fact]
    public void G_AI_2_Chat与Tools生产代码不得服务定位()
    {
        var files = SourceFiles(Path.Combine(AiRoot(), "Chat"))
            .Concat(SourceFiles(Path.Combine(AiRoot(), "Tools")))
            .ToList();
        Assert.NotEmpty(files);

        var offenders = files
            .SelectMany(file =>
            {
                var text = File.ReadAllText(file);
                return ServiceLocationTokens()
                    .Where(token => text.Contains(token, StringComparison.Ordinal))
                    .Select(token => $"{Path.GetFileName(file)} → {token}");
            })
            .ToList();

        Assert.True(offenders.Count == 0,
            "Chat/Tools 生产代码必须注入依赖，不得退回服务定位：\n  " +
            string.Join("\n  ", offenders));
    }

    /// <summary>金丝雀：服务定位判据必须命中合成样本。</summary>
    [Fact]
    public void G_AI_2_服务定位判据应命中全部合成样本()
    {
        var sample = "var sp = provider.GetRequiredService<IFoo>(); System.IServiceProvider x; GetService<IBar>();";
        Assert.Equal(3, ServiceLocationTokens().Count(sample.Contains));
    }

    [Fact]
    public void G_AI_3_写命令与关键调用必须单一实现点()
    {
        var turnsFiles = SourceFiles(Path.Combine(AiRoot(), "Chat", "Turns")).ToList();
        Assert.NotEmpty(turnsFiles);

        var commandOffenders = turnsFiles
            .Where(file => !IsNamed(file, "AiChatTurnRecorder.cs"))
            .Where(file => File.ReadAllText(file).Contains("AppendAiChatTurnCommand", StringComparison.Ordinal)
                        || File.ReadAllText(file).Contains("ResetAiChatContextCommand", StringComparison.Ordinal))
            .Select(file => Path.GetFileName(file))
            .ToList();
        Assert.True(commandOffenders.Count == 0,
            "写命令只能由轮次落库端口发出：\n  " + string.Join("\n  ", commandOffenders));

        var reserveOffenders = turnsFiles
            .Where(file => !IsNamed(file, "AiQuotaLedger.cs"))
            .Where(file => File.ReadAllText(file).Contains("quotaReserver.TryReserveAsync(", StringComparison.Ordinal))
            .Select(file => Path.GetFileName(file))
            .ToList();
        Assert.True(reserveOffenders.Count == 0,
            "配额预扣只能由账本发起：\n  " + string.Join("\n  ", reserveOffenders));

        Assert.Single(turnsFiles, file =>
            File.ReadAllText(file).Contains("recommender.RecommendAsync(", StringComparison.Ordinal));
        Assert.DoesNotContain(turnsFiles
                .Where(file => !IsNamed(file, "AiResponseFinalizer.cs"))
                .Where(file => File.ReadAllText(file).Contains("recommender.RecommendAsync(", StringComparison.Ordinal)),
            _ => true);

        Assert.DoesNotContain(turnsFiles
                .Where(file => !IsNamed(file, "AiResponseFinalizer.cs"))
                .Where(file => File.ReadAllText(file).Contains("binder.BindAsync(", StringComparison.Ordinal)),
            _ => true);

        var beginTurn = SourceFiles(AiRoot())
            .Sum(file => CountOccurrences(File.ReadAllText(file), "BeginTurn("));
        Assert.Equal(0, beginTurn);
    }

    /// <summary>金丝雀：单实现点判据必须命中合成样本并认得真实实现文件。</summary>
    [Fact]
    public void G_AI_3_单实现点判据应命中合成违规并认得真实文件()
    {
        // 记录端口是写命令的唯一合法归属，不得被本判据误报
        Assert.False(IsViolation(" AppendAiChatTurnCommand ", "AiChatTurnRecorder.cs"));
        Assert.True(IsViolation(" AppendAiChatTurnCommand ", "AiTurnEngine.cs"));
        Assert.True(IsViolation("var x = quotaReserver.TryReserveAsync(1);", "AiTurnEngine.cs"));
        Assert.True(IsViolation("recommender.RecommendAsync(request, ct)", "AiTurnEngine.cs"));
        Assert.True(IsViolation("binder.BindAsync(request, ct)", "AiTurnEngine.cs"));

        var recorder = turnsFiles().Single(file => IsNamed(file, "AiChatTurnRecorder.cs"));
        Assert.Contains("AppendAiChatTurnCommand", File.ReadAllText(recorder), StringComparison.Ordinal);
        Assert.Contains("ResetAiChatContextCommand", File.ReadAllText(recorder), StringComparison.Ordinal);
    }

    [Fact]
    public void G_AI_4_MAF类型只能出现在执行器与工厂()
    {
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            "AiModelTurnRunner.cs",
            "AiAgentFactory.cs",
        };
        var offenders = turnsFiles()
            .SelectMany(file => MafTypes()
                .Where(type => File.ReadAllText(file).Contains(type, StringComparison.Ordinal))
                .Select(type => $"{Path.GetFileName(file)} → {type}"))
            .Where(item => allowed.All(name => !item.StartsWith(name + " →", StringComparison.Ordinal)))
            .ToList();

        Assert.True(offenders.Count == 0,
            "MAF 响应类型必须封闭在执行器与工厂内：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>金丝雀：MAF 判据必须命中四类类型，且允许文件确实承载这些类型。</summary>
    [Fact]
    public void G_AI_4_MAF判据应命中全部类型且允许样本非空()
    {
        var runner = turnsFiles().Single(file => IsNamed(file, "AiModelTurnRunner.cs"));
        var factory = turnsFiles().Single(file => IsNamed(file, "AiAgentFactory.cs"));
        Assert.Contains("AgentResponseUpdate", File.ReadAllText(runner), StringComparison.Ordinal);
        Assert.Contains("ChatClientAgent", File.ReadAllText(factory), StringComparison.Ordinal);
        Assert.Equal(4, MafTypes().Count());
    }

    [Fact]
    public void G_AI_5_旧入口类名必须清除()
    {
        var roots = new[] { Path.Combine(Root(), "backend", "framework"), Path.Combine(Root(), "backend", "hosts") };
        var offenders = roots
            .SelectMany(SourceFiles)
            .SelectMany(file => OldEntryTokens()
                .Where(token => Regex.IsMatch(File.ReadAllText(file), token.pattern))
                .Select(token => $"{file[(Root().Length + 1)..]} → {token.Name}"))
            .ToList();

        Assert.True(offenders.Count == 0,
            "旧入口类名不得留在框架与宿主源码（含注释）：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>金丝雀：旧类名判据必须命中裸类名但不误伤 IAiSubAgentInvoker 端口。</summary>
    [Fact]
    public void G_AI_5_旧类名判据应命中裸名且放行端口名()
    {
        var (mafPattern, subAgentPattern) = OldPatterns();
        Assert.Matches(mafPattern, "class MafAiChatClient { }");
        Assert.Matches(subAgentPattern, "class AiSubAgentInvoker { }");
        Assert.DoesNotMatch("interface IAiSubAgentInvoker { }", subAgentPattern);
    }

    [Fact]
    public void G_AI_6_技能工具描述符必须显式要求授权()
    {
        var path = Path.Combine(AiRoot(), "Tools", "AiToolDescriptors.cs");
        Assert.True(File.Exists(path), "找不到 AiToolDescriptors.cs");
        var text = File.ReadAllText(path);

        foreach (var signature in new[]
                 {
                     "public static AiToolDescriptor Skill(",
                     "public static AiToolDescriptor SkillResource("
                 })
        {
            var body = MethodSegment(text, signature);
            Assert.Contains(signature, body, StringComparison.Ordinal);
            Assert.Contains("requiresGrant: true", body, StringComparison.Ordinal);
        }
    }

    /// <summary>金丝雀：requiresGrant 判据必须能区分 true / false，避免空断言假绿。</summary>
    [Fact]
    public void G_AI_6_授权判据应区分真假()
    {
        const string granted = "public static AiToolDescriptor Skill(string a, string b, string c)\n"
                               + "    => Create(b, \"技能\", key, c, requiresGrant: true);";
        const string anonymous = "public static AiToolDescriptor Skill(string a, string b, string c)\n"
                                 + "    => Create(b, \"技能\", key, c, requiresGrant: false);";

        Assert.Contains("requiresGrant: true", MethodSegment(granted, "public static AiToolDescriptor Skill("));
        Assert.DoesNotContain("requiresGrant: true",
            MethodSegment(anonymous, "public static AiToolDescriptor Skill("));
    }

    [Fact]
    public void G_AI_7_技能资源读取不得落盘()
    {
        var files = SourceFiles(Path.Combine(AiRoot(), "Tools", "Sources"))
            .Where(file => IsNamed(file, "SkillResourceToolSource.cs"))
            .ToList();
        Assert.NotEmpty(files);

        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            var offenders = DiskIoTokens()
                .Where(token => text.Contains(token, StringComparison.Ordinal))
                .Select(token => $"{Path.GetFileName(file)} → {token}")
                .ToList();
            Assert.True(offenders.Count == 0,
                "技能资源读取只应经 OSS 端口读字节进内存，不得落盘：\n  " +
                string.Join("\n  ", offenders));
            Assert.Contains("ReadZipAsync", text, StringComparison.Ordinal);
        }
    }

    /// <summary>金丝雀：落盘判据必须命中合成违规样本。</summary>
    [Fact]
    public void G_AI_7_落盘判据应命中合成样本()
    {
        var samples = new[]
        {
            "await File.WriteAllTextAsync(\"a.txt\", content);",
            "using var writer = new StreamWriter(path);",
            "Directory.CreateDirectory(\"cache\")"
        };
        Assert.All(samples, sample =>
            Assert.Contains(DiskIoTokens(), token => sample.Contains(token, StringComparison.Ordinal)));
    }

    private static IEnumerable<string> DiskIoTokens()
    {
        yield return "File.Write";
        yield return "File.Append";
        yield return "File.ReadAll";
        yield return "new FileStream";
        yield return "new StreamWriter";
        yield return "Directory.Create";
        yield return "Directory.Delete";
        yield return "WriteAllBytes";
    }

    /// <summary>提取方法签名起到下一个静态方法之前的片段（表达式体方法没有大括号可依赖）。</summary>
    private static string MethodSegment(string text, string signature)
    {
        var start = text.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"找不到方法签名：{signature}");
        var next = text.IndexOf("public static", start + signature.Length, StringComparison.Ordinal);
        return next < 0 ? text[start..] : text[start..next];
    }

    private static Dictionary<string, Type> RegisteredTurnsTypes()
    {
        var assembly = typeof(AiServiceCollectionExtensions).Assembly;
        var source = File.ReadAllText(Path.Combine(AiRoot(), "AiServiceCollectionExtensions.cs"));
        var names = new HashSet<string>(StringComparer.Ordinal);

        foreach (Match match in Regex.Matches(source, @"AddScoped<([A-Za-z0-9_]+)>\(\)"))
        {
            names.Add(match.Groups[1].Value);
        }

        foreach (Match match in Regex.Matches(source, @"AddScoped<[A-Za-z0-9_]+,\s*([A-Za-z0-9_]+)>"))
        {
            names.Add(match.Groups[1].Value);
        }

        var result = assembly.GetTypes()
            .Where(type => type.Namespace == TurnsNamespace && names.Contains(type.Name))
            .ToDictionary(type => type.Name, type => type, StringComparer.Ordinal);
        result["AiChatTurnService"] = assembly.GetTypes().Single(type => type.Name == "AiChatTurnService");
        return result;
    }

    private static IEnumerable<string> InspectConstructor(string name, Type type, int maxParameters)
    {
        var nullability = new NullabilityInfoContext();
        foreach (var constructor in type.GetConstructors(BindingFlags.Public | BindingFlags.Instance))
        {
            var parameters = constructor.GetParameters();
            if (parameters.Length > maxParameters)
            {
                yield return $"{name} 参数数 {parameters.Length} 超过上限 {maxParameters}";
            }

            foreach (var parameter in parameters)
            {
                if (parameter.HasDefaultValue)
                {
                    yield return $"{name}.{parameter.Name} 不得声明默认值";
                }

                if (Nullable.GetUnderlyingType(parameter.ParameterType) is not null)
                {
                    yield return $"{name}.{parameter.Name} 不得为可空值类型";
                    continue;
                }

                if (!parameter.ParameterType.IsValueType
                    && nullability.Create(parameter).ReadState == NullabilityState.Nullable)
                {
                    yield return $"{name}.{parameter.Name} 不得为可空引用类型";
                }
            }
        }
    }

    private static IEnumerable<string> ServiceLocationTokens()
    {
        yield return "IServiceProvider";
        yield return "GetRequiredService";
        yield return "GetService<";
    }

    private static bool IsViolation(string text, string fileName)
        => Violations(text, fileName).Any();

    private static IEnumerable<string> Violations(string text, string fileName)
    {
        if (!IsNamed(fileName, "AiChatTurnRecorder.cs")
            && (text.Contains("AppendAiChatTurnCommand", StringComparison.Ordinal)
                || text.Contains("ResetAiChatContextCommand", StringComparison.Ordinal)))
        {
            yield return "写命令越界";
        }

        if (!IsNamed(fileName, "AiQuotaLedger.cs")
            && text.Contains("quotaReserver.TryReserveAsync(", StringComparison.Ordinal))
        {
            yield return "配额预扣越界";
        }

        if (!IsNamed(fileName, "AiResponseFinalizer.cs")
            && text.Contains("recommender.RecommendAsync(", StringComparison.Ordinal))
        {
            yield return "推荐调用越界";
        }

        if (!IsNamed(fileName, "AiResponseFinalizer.cs")
            && text.Contains("binder.BindAsync(", StringComparison.Ordinal))
        {
            yield return "绑定调用越界";
        }
    }

    private static IEnumerable<string> MafTypes()
    {
        yield return "ChatClientAgent";
        yield return "AgentSession";
        yield return "AgentResponseUpdate";
        yield return "AgentResponse";
    }

    private static IEnumerable<(string Name, string pattern)> OldEntryTokens()
    {
        yield return ("MafAiChatClient", @"(?<![A-Za-z0-9_])MafAiChatClient(?![A-Za-z0-9_])");
        yield return ("AiSubAgentInvoker", @"(?<![A-Za-z0-9_])AiSubAgentInvoker(?![A-Za-z0-9_])");
    }

    private static (string Maf, string SubAgent) OldPatterns()
        => (@"(?<![A-Za-z0-9_])MafAiChatClient(?![A-Za-z0-9_])",
            @"(?<![A-Za-z0-9_])AiSubAgentInvoker(?![A-Za-z0-9_])");

    private static List<string> turnsFiles()
        => SourceFiles(Path.Combine(AiRoot(), "Chat", "Turns")).ToList();

    private static bool IsNamed(string file, string name)
        => string.Equals(Path.GetFileName(file), name, StringComparison.Ordinal);

    private static IEnumerable<string> SourceFiles(string root)
        => ArchScan.EnumerateFiles(root, "*.cs");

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

    private static string AiRoot() => Path.Combine(ArchScan.BackendRoot, "framework", "MudAdmin.AI");

    private static string Root() => ArchScan.RepositoryRoot;

    private sealed class CanaryDefaultCtor
    {
        public CanaryDefaultCtor(string value = "x")
        {
            _ = value;
        }
    }

    private sealed class CanaryNullableCtor
    {
        public CanaryNullableCtor(string? value)
        {
            _ = value;
        }
    }

    private sealed class CanaryTooManyArgs
    {
        public CanaryTooManyArgs(string a, string b)
        {
            _ = a;
            _ = b;
        }
    }

    private sealed class CanaryCompliantCtor
    {
        public CanaryCompliantCtor(string required, int count)
        {
            _ = required;
            _ = count;
        }
    }
}
