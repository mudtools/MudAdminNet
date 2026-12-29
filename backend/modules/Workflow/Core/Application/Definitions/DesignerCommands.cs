using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Application.Definitions;

/// <summary>流程工作台组合保存：定义、节点、跳转、描述符与表单草稿在同一事务提交。</summary>
public sealed record SaveDesignerDefinitionCommand(DesignerSaveBo Body)
    : ICommand<DesignerSaveVo>;

/// <summary>设计器保存处理器。</summary>
public sealed class SaveDesignerDefinitionCommandHandler(
    IFlowDefinitionRepository repository,
    IWorkflowDefinitionSemanticValidator semanticValidator,
    WorkflowSubProcessGraphValidator subProcessGraph,
    WorkflowDesignerFormService formService,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
    : ICommandHandler<SaveDesignerDefinitionCommand, DesignerSaveVo>
{
    public async ValueTask<DesignerSaveVo> Handle(SaveDesignerDefinitionCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var expectedRevision = FlowDefinitionRevision.Require(body.ExpectedRevision);
        var (definition, nodes, skips) = FlowDefinitionJson.ToEntities(body.Definition);
        var isNew = definition.Id == 0;
        FlowDefinition? existing = null;

        if (isNew)
        {
            if (expectedRevision != 0 || string.IsNullOrWhiteSpace(definition.FlowCode))
            {
                throw new DomainException("新增流程的期望修订号必须为 0 且流程编码不能为空");
            }
            await repository.LockFlowCodeAsync(definition.FlowCode, cancellationToken);
            var siblings = await repository.GetByFlowCodeAsync(definition.FlowCode, cancellationToken);
            definition.Version = FlowDefinitionRules.NextVersion(
                siblings.Select(item => ((string?)item.Version, item.CreateTime)));
            definition.IsPublish = WorkflowPublishStatus.Unpublished;
            definition.DesignRevision = 0;
        }
        else
        {
            existing = await repository.GetForUpdateAsync(definition.Id, cancellationToken)
                        ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);
            FlowDefinitionRevision.Ensure(existing, expectedRevision);
            existing.EnsureEditable();
            if (await repository.HasInstanceAsync(existing.Id, cancellationToken))
            {
                throw new DomainException(WorkflowMessages.DefinitionInUse);
            }
            // 流程编码是版本族身份（历史版本、发布锁、设计器锁均按编码）：设计器保存同样只允许回显
            if (!string.IsNullOrWhiteSpace(definition.FlowCode)
                && !string.Equals(definition.FlowCode.Trim(), existing.FlowCode, StringComparison.Ordinal))
            {
                throw new DomainException(WorkflowMessages.FlowCodeImmutable);
            }
            definition.FlowCode = existing.FlowCode;
            definition.Version = existing.Version;
            definition.IsPublish = existing.IsPublish;
            definition.ActivityStatus = existing.ActivityStatus;
            definition.DesignRevision = existing.DesignRevision;
        }

        FlowDefinitionRules.Structure(definition, nodes, skips);
        WorkflowNodeTimeout.EnsureNodesValid(nodes);
        var applyNode = WorkflowPath.ResolveApplyNode(nodes, skips);
        var (binding, prepared) = await PrepareFormAsync(
            body.Form, applyNode, cancellationToken);

        WorkflowFormBinding.EnsureDefinitionOnlineForm(nodes, skips);
        await subProcessGraph.ValidateAsync(definition, nodes, cancellationToken);
        await semanticValidator.EnsureValidAsync(nodes, skips, cancellationToken);

        if (isNew)
        {
            await repository.AddAsync(definition, cancellationToken);
        }
        else
        {
            if (!await repository.UpdateAsync(definition, cancellationToken))
            {
                throw new ConcurrencyConflictException("流程定义已被其他操作修改，请刷新后重试");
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

        return new DesignerSaveVo
        {
            DefinitionId = definition.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            // 仓储写入时已把修订号 +1，这里必须回传落库值，否则前端下次保存会带着过期凭据
            Revision = definition.DesignRevision.ToString(System.Globalization.CultureInfo.InvariantCulture),
            FormBinding = WorkflowFormBindingMapper.ToDto(binding),
            FormVersionId = prepared?.Version.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            FormContentHash = prepared?.ContentHash,
            SavedAt = timeProvider.GetUtcNow().UtcDateTime
        };
    }

    /// <summary>按表单模式准备绑定：在线表单只接受精确引用，业务表单落描述符，无表单清空。</summary>
    private async Task<(WorkflowFormBinding Binding, PreparedDesignerForm? Prepared)> PrepareFormAsync(
        DesignerSaveFormBo form,
        FlowNode applyNode,
        CancellationToken cancellationToken)
    {
        switch (form.Mode.Trim().ToUpperInvariant())
        {
            case "ONLINE":
                // 已绑定在线表单的内容与版本唯一真源在表单库；流程保存只允许回传精确引用（WP2）。
                if (
                    !string.IsNullOrWhiteSpace(form.FormId)
                    && !string.IsNullOrWhiteSpace(form.Schema)
                )
                {
                    throw new DomainException(
                        "已绑定在线表单不可通过流程保存修改内容，请前往表单库编辑"
                    );
                }
                if (!string.IsNullOrWhiteSpace(form.Schema))
                {
                    RequirePermission(currentUser, "workflow:form:edit");
                }
                var preparedForm = await formService.PrepareOnlineAsync(form, cancellationToken);
                var onlineBinding = WorkflowFormBindingMapper.Parse(preparedForm.Binding);
                applyNode.FormBinding = onlineBinding.ToStorageJson();
                WorkflowBusinessFormDescriptorValidator.Remove(applyNode);
                return (onlineBinding, preparedForm);
            case "BUSINESS":
                if (string.IsNullOrWhiteSpace(form.Route))
                {
                    throw new DomainException("业务表单必须指定路由");
                }
                if (form.Descriptor is not { } descriptor)
                {
                    throw new DomainException("业务表单必须提供字段描述符");
                }
                var businessBinding = WorkflowFormBinding.Business(form.Route);
                applyNode.FormBinding = businessBinding.ToStorageJson();
                WorkflowBusinessFormDescriptorValidator.Apply(
                    applyNode, descriptor, businessBinding.Route!);
                return (businessBinding, null);
            case "NONE":
                applyNode.FormBinding = null;
                WorkflowBusinessFormDescriptorValidator.Remove(applyNode);
                return (WorkflowFormBinding.None, null);
            default:
                throw new DomainException("表单模式必须为 online、business 或 none");
        }
    }

    internal static void RequirePermission(ICurrentUser currentUser, string permission)
    {
        var user = currentUser.LoginUser;
        if (user is not null && (user.IsSuperAdmin || user.MenuPermission.Contains(permission)
                                || user.RolePermission.Contains(permission)))
        {
            return;
        }
        throw new NotPermissionException($"当前用户没有权限：{permission}");
    }
}

internal static class FlowDefinitionRevision
{
    public static long Require(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)
            || !long.TryParse(value, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var revision)
            || revision < 0)
        {
            throw new DomainException("期望设计修订号必填且必须为非负整数");
        }
        return revision;
    }

    public static void Ensure(FlowDefinition definition, long expectedRevision)
    {
        if (definition.DesignRevision != expectedRevision)
        {
            throw new WorkflowRevisionConflictException();
        }
    }
}
