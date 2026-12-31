using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;

namespace MudAdmin.Application.AI.Automation;

/// <summary>
/// 自动运行写工具白名单候选策略：保存侧校验与表单候选项共用同一集合，
/// 避免两处各自过滤未注册/非写类/记忆写入类工具造成漂移。
/// </summary>
public static class AiAgentRunToolPolicy
{
    /// <summary>列出允许进入自动运行写工具白名单的工具（已注册 ∩ 写类 ∩ 非记忆写入类），按工具键排序</summary>
    public static async Task<IReadOnlyList<AiToolDescriptor>> AllowedWriteToolsAsync(IAiToolCatalog? catalog,
        CancellationToken ct = default)
    {
        if (catalog is null)
        {
            return [];
        }

        var registered = await catalog.ListAsync(ct);
        return registered
            .Where(static item => item.WritesData
                                  && !AiAgentRunReservedTools.MemoryWriteToolNames.Contains(item.Name))
            .OrderBy(static item => item.ToolKey, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>允许的工具键集合（保存侧白名单校验用）</summary>
    public static async Task<HashSet<string>> AllowedWriteToolKeysAsync(IAiToolCatalog? catalog,
        CancellationToken ct = default)
    {
        var tools = await AllowedWriteToolsAsync(catalog, ct);
        return tools.Select(static item => item.ToolKey).ToHashSet(StringComparer.Ordinal);
    }
}
