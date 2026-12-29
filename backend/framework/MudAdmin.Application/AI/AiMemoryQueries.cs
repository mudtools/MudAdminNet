using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.AI;

/// <summary>当前用户记忆分页（GET /ai/memory/list）；status 取值 all/active/expired/disabled，空=all。</summary>
public sealed record GetAiMemoryPageQuery(int PageNum, int PageSize, string? MemoryType, string? Keyword = null,
    string? Status = null) : IQuery<PageResult<AiMemoryItem>>;

/// <summary>当前用户记忆配额（GET /ai/memory/quota）：活跃条数 / 上限。</summary>
public sealed record GetAiMemoryQuotaQuery : IQuery<AiMemoryQuotaVo>;

