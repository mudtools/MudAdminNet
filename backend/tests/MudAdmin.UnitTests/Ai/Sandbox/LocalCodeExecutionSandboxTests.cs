using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.AI.Sandbox;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Ai.Sandbox;

/// <summary>
/// 本地代码沙箱（FR-C.2/C.3）：参数校验、真实运行时执行、产物白名单与文本内联、
/// 超时终止、并发串行化、输出封顶。依赖 python/node 的用例在缺运行时时节流跳过。
/// </summary>
public sealed class LocalCodeExecutionSandboxTests
{
    [Theory]
    [InlineData("ruby")]
    [InlineData("")]
    public void 不支持的语言直接拒绝(string language)
    {
        using var sandbox = CreateSandbox();

        Assert.Throws<ArgumentException>(() => sandbox.ExecuteCodeAsync(language, "x", 1,
            CancellationToken.None).GetAwaiter().GetResult());
    }

    [Fact]
    public void 空脚本直接拒绝()
    {
        using var sandbox = CreateSandbox();

        Assert.Throws<ArgumentException>(() => sandbox.ExecuteCodeAsync("python", "   ", 1,
            CancellationToken.None).GetAwaiter().GetResult());
    }

    [SkippableFact]
    public async Task Python正常执行返回stdout与退出码()
    {
        Skip.If(!HasRuntime("python"), "当前环境未安装 python，运行时用例显式跳过");
        using var sandbox = CreateSandbox();

        var result = await sandbox.ExecuteCodeAsync("python",
            "print('hello-mudadmin')\nimport sys\nsys.exit(3)", 30);

        Assert.Contains("hello-mudadmin", result.Stdout);
        Assert.Equal(3, result.ExitCode);
        Assert.True(result.ExecutionTimeMs >= 0);
    }

    [SkippableFact]
    public async Task JavaScript正常执行()
    {
        Skip.If(!HasRuntime("node"), "当前环境未安装 node，运行时用例显式跳过");
        using var sandbox = CreateSandbox();

        var result = await sandbox.ExecuteCodeAsync("javascript", "console.log('js-ok')", 30);

        Assert.Contains("js-ok", result.Stdout);
        Assert.Equal(0, result.ExitCode);
    }

    [SkippableFact]
    public async Task 产物按白名单收集且文本类内联()
    {
        Skip.If(!HasRuntime("python"), "当前环境未安装 python，运行时用例显式跳过");
        using var sandbox = CreateSandbox();
        const string script = """
            open('data.json','w',encoding='utf-8').write('{"a":1}')
            open('notes.txt','w',encoding='utf-8').write('ignored')
            """;

        var result = await sandbox.ExecuteCodeAsync("python", script, 30);

        Assert.Equal(["data.json"], result.Artifacts);
        Assert.Contains("[artifact:data.json]", result.Stdout);
        Assert.Contains("\"a\":1", result.Stdout);
        Assert.DoesNotContain("ignored", result.Stdout);
    }

    [SkippableFact]
    public async Task 超时被终止并给出可读提示()
    {
        Skip.If(!HasRuntime("python"), "当前环境未安装 python，运行时用例显式跳过");
        using var sandbox = CreateSandbox(timeoutSeconds: 30);

        var result = await sandbox.ExecuteCodeAsync("python", "import time\ntime.sleep(5)", 1);

        Assert.Equal(124, result.ExitCode);
        Assert.Contains("执行超过 1 秒被强制终止", result.Stderr);
        Assert.Empty(result.Artifacts);
    }

    [SkippableFact]
    public async Task 并发上限为1时任务串行执行()
    {
        Skip.If(!HasRuntime("python"), "当前环境未安装 python，运行时用例显式跳过");
        using var sandbox = CreateSandbox(maxConcurrent: 1);
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        await Task.WhenAll(
            sandbox.ExecuteCodeAsync("python", "import time\ntime.sleep(0.6)", 30),
            sandbox.ExecuteCodeAsync("python", "import time\ntime.sleep(0.6)", 30));

        stopwatch.Stop();
        Assert.True(stopwatch.ElapsedMilliseconds >= 1_000,
            $"并发未生效：总耗时 {stopwatch.ElapsedMilliseconds}ms 小于两个任务之和");
    }

    [SkippableFact]
    public async Task 单路输出超过上限被截断并标注()
    {
        Skip.If(!HasRuntime("python"), "当前环境未安装 python，运行时用例显式跳过");
        using var sandbox = CreateSandbox();

        var result = await sandbox.ExecuteCodeAsync("python",
            "print('x' * 70_000)", 30);

        Assert.True(result.Stdout.Length > LocalCodeExecutionSandbox.MaxOutputChars);
        Assert.EndsWith($"[输出超过 {LocalCodeExecutionSandbox.MaxOutputChars} 字符已截断]", result.Stdout);
    }

    [Fact]
    public async Task 未安装运行时时返回可读不可用结果()
    {
        var originalPath = Environment.GetEnvironmentVariable("PATH");
        try
        {
            Environment.SetEnvironmentVariable("PATH", "");
            using var sandbox = CreateSandbox();

            var result = await sandbox.ExecuteCodeAsync("python", "print(1)", 5);

            Assert.Equal(127, result.ExitCode);
            Assert.Contains("未安装 python 运行时", result.Stderr);
            Assert.False(await sandbox.HealthCheckAsync());
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", originalPath);
        }
    }

    // 构造与辅助

    private static LocalCodeExecutionSandbox CreateSandbox(int timeoutSeconds = 30, int maxConcurrent = 1)
    {
        var options = Substitute.For<IOptionsMonitor<AiSandboxOptions>>();
        options.CurrentValue.Returns(new AiSandboxOptions
        {
            Enabled = true,
            Provider = "local",
            TimeoutSeconds = timeoutSeconds,
            MaxConcurrent = maxConcurrent
        });

        return new LocalCodeExecutionSandbox(options, NullLogger<LocalCodeExecutionSandbox>.Instance);
    }

    private static bool HasRuntime(string command)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
        {
            return File.Exists(command);
        }

        foreach (var directory in path.Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                continue;
            }

            var extensions = OperatingSystem.IsWindows()
                ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT;.COM")
                    .Split(';', StringSplitOptions.RemoveEmptyEntries)
                : [string.Empty];
            foreach (var extension in extensions)
            {
                if (File.Exists(Path.Combine(directory, command + extension)))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
