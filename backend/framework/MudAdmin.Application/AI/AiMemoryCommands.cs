using Mediator;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.AI.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Application.AI;

/// <summary>新增记忆（POST /ai/memory）；返回主键与是否合并到既有记忆。</summary>
public sealed record CreateAiMemoryCommand(AiMemoryCreateRequest Request) : ICommand<AiMemorySaveResult>, INonTransactionalCommand;

/// <summary>更正记忆（PUT /ai/memory/{id}）</summary>
public sealed record UpdateAiMemoryCommand(long Id, AiMemoryUpdateRequest Request) : ICommand<bool>, INonTransactionalCommand;

/// <summary>遗忘记忆（DELETE /ai/memory/{id}）</summary>
public sealed record DeleteAiMemoryCommand(long Id) : ICommand<bool>;

/// <summary>批量遗忘记忆（DELETE /ai/memory/batch）；返回实际删除条数。</summary>
public sealed record DeleteAiMemoriesCommand(IReadOnlyList<long> Ids) : ICommand<int>;

/// <summary>
/// 新增记忆：同一用户、同一智能体归属下同类型同关键词视为"近似重复"，走更新而非新增（保留原主键与创建审计）；
/// 有可用 Embedding 模型时同步写入向量，失败只退化为关键词召回。返回主键与是否合并。
/// </summary>
public sealed class CreateAiMemoryCommandHandler(
    IAiAgentMemoryStore store,
    IAiMemoryEmbeddingProvider embeddingProvider,
    IAiMemoryVectorSync vectorSync,
    IOptionsMonitor<AiOptions> options,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : ICommandHandler<CreateAiMemoryCommand, AiMemorySaveResult>
{
    public async ValueTask<AiMemorySaveResult> Handle(CreateAiMemoryCommand command, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new NotLoginException("未登录，无法保存记忆");
        var request = command.Request;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var content = SysAiAgentMemory.NormalizeContent(request.Content);
        AiMemoryLimits.EnsureContent(content, options.CurrentValue.Memory.MaxContentChars);
        var type = SysAiAgentMemory.NormalizeType(request.MemoryType);
        var keywords = SysAiAgentMemory.NormalizeKeywords(request.Keywords);
        // 记忆写入的正文向量化按记忆场景记账
        var embedding = await embeddingProvider.TryEmbedAsync(content,
            new AiUsageContext(userId, AiUsageScenes.Memory), cancellationToken);

        var duplicate = await store.FindDuplicateAsync(userId, request.AgentId, type, keywords, now,
            cancellationToken);
        if (duplicate is not null)
        {
            duplicate.UpdateDetails(content, keywords, request.Importance, request.ExpireTime, now);
            duplicate.SetEmbedding(embedding);
            await store.UpdateAsync(duplicate, cancellationToken);
            vectorSync.ScheduleUpsert(duplicate.Id, userId, duplicate.AgentId, duplicate.Embedding);
            return new AiMemorySaveResult(duplicate.Id, true);
        }

        var maxItems = Math.Max(1, options.CurrentValue.Memory.MaxItemsPerUser);
        if (await store.CountActiveAsync(userId, now, cancellationToken) >= maxItems)
        {
            throw new ServiceException($"记忆条数已达上限（{maxItems} 条），请先删除不再需要的记忆");
        }

        var memory = SysAiAgentMemory.Create(userId, request.AgentId, type, content, keywords,
            request.Importance, request.ExpireTime, now);
        memory.SetEmbedding(embedding);
        await store.AddAsync(memory, cancellationToken);
        vectorSync.ScheduleUpsert(memory.Id, userId, memory.AgentId, memory.Embedding);
        return new AiMemorySaveResult(memory.Id, false);
    }
}

/// <summary>更正记忆：只允许本人记忆；类型不可改。</summary>
public sealed class UpdateAiMemoryCommandHandler(
    IAiAgentMemoryStore store,
    IAiMemoryEmbeddingProvider embeddingProvider,
    IAiMemoryVectorSync vectorSync,
    IOptionsMonitor<AiOptions> options,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : ICommandHandler<UpdateAiMemoryCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateAiMemoryCommand command, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new NotLoginException("未登录，无法更正记忆");
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var memory = await store.FindAsync(userId, command.Id, cancellationToken);
        if (memory is null)
        {
            return false;
        }

        AiMemoryLimits.EnsureContent(SysAiAgentMemory.NormalizeContent(command.Request.Content),
            options.CurrentValue.Memory.MaxContentChars);
        memory.UpdateDetails(command.Request.Content, command.Request.Keywords, command.Request.Importance,
            command.Request.ExpireTime, now);
        memory.SetEmbedding(await embeddingProvider.TryEmbedAsync(memory.Content,
            new AiUsageContext(userId, AiUsageScenes.Memory), cancellationToken));
        await store.UpdateAsync(memory, cancellationToken);
        vectorSync.ScheduleUpsert(memory.Id, userId, memory.AgentId, memory.Embedding);
        return true;
    }
}

/// <summary>记忆正文长度校验：部署调优上限只能收紧，不能突破实体列的 2000 字符硬上限。</summary>
internal static class AiMemoryLimits
{
    internal static void EnsureContent(string normalizedContent, int configuredMaxChars)
    {
        // 配置缺失/非正数回落实体硬上限；配置值只能收紧
        var limit = configuredMaxChars > 0
            ? Math.Min(configuredMaxChars, SysAiAgentMemory.MaxContentChars)
            : SysAiAgentMemory.MaxContentChars;
        if (normalizedContent.Length > limit)
        {
            throw new DomainException($"记忆内容不能超过 {limit} 个字符");
        }
    }
}

/// <summary>遗忘记忆：逻辑删除；越权与不存在同语义。</summary>
public sealed class DeleteAiMemoryCommandHandler(
    IAiAgentMemoryStore store,
    IAiMemoryVectorSync vectorSync,
    ICurrentUser currentUser) : ICommandHandler<DeleteAiMemoryCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteAiMemoryCommand command, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new NotLoginException("未登录，无法删除记忆");
        var deleted = await store.DeleteAsync(userId, command.Id, cancellationToken);
        if (deleted)
        {
            vectorSync.ScheduleDelete(command.Id);
        }
        return deleted;
    }
}

/// <summary>批量遗忘记忆：仅删除本人记忆，返回实际删除条数。</summary>
public sealed class DeleteAiMemoriesCommandHandler(
    IAiAgentMemoryStore store,
    IAiMemoryVectorSync vectorSync,
    ICurrentUser currentUser) : ICommandHandler<DeleteAiMemoriesCommand, int>
{
    public async ValueTask<int> Handle(DeleteAiMemoriesCommand command, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new NotLoginException("未登录，无法删除记忆");
        // 返回值即被删的本人主键：只有这批 ID 允许进向量删除队列
        var deletedIds = await store.DeleteManyAsync(userId, command.Ids, cancellationToken);
        foreach (var id in deletedIds)
        {
            vectorSync.ScheduleDelete(id);
        }
        return deletedIds.Count;
    }
}
