namespace MudAdmin.ArchTests;

/// <summary>
/// 种子数据交付形态门禁（docs/需求说明-01-系统基础设施.md）：
/// 种子只允许以 C# 类实例声明（核心 <c>InstallSeedData</c>、模块 <c>IInstallSeedContributor</c>），
/// 由 FreeSql 按方言落库；任何可执行种子 SQL 都会引入双源漂移与方言不兼容，禁止再次提交。
/// </summary>
public sealed class SeedDataArchitectureTests
{
    private static readonly string[] AllowedSqlDirectories = ["/db/quartz/"];

    [Fact]
    public void 仓库不得交付种子SQL脚本()
    {
        var root = FindRepositoryRoot();
        var seedDirectory = Path.Combine(root, "db", "seeds");
        Assert.False(Directory.Exists(seedDirectory),
            $"db/seeds 目录已废弃：种子必须改为 C# 类实例声明（{seedDirectory}）");

        var dbDirectory = Path.Combine(root, "db");
        Assert.True(Directory.Exists(dbDirectory), $"db 目录不存在，仓库根锚点断裂（{dbDirectory}）");

        var straySql = Directory.EnumerateFiles(dbDirectory, "*.sql", SearchOption.AllDirectories)
            .Select(path => path.Replace('\\', '/'))
            .Where(path => !AllowedSqlDirectories.Any(allowed =>
                path.Contains(allowed, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToList();

        Assert.True(straySql.Count == 0,
            "db 目录下只允许 db/quartz 的结构 DDL；种子脚本必须迁入代码：\n  " + string.Join("\n  ", straySql));
    }

    /// <summary>统一以 ArchScan 的 slnx 锚点定位仓库根。</summary>
    private static string FindRepositoryRoot() => ArchScan.RepositoryRoot;
}
