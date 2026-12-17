using Mediator;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Commands;

public sealed record ClaimVectorOutboxCommand(string OwnerId) : ICommand<AiVectorOutboxWork?>, ITransactionalCommand;

public sealed class ClaimVectorOutboxCommandHandler(
    IAiKnowledgeVectorOutboxStore outboxStore,
    IOptions<AiRagOptions> options,
    TimeProvider timeProvider) : ICommandHandler<ClaimVectorOutboxCommand, AiVectorOutboxWork?>
{
    public async ValueTask<AiVectorOutboxWork?> Handle(ClaimVectorOutboxCommand command,
        CancellationToken cancellationToken)
        => await outboxStore.ClaimVectorOutboxAsync(command.OwnerId, timeProvider.GetUtcNow().UtcDateTime,
            TimeSpan.FromMinutes(Math.Clamp(options.Value.VectorSyncLeaseMinutes, 1, 60)), cancellationToken);
}

public sealed record MarkVectorUpsertedCommand(long OutboxId, int Version, string OwnerId, DateTime LeaseUntil)
    : ICommand<bool>, ITransactionalCommand;

public sealed class MarkVectorUpsertedCommandHandler(IAiKnowledgeVectorOutboxStore outboxStore)
    : ICommandHandler<MarkVectorUpsertedCommand, bool>
{
    public async ValueTask<bool> Handle(MarkVectorUpsertedCommand command, CancellationToken cancellationToken)
    {
        await outboxStore.MarkVectorUpsertedAsync(command.OutboxId, command.Version, command.OwnerId,
            command.LeaseUntil, cancellationToken);
        return true;
    }
}

public sealed record PublishVectorOutboxCommand(long OutboxId, int Version, string OwnerId, DateTime LeaseUntil)
    : ICommand<bool>, ITransactionalCommand;

public sealed class PublishVectorOutboxCommandHandler(
    IAiKnowledgeVectorOutboxStore outboxStore,
    IOptions<AiRagOptions> options,
    TimeProvider timeProvider) : ICommandHandler<PublishVectorOutboxCommand, bool>
{
    public async ValueTask<bool> Handle(PublishVectorOutboxCommand command, CancellationToken cancellationToken)
    {
        await outboxStore.PublishVectorOutboxAsync(command.OutboxId, command.Version, command.OwnerId,
            command.LeaseUntil, timeProvider.GetUtcNow().UtcDateTime,
            TimeSpan.FromMinutes(Math.Clamp(options.Value.VectorDeleteRetentionMinutes, 1, 7 * 24 * 60)),
            cancellationToken);
        return true;
    }
}

public sealed record FailVectorOutboxCommand(long OutboxId, int Version, string OwnerId, DateTime LeaseUntil,
    string Error) : ICommand<bool>, ITransactionalCommand;

public sealed class FailVectorOutboxCommandHandler(
    IAiKnowledgeVectorOutboxStore outboxStore,
    IOptions<AiRagOptions> options,
    TimeProvider timeProvider) : ICommandHandler<FailVectorOutboxCommand, bool>
{
    public async ValueTask<bool> Handle(FailVectorOutboxCommand command, CancellationToken cancellationToken)
    {
        await outboxStore.FailVectorOutboxAsync(command.OutboxId, command.Version, command.OwnerId,
            command.LeaseUntil, command.Error,
            timeProvider.GetUtcNow().UtcDateTime.AddSeconds(Math.Clamp(options.Value.VectorSyncRetrySeconds, 1, 3_600)),
            cancellationToken);
        return true;
    }
}

public sealed record ClaimVectorDeleteCommand(string OwnerId) : ICommand<AiVectorDeleteWork?>, ITransactionalCommand;

public sealed class ClaimVectorDeleteCommandHandler(
    IAiKnowledgeVectorOutboxStore outboxStore,
    IOptions<AiRagOptions> options,
    TimeProvider timeProvider) : ICommandHandler<ClaimVectorDeleteCommand, AiVectorDeleteWork?>
{
    public async ValueTask<AiVectorDeleteWork?> Handle(ClaimVectorDeleteCommand command,
        CancellationToken cancellationToken)
        => await outboxStore.ClaimVectorDeleteAsync(command.OwnerId, timeProvider.GetUtcNow().UtcDateTime,
            TimeSpan.FromMinutes(Math.Clamp(options.Value.VectorSyncLeaseMinutes, 1, 60)), cancellationToken);
}

public sealed record MarkVectorDeleteCleanedCommand(long DeleteId, int Version, string OwnerId, DateTime LeaseUntil)
    : ICommand<bool>, ITransactionalCommand;

public sealed class MarkVectorDeleteCleanedCommandHandler(
    IAiKnowledgeVectorOutboxStore outboxStore,
    IOptions<AiRagOptions> options,
    TimeProvider timeProvider) : ICommandHandler<MarkVectorDeleteCleanedCommand, bool>
{
    public async ValueTask<bool> Handle(MarkVectorDeleteCleanedCommand command, CancellationToken cancellationToken)
    {
        await outboxStore.MarkVectorDeleteCleanedAsync(command.DeleteId, command.Version, command.OwnerId,
            command.LeaseUntil, timeProvider.GetUtcNow().UtcDateTime,
            TimeSpan.FromMinutes(Math.Clamp(options.Value.VectorDeleteRetentionMinutes, 1, 7 * 24 * 60)),
            cancellationToken);
        return true;
    }
}

public sealed record FailVectorDeleteCommand(long DeleteId, int Version, string OwnerId, DateTime LeaseUntil,
    string Error) : ICommand<bool>, ITransactionalCommand;

public sealed class FailVectorDeleteCommandHandler(
    IAiKnowledgeVectorOutboxStore outboxStore,
    IOptions<AiRagOptions> options,
    TimeProvider timeProvider) : ICommandHandler<FailVectorDeleteCommand, bool>
{
    /// <summary>返回是否已转入死信（调用方据此发告警）。</summary>
    public async ValueTask<bool> Handle(FailVectorDeleteCommand command, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        return await outboxStore.FailVectorDeleteAsync(command.DeleteId, command.Version, command.OwnerId,
            command.LeaseUntil, command.Error,
            now.AddSeconds(Math.Clamp(options.Value.VectorSyncRetrySeconds, 1, 3_600)),
            now, AiKnowledgeVectorDelete.MaxDeleteFailures, cancellationToken);
    }
}

public sealed record ResetAiKnowledgeVectorDeleteDeadLetterCommand(long KnowledgeId, long DeleteId) : ICommand<bool>,
    ITransactionalCommand;

public sealed class ResetAiKnowledgeVectorDeleteDeadLetterCommandHandler(IAiKnowledgeVectorOutboxStore outboxStore)
    : ICommandHandler<ResetAiKnowledgeVectorDeleteDeadLetterCommand, bool>
{
    public async ValueTask<bool> Handle(ResetAiKnowledgeVectorDeleteDeadLetterCommand command,
        CancellationToken cancellationToken)
    {
        await outboxStore.ResetVectorDeleteDeadLetterAsync(command.KnowledgeId, command.DeleteId, cancellationToken);
        return true;
    }
}
