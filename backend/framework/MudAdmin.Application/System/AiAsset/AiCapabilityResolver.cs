namespace MudAdmin.Application.System.AiAsset;

/// <summary>
/// 模块能力端口的唯一解析口径：零个实现视为"模块未启用"（返回 null，由各用例给出业务诊断），
/// 一个实现直接可用，多于一个实现说明装配重复且语义不明，直接快速失败。
/// </summary>
internal static class AiCapabilityResolver
{
    internal static T? SingleOrNone<T>(IEnumerable<T> items, string capability) where T : class
    {
        var matches = items.ToArray();
        if (matches.Length == 0)
        {
            return null;
        }
        if (matches.Length > 1)
        {
            throw new InvalidOperationException("AI 发布校验端口配置重复：" + capability);
        }
        return matches[0];
    }
}
