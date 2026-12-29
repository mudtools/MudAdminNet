using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Compile;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Commands;

/// <summary>
/// 编译设置更新：库级图谱/本体/Claim 覆盖（<c>null</c> = 回落全局默认）。
/// 开关实际变化时整库强制重编，避免"改了开关但产物不刷新"的半生效状态。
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
    IAiKnowledgeCompiler compiler,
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

        if (compileChanged || graphChanged || ontologyChanged || claimsChanged)
        {
            // 任一编译输入开关变更必须整库 force 重编：非 force 会被既有 Ready/digest 复用挡掉。
            await compiler.RecompileAsync(command.KnowledgeId, null, force: true, cancellationToken);
        }

        var compile = ragOptions.Value.Compile;
        return new AiKnowledgeCompileSettingsVo(command.KnowledgeId,
            entity.GraphEnabled ?? compile.GraphEnabled,
            entity.OntologyEnabled ?? compile.OntologyEnabled,
            entity.Version ?? command.Version,
            entity.ClaimsEnabled ?? compile.Claims.Enabled,
            entity.CompileEnabled ?? compile.Enabled,
            entity.CompileEnabled is not null,
            entity.GraphEnabled is not null,
            entity.OntologyEnabled is not null,
            entity.ClaimsEnabled is not null,
            compile.Enabled,
            compile.GraphEnabled,
            compile.OntologyEnabled,
            compile.Claims.Enabled);
    }
}
