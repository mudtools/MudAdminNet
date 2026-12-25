using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.Ai;

/// <summary>当前用户记忆分页（GET /ai/memory/list）；status 取值 all/active/expired/disabled，空=all。</summary>
public sealed record GetAiMemoryPageQuery(int PageNum, int PageSize, string? MemoryType, string? Keyword = null,
    string? Status = null) : IQuery<PageResult<AiMemoryItem>>;

/// <summary>当前用户记忆配额（GET /ai/memory/quota）：活跃条数 / 上限。</summary>
public sealed record GetAiMemoryQuotaQuery : IQuery<AiMemoryQuotaVo>;

/// <summary>新增记忆（POST /ai/memory）；返回主键与是否合并到既有记忆。</summary>
public sealed record CreateAiMemoryCommand(AiMemoryCreateRequest Request) : ICommand<AiMemorySaveResult>, INonTransactionalCommand;

/// <summary>更正记忆（PUT /ai/memory/{id}）</summary>
public sealed record UpdateAiMemoryCommand(long Id, AiMemoryUpdateRequest Request) : ICommand<bool>, INonTransactionalCommand;

/// <summary>遗忘记忆（DELETE /ai/memory/{id}）</summary>
public sealed record DeleteAiMemoryCommand(long Id) : ICommand<bool>;

/// <summary>批量遗忘记忆（DELETE /ai/memory/batch）；返回实际删除条数。</summary>
public sealed record DeleteAiMemoriesCommand(IReadOnlyList<long> Ids) : ICommand<int>;
