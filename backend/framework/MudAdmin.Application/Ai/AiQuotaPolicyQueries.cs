using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Application.Ai;

/// <summary>额度策略分页（GET /ai/quota/policy/page；含被引用数量）</summary>
public sealed record GetAiQuotaPolicyPageQuery(AiQuotaPolicyQueryFilter Query)
    : IQuery<PageResult<AiQuotaPolicyVo>>;

/// <summary>额度策略下拉（GET /ai/quota/policy/options；绑定表单用）</summary>
public sealed record GetAiQuotaPolicyOptionsQuery : IQuery<IReadOnlyList<AiQuotaPolicyOptionVo>>;

/// <summary>额度策略详情（GET /ai/quota/policy/{id}）</summary>
public sealed record GetAiQuotaPolicyQuery(long Id) : IQuery<AiQuotaPolicyVo?>;
