namespace MudAdmin.ArchTests;

/// <summary>
/// 操作日志管道顺序门禁：锁定宿主 Program.cs 中 OperLogMiddleware 的注册位置。
/// 必须晚于 ApiCrypto/XSS（采集明文与清洗后的参数）与静态文件（避免资源噪声），
/// 早于 Authentication/ClientIdCheck/Authorization/RateLimit/RepeatSubmit（采集这些链路上的失败）。
/// </summary>
public class OperLogPipelineOrderArchitectureTests
{
    [Fact]
    public void 操作日志中间件必须包裹认证授权限流防重链路()
    {
        var programPath = Path.Combine(FindRepositoryRoot(), "backend", "hosts", "MudAdmin.Api", "Program.cs");
        Assert.True(File.Exists(programPath), $"未找到宿主入口：{programPath}");
        var source = File.ReadAllText(programPath);

        var operLog = IndexOf(source, "UseMiddleware<OperLogMiddleware>()");
        var staticFiles = IndexOf(source, "app.UseStaticFiles(");
        var apiCrypto = IndexOf(source, "app.UseApiCrypto(");
        var xss = IndexOf(source, "app.UseMudAdminXss(");
        var authentication = IndexOf(source, "app.UseAuthentication(");
        var clientIdCheck = IndexOf(source, "app.UseMudAdminClientIdCheck(");
        var authorization = IndexOf(source, "app.UseAuthorization(");
        var rateLimit = IndexOf(source, "app.UseMudAdminRateLimit(");
        var repeatSubmit = IndexOf(source, "UseMiddleware<RepeatSubmitMiddleware>()");

        var earlier = new (string Name, int Index)[]
        {
            ("UseStaticFiles", staticFiles),
            ("UseApiCrypto", apiCrypto),
            ("UseMudAdminXss", xss)
        };
        var later = new (string Name, int Index)[]
        {
            ("UseAuthentication", authentication),
            ("UseMudAdminClientIdCheck", clientIdCheck),
            ("UseAuthorization", authorization),
            ("UseMudAdminRateLimit", rateLimit),
            ("RepeatSubmitMiddleware", repeatSubmit)
        };

        foreach (var (name, index) in earlier)
        {
            Assert.True(operLog > index, $"OperLogMiddleware 必须位于 {name} 之后（actual={operLog}, {name}={index}）");
        }

        foreach (var (name, index) in later)
        {
            Assert.True(operLog < index, $"OperLogMiddleware 必须位于 {name} 之前（actual={operLog}, {name}={index}）");
        }
    }

    private static int IndexOf(string source, string pattern)
    {
        var index = source.IndexOf(pattern, StringComparison.Ordinal);
        Assert.True(index >= 0, $"Program.cs 未找到管道标记：{pattern}");
        return index;
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "backend", "hosts"))
                && File.Exists(Path.Combine(current.FullName, "AGENTS.md")))
            {
                return current.FullName;
            }
            current = current.Parent;
        }

        throw new InvalidOperationException("未找到仓库根目录（缺少 AGENTS.md 与 backend/hosts）");
    }
}
