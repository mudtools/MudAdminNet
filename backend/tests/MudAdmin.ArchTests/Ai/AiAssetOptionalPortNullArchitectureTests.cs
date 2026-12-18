using System.Text.RegularExpressions;

namespace MudAdmin.ArchTests;

/// <summary>
/// AI 资产可选端口 Null 兜底门禁：子智能体/技能关系存储与知识库授权端在生产代码中必须非空注入，
/// 未装配场景统一由 System/AiAsset 下的 Null 实现兜底；必须失败的场景由 Null 实现抛 ServiceException。
/// </summary>
public sealed class AiAssetOptionalPortNullArchitectureTests
{
    private const string SystemSliceDir = @"framework\MudAdmin.Application\System";
    private const string AiAssetDir = @"framework\MudAdmin.Application\System\AiAsset";

    private static readonly string[] OptionalPortTypes =
    [
        "IAiAgentSubAgentStore", "IAiAgentSkillStore", "IAiKnowledgeBindingAuthorizer"
    ];

    private static readonly Regex NullablePortPattern = new(
        @"\b(" + string.Join("|", OptionalPortTypes) + @")\s*\?",
        RegexOptions.Compiled);

    /// <summary>识别端口类型的变量声明（字段 / 局部量 / 构造参数 / 属性），供空分支检测按名收窄。</summary>
    private static readonly Regex PortDeclarationPattern = new(
        @"\b(" + string.Join("|", OptionalPortTypes) + @")\s+([A-Za-z_][A-Za-z0-9_]*)\s*[;=,){]",
        RegexOptions.Compiled);

    [Theory]
    [InlineData("private IAiAgentSubAgentStore? store;", true)]
    [InlineData("private IAiAgentSkillStore? store;", true)]
    [InlineData("private IAiKnowledgeBindingAuthorizer? authorizer;", true)]
    [InlineData("private IAiAgentSubAgentStore store;", false)]
    public void 可空标记判据能命中违规样本(string source, bool expected)
        => Assert.Equal(expected, NullablePortPattern.IsMatch(source));

    [Theory]
    [InlineData("private IAiAgentSubAgentStore store;", "if (store is null) return;", true)]
    [InlineData("private IAiAgentSkillStore renamed;", "if (renamed is not null) return;", true)]
    [InlineData("private IAiKnowledgeBindingAuthorizer authorizer;", "if (this.authorizer is null) return;", true)]
    [InlineData("private IAiAgentSubAgentStore store;", "if (other is null) return;", false)]
    [InlineData("private string store;", "if (store is null) return;", false)]
    public void 空分支判据按端口声明变量命中(string declaration, string branch, bool expected)
        => Assert.Equal(expected, FindNullBranches(declaration + branch).Any());

    [Fact]
    public void 用例层不得把可选端口声明为可空()
    {
        var root = LocateBackendRoot();
        var offenses = Directory.EnumerateFiles(Path.Combine(root, SystemSliceDir), "*.cs",
                SearchOption.AllDirectories)
            .Where(IsProductionSource)
            .Select(file => (file, source: File.ReadAllText(file)))
            .SelectMany(pair => NullablePortPattern.Matches(pair.source)
                .Select(match => $"{Path.GetFileName(pair.file)}: {match.Value}"))
            .OrderBy(text => text, StringComparer.Ordinal)
            .ToArray();

        Assert.True(offenses.Length == 0,
            "System 切片仍把可选端口声明为可空，请改用 Null 实现兜底：" + Environment.NewLine
            + string.Join(Environment.NewLine, offenses));
    }

    [Fact]
    public void 用例层不得保留可选端口缺失分支()
    {
        var root = LocateBackendRoot();
        var offenses = Directory.EnumerateFiles(Path.Combine(root, SystemSliceDir), "*.cs",
                SearchOption.AllDirectories)
            .Where(IsProductionSource)
            .Select(file => (file, source: File.ReadAllText(file)))
            .SelectMany(pair => FindNullBranches(pair.source)
                .Select(match => $"{Path.GetFileName(pair.file)}: {match}"))
            .OrderBy(text => text, StringComparer.Ordinal)
            .ToArray();

        Assert.True(offenses.Length == 0,
            "System 切片仍保留可选端口的 null 分支，未装配语义应由 Null 实现承载：" + Environment.NewLine
            + string.Join(Environment.NewLine, offenses));
    }

    [Fact]
    public void Null实现必须就位且授权端在必须失败场景抛业务异常()
    {
        var root = LocateBackendRoot();
        var dir = Path.Combine(root, AiAssetDir);
        Assert.True(Directory.Exists(dir), $"未找到 AI 资产口径目录：{dir}");

        foreach (var fileName in new[]
                 {
                     "NullAiAgentSubAgentStore.cs", "NullAiAgentSkillStore.cs",
                     "NullAiKnowledgeBindingAuthorizer.cs"
                 })
        {
            var path = Path.Combine(dir, fileName);
            Assert.True(File.Exists(path), $"缺少可选端口 Null 实现：{path}");
        }

        var authorizer = File.ReadAllText(Path.Combine(dir, "NullAiKnowledgeBindingAuthorizer.cs"));
        Assert.Contains("throw new ServiceException(", authorizer, StringComparison.Ordinal);
    }

    [Fact]
    public void 旧的可选端口解析器必须已删除()
    {
        var root = LocateBackendRoot();
        var stale = Directory.EnumerateFiles(Path.Combine(root, SystemSliceDir), "*.cs",
                SearchOption.AllDirectories)
            .Where(IsProductionSource)
            .Where(path => Path.GetFileName(path) == "AiAgentPublishOptionalPorts.cs")
            .ToArray();

        Assert.True(stale.Length == 0, "可选端口解析已收敛到 AiCapabilityResolver，旧文件应删除："
            + string.Join("; ", stale));
    }

    /// <summary>
    /// 先按端口类型声明收集变量名，再逐一检测其空引用分支；变量改名或换成属性都不能绕过门禁。
    /// </summary>
    private static IEnumerable<string> FindNullBranches(string source)
    {
        var names = PortDeclarationPattern.Matches(source)
            .Select(match => match.Groups[2].Value)
            .Distinct(StringComparer.Ordinal);
        foreach (var name in names)
        {
            var branch = new Regex(
                $@"if\s*\(\s*[\w.]*\b{name}\b\s+is\s+(not\s+)?null",
                RegexOptions.IgnoreCase);
            foreach (Match match in branch.Matches(source))
            {
                yield return match.Value;
            }
        }
    }

    private static string LocateBackendRoot()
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

    private static bool IsProductionSource(string path)
    {
        var normalized = path.Replace('\\', '/');
        return !normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
               && !normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase);
    }
}
