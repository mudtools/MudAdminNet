namespace MudAdmin.Application.System.AiAgentPublish;

/// <summary>
/// 可选能力端口解析：零个实现返回 null（能力缺失），一个实现返回该实例，
/// 多于一个实现说明装配重复且语义不明，直接快速失败。
/// </summary>
internal static class AiAgentPublishOptionalPorts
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
