using Microsoft.Extensions.Primitives;

namespace RuoYi.Gateway;

/// <summary>切流快照（不可变，供 YARP 构建路由与 /gateway/strangler 观测）</summary>
public sealed record StranglerSnapshot(
    bool KillSwitch,
    bool DotNetEnabled,
    string JavaCluster,
    string DotNetCluster,
    string? OverrideFile,
    string KillSwitchSource,
    IReadOnlyDictionary<string, TargetStack> Modules,
    IChangeToken ChangeToken)
{
    /// <summary>按路径解析目标栈（最长前缀匹配；未命中默认 Java）</summary>
    public TargetStack Resolve(string path)
    {
        if (KillSwitch || !DotNetEnabled)
        {
            return TargetStack.Java;
        }

        var normalized = Normalize(path);
        var best = Modules
            .Where(kv => normalized.Equals(kv.Key, StringComparison.OrdinalIgnoreCase)
                         || normalized.StartsWith(kv.Key + "/", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(kv => kv.Key.Length)
            .Select(kv => (TargetStack?)kv.Value)
            .FirstOrDefault();

        // 渐进切流：白名单式切量，未配置模块默认留在 Java
        return best ?? TargetStack.Java;
    }

    /// <summary>输出到 /gateway/strangler 的可读结构</summary>
    public object ToReport()
        => new
        {
            killSwitch = KillSwitch,
            // 生效来源：覆盖文件路径（运维放置）或 appsettings.json，用于回答"是谁覆盖了我的主配置"
            killSwitchSource = KillSwitchSource,
            dotNetEnabled = DotNetEnabled,
            java = JavaCluster,
            dotNet = DotNetCluster,
            overrideFile = OverrideFile,
            modules = Modules.OrderBy(kv => kv.Key).ToDictionary(kv => kv.Key, kv => kv.Value.ToString())
        };

    internal static string Normalize(string path)
    {
        var value = path.Trim();
        if (!value.StartsWith('/'))
        {
            value = "/" + value;
        }
        return value.Length > 1 ? value.TrimEnd('/') : value;
    }
}
