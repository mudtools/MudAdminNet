using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Ai;

/// <summary>
/// 「我的额度」读模型：同一台解析器给出生效上限与来源，再叠加当日已用量。
/// 计数走 <see cref="IAiUsageStore"/>（Redis 优先、DB 兜底），与对话预扣口径共用一处，避免两处对账不一致。
/// </summary>
public sealed class GetMyAiQuotaQueryHandler(
    IAiQuotaResolver resolver,
    IAiUsageStore usageStore) : IQueryHandler<GetMyAiQuotaQuery, AiMyQuotaVo>
{
    public async ValueTask<AiMyQuotaVo> Handle(GetMyAiQuotaQuery query, CancellationToken cancellationToken)
    {
        var subject = new AiQuotaSubject(query.UserId, query.DeptId, query.RoleIds);
        var limit = await resolver.ResolveAsync(subject, query.ModelKey, false, cancellationToken);
        var usedCalls = await usageStore.CountTodayAsync(query.UserId, query.ModelKey, cancellationToken);
        var usedTokens = await usageStore.SumTodayTokensAsync(query.UserId, query.ModelKey, cancellationToken);

        return new AiMyQuotaVo(
            query.ModelKey,
            limit.CallLimit,
            limit.TokenLimit,
            usedCalls,
            usedTokens,
            Math.Max(0, limit.CallLimit - usedCalls),
            Math.Max(0, limit.TokenLimit - usedTokens),
            limit.SourceCode,
            limit.SourceName);
    }
}
