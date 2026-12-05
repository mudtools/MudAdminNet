using Mediator;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Application.Ai;

/// <summary>
/// 新增记忆：同一用户同类型同关键词视为"近似重复"，走更新而非新增（保留原主键与创建审计）；
/// 有可用 Embedding 模型时同步写入向量，失败只退化为关键词召回。
/// </summary>
public sealed class CreateAiMemoryCommandHandler(
    IAiAgentMemoryStore store,
    IAiMemoryEmbeddingProvider embeddingProvider,
    IOptionsMonitor<AiOptions> options,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : ICommandHandler<CreateAiMemoryCommand, long>
{
    public async ValueTask<long> Handle(CreateAiMemoryCommand command, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new NotLoginException("未登录，无法保存记忆");
        var request = command.Request;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var content = SysAiAgentMemory.NormalizeContent(request.Content);
        var type = SysAiAgentMemory.NormalizeType(request.MemoryType);
        var keywords = SysAiAgentMemory.NormalizeKeywords(request.Keywords);
        var embedding = await embeddingProvider.TryEmbedAsync(content, cancellationToken);

        var duplicate = await store.FindDuplicateAsync(userId, type, keywords, now, cancellationToken);
        if (duplicate is not null)
        {
            duplicate.UpdateDetails(content, keywords, request.Importance, request.ExpireTime);
            duplicate.SetEmbedding(embedding);
            await store.UpdateAsync(duplicate, cancellationToken);
            return duplicate.Id;
        }

        var maxItems = Math.Max(1, options.CurrentValue.Memory.MaxItemsPerUser);
        if (await store.CountActiveAsync(userId, now, cancellationToken) >= maxItems)
        {
            throw new ServiceException($"记忆条数已达上限（{maxItems} 条），请先删除不再需要的记忆");
        }

        var memory = SysAiAgentMemory.Create(userId, request.AgentId, type, content, keywords,
            request.Importance, request.ExpireTime);
        memory.SetEmbedding(embedding);
        await store.AddAsync(memory, cancellationToken);
        return memory.Id;
    }
}

/// <summary>更正记忆：只允许本人记忆；类型不可改。</summary>
public sealed class UpdateAiMemoryCommandHandler(
    IAiAgentMemoryStore store,
    IAiMemoryEmbeddingProvider embeddingProvider,
    ICurrentUser currentUser) : ICommandHandler<UpdateAiMemoryCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateAiMemoryCommand command, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new NotLoginException("未登录，无法更正记忆");
        var memory = await store.FindAsync(userId, command.Id, cancellationToken);
        if (memory is null)
        {
            return false;
        }

        memory.UpdateDetails(command.Request.Content, command.Request.Keywords, command.Request.Importance,
            command.Request.ExpireTime);
        memory.SetEmbedding(await embeddingProvider.TryEmbedAsync(memory.Content, cancellationToken));
        await store.UpdateAsync(memory, cancellationToken);
        return true;
    }
}

/// <summary>遗忘记忆：逻辑删除；越权与不存在同语义。</summary>
public sealed class DeleteAiMemoryCommandHandler(
    IAiAgentMemoryStore store,
    ICurrentUser currentUser) : ICommandHandler<DeleteAiMemoryCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteAiMemoryCommand command, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new NotLoginException("未登录，无法删除记忆");
        return await store.DeleteAsync(userId, command.Id, cancellationToken);
    }
}
