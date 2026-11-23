namespace MudAdmin.ArchTests;

/// <summary>
/// 种子数据交付形态门禁（docs/module-seed-refactor-plan.md §3.2 / §9 DoD-1）：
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
        if (!Directory.Exists(dbDirectory))
        {
            return;
        }

        var straySql = Directory.EnumerateFiles(dbDirectory, "*.sql", SearchOption.AllDirectories)
            .Select(path => path.Replace('\\', '/'))
            .Where(path => !AllowedSqlDirectories.Any(allowed =>
                path.Contains(allowed, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToList();

        Assert.True(straySql.Count == 0,
            "db 目录下只允许 db/quartz 的结构 DDL；种子脚本必须迁入代码：\n  " + string.Join("\n  ", straySql));
    }

    /// <summary>从测试输出目录向上查找仓库根（含 <c>backend/MudAdmin.slnx</c>）。</summary>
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
