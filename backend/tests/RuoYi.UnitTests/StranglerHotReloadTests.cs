using Microsoft.Extensions.Configuration;

using RuoYi.Gateway;

namespace RuoYi.UnitTests;

/// <summary>
/// 切流覆盖文件热更新测试（docs §7.2 回切演练）：
/// 验证 reloadOnChange 生效 —— 修改覆盖文件后 Snapshot 自动变化，无需重启网关。
/// </summary>
public class StranglerHotReloadTests : IDisposable
{
    private readonly string _dir;
    private readonly string _overridePath;

    public StranglerHotReloadTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "ruoyi-strangler-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _overridePath = Path.Combine(_dir, "strangler.override.json");
        File.WriteAllText(_overridePath, """
        {
          "Strangler": {
            "KillSwitch": false,
            "Modules": {
              "/demo": "DotNet"
            }
          }
        }
        """);
    }

    [Fact]
    public async Task 修改覆盖文件后快照应自动热更新()
    {
        var overrideFile = Path.GetFileName(_overridePath);
        var configuration = new ConfigurationBuilder()
            .SetBasePath(_dir)
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Strangler:OverrideFile"] = overrideFile,
                ["Strangler:JavaCluster"] = "http://java:8080/",
                ["Strangler:DotNetCluster"] = "http://dotnet:5000/",
                ["Strangler:DotNetEnabled"] = "true",
                ["Strangler:Modules:/auth"] = "DotNet"
            })
            .Build();

        // 让 StranglerRouter 以 _dir 为基准解析覆盖文件
        using var router = new StranglerRouter(configuration, _dir);

        Assert.False(router.Current.KillSwitch);
        Assert.Equal(TargetStack.DotNet, router.Current.Resolve("/demo/x"));
        Assert.Equal(TargetStack.DotNet, router.Current.Resolve("/auth/login"));

        // 运维侧改写覆盖文件：开启 KillSwitch + 移除 /demo 模块
        await File.WriteAllTextAsync(_overridePath, """
        {
          "Strangler": {
            "KillSwitch": true
          }
        }
        """);

        // 等待 FileSystemWatcher 触发（Reload 抖动容忍）
        await WaitUntilAsync(() => router.Current.KillSwitch, TimeSpan.FromSeconds(10));

        Assert.True(router.Current.KillSwitch);
        // KillSwitch 优先：全部回切 Java
        Assert.Equal(TargetStack.Java, router.Current.Resolve("/demo/x"));
        Assert.Equal(TargetStack.Java, router.Current.Resolve("/auth/login"));
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }
            await Task.Delay(150);
        }
        Assert.Fail($"等待热更新超时（{timeout.TotalSeconds}s）");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // 文件监听句柄未及时释放，忽略（临时目录由系统清理）
        }
    }
}
