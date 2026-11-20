using Microsoft.Extensions.Configuration;

using RuoYi.Gateway;

namespace RuoYi.UnitTests;

/// <summary>
/// 绞杀者分流路由测试（docs §3.1/§7.2）：
/// 最长前缀匹配、KillSwitch 回切、.NET 未启用回切、未配置模块默认 Java。
/// </summary>
public class StranglerRouterTests
{
    private static StranglerRouter CreateRouter(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();
        return new StranglerRouter(configuration);
    }

    private static Dictionary<string, string?> BaseSettings()
        => new()
        {
            ["Strangler:JavaCluster"] = "http://java:8080/",
            ["Strangler:DotNetCluster"] = "http://dotnet:5000/",
            ["Strangler:DotNetEnabled"] = "true",
            ["Strangler:KillSwitch"] = "false",
            ["Strangler:Modules:/auth"] = "DotNet",
            ["Strangler:Modules:/system/user"] = "DotNet",
            ["Strangler:Modules:/system"] = "Java",
            ["Strangler:Modules:/demo"] = "DotNet"
        };

    [Fact]
    public void 最长前缀匹配应优先命中更具体的模块()
    {
        using var router = CreateRouter(BaseSettings());

        Assert.Equal(TargetStack.DotNet, router.Current.Resolve("/system/user/list"));
        Assert.Equal(TargetStack.Java, router.Current.Resolve("/system/dept/list"));
    }

    [Fact]
    public void 已切换模块应路由到_dotnet()
    {
        using var router = CreateRouter(BaseSettings());

        Assert.Equal(TargetStack.DotNet, router.Current.Resolve("/demo/testDemo/list"));
        Assert.Equal(TargetStack.DotNet, router.Current.Resolve("/auth/login"));
    }

    [Fact]
    public void KillSwitch_应全量回切_java()
    {
        var settings = BaseSettings();
        settings["Strangler:KillSwitch"] = "true";
        using var router = CreateRouter(settings);

        Assert.Equal(TargetStack.Java, router.Current.Resolve("/demo/testDemo/list"));
        Assert.Equal(TargetStack.Java, router.Current.Resolve("/auth/login"));
    }

    [Fact]
    public void DotNetEnabled_关闭时应全量回切_java()
    {
        var settings = BaseSettings();
        settings["Strangler:DotNetEnabled"] = "false";
        using var router = CreateRouter(settings);

        Assert.Equal(TargetStack.Java, router.Current.Resolve("/demo/testDemo/list"));
    }

    [Fact]
    public void 未配置模块应默认_java()
    {
        using var router = CreateRouter(BaseSettings());

        Assert.Equal(TargetStack.Java, router.Current.Resolve("/monitor/cache"));
    }

    [Fact]
    public void 前缀应做边界判定不误匹配部分路径()
    {
        using var router = CreateRouter(BaseSettings());

        // /demolition 不应命中 /demo 前缀规则
        Assert.Equal(TargetStack.Java, router.Current.Resolve("/demolition/x"));
    }
}
