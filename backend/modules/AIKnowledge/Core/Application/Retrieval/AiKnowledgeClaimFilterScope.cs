using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// Claim Filter 库级门禁（FR-E.3）：只要本轮引用涉及的任一知识库显式开启即启用。
/// <para>库级声明为查询期策略：null=未声明，不参与启用判定；模块未装配时框架侧集合为空，恒不启用。</para>
/// </summary>
public sealed partial class AiKnowledgeClaimFilterScope(
    IAiKnowledgeRetrievalReadStore readStore,
    ILogger<AiKnowledgeClaimFilterScope> logger) : IAiKnowledgeClaimFilterScope
{
    public async Task<bool> IsEnabledAsync(IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default)
    {
        var ids = knowledgeIds.Where(id => id > 0).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return false;
        }

        try
        {
            var settings = await readStore.ListRetrievalSettingsAsync(ids, ct).ConfigureAwait(false);
            return settings.Any(item => item.ClaimFilterEnabled == true);
        }
        catch (Exception ex)
        {
            Log.LogScopeResolutionFailed(logger, ex);
            return false;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Claim Filter 库级开关解析失败，本轮不启用")]
        public static partial void LogScopeResolutionFailed(ILogger logger, Exception exception);
    }
}
