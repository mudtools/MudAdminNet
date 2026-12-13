namespace MudAdmin.ArchTests;

/// <summary>
/// 单一实现门禁（docs/PRD/后端冗余死代码与逻辑冲突治理方案.md §7.1）：
/// 把"只允许一处实现"的约定固化为可执行规则，防止第二套写法在评审后重新长出来。
/// 每条规则都带金丝雀断言：先证明扫描函数能命中合成字符串，避免路径/过滤写错导致门禁永远绿。
/// 扫描范围为生产代码（framework / modules / hosts / tools），测试工程与构建产物不在其中。
/// </summary>
public class SingleImplementationArchitectureTests
{
    [Fact]
    public void Quartz存储配置只允许出现在配置器()
    {
        const string needle = "UsePersistentStore";
        const string allowed = "framework/MudAdmin.Platform.Scheduling/Composition/QuartzStoreConfigurator.cs";

        // 金丝雀：扫描函数必须能命中合成调用
        Assert.Equal(1, CountOccurrences("q.UsePersistentStore(store => { });", needle));
        // 白名单必须真实生效（否则规则等于没写）
        Assert.True(CountOccurrences(ReadSource(allowed), needle) > 0, $"{allowed} 未命中 {needle}，白名单已失效");

        AssertNoOffenders(needle, [allowed],
            "Quartz 存储配置必须走 QuartzStoreConfigurator，禁止在镜像/宿主侧复制方言 switch");
    }

    [Fact]
    public void 超管判定只允许两份声明()
    {
        // 只匹配属性声明，避免把 IsSuperAdminKey 方法或 ResourceAccessDescriptor 的参数命中
        const string needle = "public bool IsSuperAdmin =>";
        string[] allowed =
        [
            "framework/MudAdmin.Api.Contracts/Models/LoginUser.cs",
            "framework/MudAdmin.Domain/System/SysRole.cs"
        ];

        Assert.Equal(1, CountOccurrences("public bool IsSuperAdmin => RoleId == 1;", needle));
        foreach (var path in allowed)
        {
            Assert.True(CountOccurrences(ReadSource(path), needle) > 0, $"{path} 未命中 {needle}，白名单已失效");
        }

        AssertNoOffenders(needle, allowed,
            "超级管理员判定唯一来源为 LoginUser.IsSuperAdmin；SysRole.IsSuperAdmin 只用于内置角色保护");
    }

    [Fact]
    public void 文档标签过滤只允许出现在可见性组合器()
    {
        const string needle = "tagIds.Contains(a.TagId)";
        const string allowed = "modules/DocumentLibrary/Core/ReadModels/DocumentVisibilityQuery.cs";

        Assert.Equal(1, CountOccurrences("select.Where(a => tagIds.Contains(a.TagId))", needle));
        Assert.True(CountOccurrences(ReadSource(allowed), needle) > 0, $"{allowed} 未命中 {needle}，白名单已失效");

        AssertNoOffenders(needle, [allowed],
            "文档标签交集过滤必须走 DocumentVisibilityQuery，禁止在列表/权限页各写一套");
    }

    [Fact]
    public void Token计数只允许走TokenCounter()
    {
        const string needle = "TiktokenTokenizer.CreateForModel";
        const string allowed = "framework/MudAdmin.Infrastructure.Abstractions/Text/TokenCounter.cs";

        Assert.Equal(1, CountOccurrences("return TiktokenTokenizer.CreateForModel(name);", needle));
        Assert.True(CountOccurrences(ReadSource(allowed), needle) > 0, $"{allowed} 未命中 {needle}，白名单已失效");

        AssertNoOffenders(needle, [allowed],
            "token 计数必须走 TokenCounter（用量估算与知识分块同一口径）");
    }

    [Fact]
    public void AI回复JSON提取只允许走提取器()
    {
        // 两处私有实现已整体删除，因此这里不允许任何声明；调用统一走 AiJsonReplyExtractor.Extract
        Assert.Equal(1, CountOccurrences("private static string? ExtractJson(string? content)", "ExtractJson"));

        AssertNoOffenders("ExtractJson(", [],
            "AI 回复 JSON 提取必须走 AiJsonReplyExtractor，禁止再写第二份括号扫描");
    }

    private static void AssertNoOffenders(string needle, string[] allowed, string message)
    {
        var offenders = FindOffenders(needle, allowed);
        Assert.True(offenders.Count == 0,
            message + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    private static List<string> FindOffenders(string needle, string[] allowed)
    {
        var backend = LocateBackendRoot();
        var allowedSet = allowed.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var offenders = new List<string>();

        foreach (var file in Directory.EnumerateFiles(backend, "*.cs", SearchOption.AllDirectories))
        {
            if (IsBuildOutput(file))
            {
                continue;
            }

            var relative = Path.GetRelativePath(backend, file).Replace('\\', '/');
            if (relative.StartsWith("tests/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (allowedSet.Contains(relative))
            {
                continue;
            }
            if (CountOccurrences(File.ReadAllText(file), needle) > 0)
            {
                offenders.Add(relative);
            }
        }

        return offenders;
    }

    private static string ReadSource(string relativePath)
        => File.ReadAllText(Path.Combine(LocateBackendRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar)));

    private static int CountOccurrences(string text, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    private static bool IsBuildOutput(string path)
    {
        var normalized = path.Replace('\\', '/');
        return normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>bin/Debug/net10.0/ 向上 5 级 = backend/（与其余 ArchTests 保持一致）</summary>
    private static string LocateBackendRoot()
        => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}
