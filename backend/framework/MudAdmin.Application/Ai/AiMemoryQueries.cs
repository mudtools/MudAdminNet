using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.Ai;

/// <summary>当前用户记忆分页（GET /ai/memory/list）</summary>
public sealed record GetAiMemoryPageQuery(int PageNum, int PageSize, string? MemoryType)
    : IQuery<PageResult<AiMemoryItem>>;

/// <summary>新增记忆（POST /ai/memory）；返回记忆主键。</summary>
public sealed record CreateAiMemoryCommand(AiMemoryCreateRequest Request) : ICommand<long>;

/// <summary>更正记忆（PUT /ai/memory/{id}）</summary>
public sealed record UpdateAiMemoryCommand(long Id, AiMemoryUpdateRequest Request) : ICommand<bool>;

/// <summary>遗忘记忆（DELETE /ai/memory/{id}）</summary>
public sealed record DeleteAiMemoryCommand(long Id) : ICommand<bool>;
