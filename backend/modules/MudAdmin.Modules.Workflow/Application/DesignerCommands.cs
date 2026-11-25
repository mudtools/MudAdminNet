using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>
/// 设计器保存流程定义（对应源 POST /workflow/designer/save-json → DefServiceImpl.saveDef）：
/// 结构校验 → 新增时生成版本；已存在时（非 onlyNodeSkip）更新定义并整体替换节点/跳转。
/// </summary>
public sealed record SaveDesignerDefinitionCommand(DefJson Definition, bool OnlyNodeSkip)
    : ICommand<object?>, ITransactionalCommand;

/// <summary>设计器保存 Handler（移植源 DefServiceImpl.saveDef / checkFlowLegal）</summary>
public sealed class SaveDesignerDefinitionCommandHandler(
    IFlowDefinitionRepository repository,
    IFlowFormRepository forms,
    WorkflowSubProcessGraphValidator subProcessGraph)
    : ICommandHandler<SaveDesignerDefinitionCommand, object?>
{
    public async ValueTask<object?> Handle(SaveDesignerDefinitionCommand command, CancellationToken cancellationToken)
    {
        var (definition, nodes, skips) = FlowDefinitionJson.ToEntities(command.Definition);
        var isNew = definition.Id == 0;

        if (isNew)
        {
            var siblings = await repository.GetByFlowCodeAsync(definition.FlowCode, cancellationToken);
            definition.Version = FlowDefinitionRules.NextVersion(
                siblings.Select(item => ((string?)item.Version, item.CreateTime)));
            definition.IsPublish = WorkflowPublishStatus.Unpublished;
        }
        else
        {
            // 更新场景（源 MyBatis-Plus 非空更新语义）：版本/发布态/激活态/引擎配置不由设计器覆盖
            var existing = await repository.GetAsync(definition.Id, cancellationToken)
                           ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);

            // 引擎办理时读活定义的节点/跳转：已产生实例的版本若被原地改写，运行中流程的路径会随之变化，
            // 因此禁止原地编辑，要求复制为新版本（CopyFlowDefinitionCommand）。
            if (await repository.HasInstanceAsync(definition.Id, cancellationToken))
            {
                throw new DomainException(WorkflowMessages.DefinitionInUse);
            }

            definition.Version = existing.Version;
            definition.IsPublish = existing.IsPublish;
            definition.ActivityStatus = existing.ActivityStatus;
            if (string.IsNullOrWhiteSpace(definition.DefConfig))
            {
                definition.DefConfig = existing.DefConfig;
            }
        }

        // 结构校验先于任何写操作（源 checkFlowLegal）
        FlowDefinitionRules.Structure(definition, nodes, skips);
        await subProcessGraph.ValidateAsync(definition, nodes, cancellationToken);
        await ValidateFieldPermissionsAsync(nodes, skips, cancellationToken);

        if (isNew)
        {
            await repository.AddAsync(definition, cancellationToken);
        }
        else
        {
            if (!command.OnlyNodeSkip && !await repository.UpdateAsync(definition, cancellationToken))
            {
                throw new DomainException(WorkflowMessages.DefinitionNotFound);
            }
            await repository.DeleteNodesAsync(definition.Id, cancellationToken);
            await repository.DeleteSkipsAsync(definition.Id, cancellationToken);
        }

        foreach (var node in nodes)
        {
            node.DefinitionId = definition.Id;
            if (string.IsNullOrWhiteSpace(node.NodeRatio))
            {
                node.NodeRatio = "0";
            }
        }
        foreach (var skip in skips)
        {
            skip.DefinitionId = definition.Id;
        }

        await repository.AddNodesAsync(nodes, cancellationToken);
        await repository.AddSkipsAsync(skips, cancellationToken);
        return null;
    }

    /// <summary>
    /// 字段权限保存校验：节点必须绑定在线表单，键必须是该表单的真实字段路径，取值必须在四态内。
    /// 悬空键在保存阶段拦截，避免运行期静默失效（源端无此校验，属本端补强）。
    /// </summary>
    private async Task ValidateFieldPermissionsAsync(IReadOnlyList<FlowNode> nodes,
        IReadOnlyList<FlowSkip> skips, CancellationToken cancellationToken)
    {
        var defaultBinding = WorkflowFormBinding.ResolveForStart(WorkflowPath.ResolveApplyNode(nodes, skips));
        foreach (var node in nodes)
        {
            var raw = WorkflowNodeEventConfig.ReadExt(node.Ext)
                .GetValueOrDefault(WorkflowFormFieldPermissionConfig.ExtCode);
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }
            var label = string.IsNullOrWhiteSpace(node.NodeName) ? node.NodeCode : node.NodeName;
            var binding = WorkflowFormBinding.ResolveForNode(node, defaultBinding);
            if (!binding.IsOnline || binding.FormId is not { } formId)
            {
                throw new DomainException($"节点「{label}」配置了字段权限，但未绑定在线表单");
            }
            var form = await forms.GetAsync(formId, cancellationToken)
                       ?? throw new DomainException($"节点「{label}」绑定的表单不存在");
            if (form.FormType != FlowForm.TypeInternal)
            {
                throw new DomainException($"节点「{label}」绑定的表单是业务表单，在线表单链路只支持内置表单");
            }
            // 字段元数据取当前发布版本（运行期发起使用的即为该版本结构）
            var version = await forms.GetCurrentVersionAsync(form, cancellationToken)
                          ?? await forms.GetWorkingVersionAsync(form.Id, cancellationToken);
            var paths = WorkflowFormRuleValidator.ExtractFields(version?.FormContent)
                .Select(field => field.Path)
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Select(path => path!)
                .ToList();
            var errors = WorkflowFormFieldPermissionConfig.Validate(raw, paths);
            if (errors.Count > 0)
            {
                throw new DomainException($"节点「{label}」字段权限配置非法：{string.Join("；", errors)}");
            }
        }
    }
}
