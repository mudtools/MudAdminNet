using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Commands;

/// <summary>
/// 编译设置更新：库级图谱/本体/Claim/编译总开关覆盖（<c>null</c> = 回落全局默认）。
/// 输入开关实际变化时在同一事务内整库强制重编；关闭总开关时批量跳过该库 pending 任务。
/// </summary>
public sealed record UpdateAiKnowledgeCompileSettingsCommand(
    long KnowledgeId,
    int Version,
    bool? GraphEnabled,
    bool? OntologyEnabled,
    bool? ClaimsEnabled = null,
    bool? CompileEnabled = null)
    : ICommand<AiKnowledgeCompileSettingsVo>;

public sealed class UpdateAiKnowledgeCompileSettingsCommandHandler(
    IAiKnowledgeStore store,
    IAiKnowledgeCompileStore compileStore,
    IAiKnowledgeCompileQueueStore queueStore,
    IAiKnowledgeAccessGuard accessGuard,
    IOptions<AiRagOptions> ragOptions,
    TimeProvider timeProvider)
    : ICommandHandler<UpdateAiKnowledgeCompileSettingsCommand, AiKnowledgeCompileSettingsVo>
{
    public async ValueTask<AiKnowledgeCompileSettingsVo> Handle(UpdateAiKnowledgeCompileSettingsCommand command,
        CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(command.KnowledgeId, AiKnowledgeResourceAccess.EditBit, cancellationToken);
        var entity = await store.GetAsync(command.KnowledgeId, cancellationToken)
                     ?? throw new ServiceException("知识库不存在");
        entity.MarkExpectedVersion(command.Version);
        var compileChanged = entity.ChangeCompileEnabled(command.CompileEnabled);
        var graphChanged = entity.ChangeGraphEnabled(command.GraphEnabled);
        var ontologyChanged = entity.ChangeOntologyEnabled(command.OntologyEnabled);
        var claimsChanged = entity.ChangeClaimsEnabled(command.ClaimsEnabled);
        // 强 CAS 与其他编辑主链一致：即使开关无变化也按客户端提交版本落库校验，
        // 否则陈旧表单在「内容恰好相同」时会静默成功，绕开乐观锁语义。
        if (!await store.UpdateAsync(entity, requiresReindex: false, timeProvider.GetUtcNow().UtcDateTime,
                cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }

        var compile = ragOptions.Value.Compile;
        var effectiveCompile = entity.CompileEnabled ?? compile.Enabled;
        if (compileChanged || graphChanged || ontologyChanged || claimsChanged)
        {
            if (!effectiveCompile)
            {
                // 关闭总开关：同事务把未执行的任务收口为 skipped，避免无人消费的悬挂 pending。
                await compileStore.SkipPendingAsync(command.KnowledgeId,
                    AiKnowledgeCompileErrorCodes.CompileDisabled, "知识编译已关闭", cancellationToken);
            }
            else
            {
                await EnqueueForceAllAsync(command.KnowledgeId, cancellationToken);
            }
        }

        return new AiKnowledgeCompileSettingsVo(command.KnowledgeId,
            entity.GraphEnabled ?? compile.GraphEnabled,
            entity.OntologyEnabled ?? compile.OntologyEnabled,
            entity.Version ?? command.Version,
            entity.ClaimsEnabled ?? compile.Claims.Enabled,
            effectiveCompile,
            entity.CompileEnabled is not null,
            entity.GraphEnabled is not null,
            entity.OntologyEnabled is not null,
            entity.ClaimsEnabled is not null,
            compile.Enabled,
            compile.GraphEnabled,
            compile.OntologyEnabled,
            compile.Claims.Enabled);
    }

    /// <summary>整库强制重编：非 force 会被既有 Ready/digest 复用挡掉。</summary>
    private async Task EnqueueForceAllAsync(long knowledgeId, CancellationToken cancellationToken)
    {
        var targets = await queueStore.ListReadyTargetsAsync(knowledgeId, cancellationToken);
        if (targets.Count == 0)
        {
            return;
        }
        await queueStore.RequestManyAsync(targets
            .Select(target => new CompileEnqueueIntent(knowledgeId, target.DocumentId, target.IndexGeneration,
                Force: true, Priority: AiKnowledgeCompileState.ManualPriority,
                Source: CompileEnqueueIntent.SourceManual))
            .ToList(), cancellationToken);
    }
}
