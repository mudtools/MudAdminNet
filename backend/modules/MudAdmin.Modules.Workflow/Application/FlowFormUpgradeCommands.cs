using System.Globalization;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>
/// 版本升级执行（POST /workflow/form/{id}/upgrade/apply）：
/// 有实例的定义复制新版本并改绑（旧版本/旧实例保持原表单），无实例的定义原地改绑；不自动发布。
/// </summary>
public sealed record ApplyFlowFormUpgradeCommand(long FormId, FlowFormUpgradeApplyBo Body)
    : ICommand<FlowFormUpgradeApplyVo>, ITransactionalCommand;

/// <summary>版本升级 Handler：先校验源/目标表单同编码且目标已发布，再逐定义复制或原地改绑</summary>
public sealed class ApplyFlowFormUpgradeCommandHandler(
    IFlowFormRepository forms,
    IFlowDefinitionRepository definitions)
    : ICommandHandler<ApplyFlowFormUpgradeCommand, FlowFormUpgradeApplyVo>
{
    public async ValueTask<FlowFormUpgradeApplyVo> Handle(ApplyFlowFormUpgradeCommand command,
        CancellationToken cancellationToken)
    {
        var source = await forms.GetAsync(command.FormId, cancellationToken) ?? throw new ServiceException("表单不存在");
        if (source.FormType != FlowForm.TypeInternal)
        {
            throw new ServiceException("外挂表单不支持版本升级");
        }

        var targetId = command.Body.TargetFormId ?? throw new ServiceException("请选择升级目标版本");
        if (targetId == source.Id)
        {
            throw new ServiceException("目标版本不能是当前表单");
        }
        var target = await forms.GetAsync(targetId, cancellationToken) ?? throw new ServiceException("目标表单不存在");
        if (target.FormType != FlowForm.TypeInternal || target.IsPublish != FlowForm.Published)
        {
            throw new ServiceException("目标表单必须是已发布的内置表单");
        }
        if (!string.Equals(target.FormCode, source.FormCode, StringComparison.Ordinal))
        {
            throw new ServiceException("目标表单与当前表单编码不一致，不能升级");
        }

        var references = await forms.GetReferencesAsync(source.Id, cancellationToken);
        if (references.Definitions.Count == 0)
        {
            throw new ServiceException("当前表单没有被流程定义引用，无需升级");
        }

        var counts = await definitions.CountInstancesAsync(
            references.Definitions.Select(item => item.DefinitionId).ToList(), cancellationToken);
        var oldFormPath = source.Id.ToString(CultureInfo.InvariantCulture);
        var newFormPath = target.Id.ToString(CultureInfo.InvariantCulture);
        var results = new List<FlowFormUpgradeResultVo>();
        foreach (var item in references.Definitions)
        {
            var definition = await definitions.GetAsync(item.DefinitionId, cancellationToken)
                             ?? throw new ServiceException(WorkflowMessages.DefinitionNotFound);
            var instanceCount = counts.GetValueOrDefault(item.DefinitionId);
            var mode = instanceCount > 0 ? FlowFormUpgradeStrategies.Copy : FlowFormUpgradeStrategies.InPlace;
            var bound = definition;
            if (mode == FlowFormUpgradeStrategies.Copy)
            {
                bound = await FlowDefinitionVersionCopy.CopyAsync(definitions, definition, cancellationToken);
            }
            await definitions.RebindFormIdAsync([bound.Id], oldFormPath, newFormPath, cancellationToken);
            results.Add(new FlowFormUpgradeResultVo
            {
                SourceDefinitionId = definition.Id,
                DefinitionId = bound.Id,
                FlowCode = bound.FlowCode,
                FlowName = bound.FlowName,
                Version = bound.Version,
                Mode = mode,
                InstanceCount = instanceCount,
                IsPublish = bound.IsPublish
            });
        }

        return new FlowFormUpgradeApplyVo { Results = results };
    }
}
