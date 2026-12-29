using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Forms;

/// <summary>发起时已经过表单管线处理的数据与固化版本。</summary>
public sealed record WorkflowFormStartPreparation(
    FlowForm Form,
    FlowFormVersionRecord Version,
    Dictionary<string, object?> Variables);

/// <summary>
/// 在线发起与触发器发起共用的表单应用服务：字段权限、联动、公式、取号、校验和单据投影。
/// 调用方仍负责实例启动；无在线表单时返回 null，保留非表单及业务表单触发流程。
/// </summary>
public sealed class WorkflowFormStartService(
    IFlowFormRepository forms,
    IFlowFormDataRepository formData,
    IFlowEngineRepository runtime,
    WorkflowFormAttachmentGuard attachments,
    IBillCodeGenerator billCodes)
{
    public async Task<WorkflowFormStartPreparation?> PrepareAsync(FlowDefinition definition,
        FlowNode? applyNode, IReadOnlyDictionary<string, object?> inputVariables,
        long? attachmentUserId = null, bool attachmentUserIsAdmin = false,
        CancellationToken ct = default)
    {
        if (definition.IsPublish != WorkflowPublishStatus.Published)
        {
            throw new DomainException("流程定义未发布，不能发起");
        }
        if (definition.ActivityStatus != WorkflowActivityStatus.Active)
        {
            throw new DomainException("流程定义已挂起，不允许发起");
        }

        var binding = WorkflowFormBinding.ResolveForStart(applyNode);
        if (!binding.IsOnline || binding.FormId is not { } formId || binding.FormVersionId is not { } versionId)
        {
            return null;
        }

        var form = await forms.GetAsync(formId, ct) ?? throw new ServiceException("表单不存在");
        if (form.FormType != FlowForm.TypeInternal)
        {
            throw new DomainException("业务表单不支持在线发起");
        }
        var version = await forms.GetVersionAsync(versionId, ct)
                      ?? throw new DomainException("流程绑定的表单版本不存在，不能发起");
        if (version.FormId != form.Id)
        {
            throw new DomainException("流程绑定的表单版本不属于该表单，不能发起");
        }
        if (version.IsPublish is not (FlowFormVersionRecord.Published or FlowFormVersionRecord.Invalid))
        {
            throw new DomainException("流程绑定的表单版本尚未发布，不能发起");
        }

        inputVariables.TryGetValue(WorkflowVariables.FormData, out var submitted);
        var formData = submitted is null
            ? new Dictionary<string, object?>()
            : WorkflowFormRuleValidator.ToDataDictionary(submitted)
              ?? throw new DomainException("表单数据必须是对象");
        var permissions = WorkflowFormFieldPermissionConfig.Parse(applyNode);
        if (permissions.Count > 0)
        {
            formData = WorkflowFormRuleValidator.ApplyFieldPermissions(formData, permissions, null)
                       ?? formData;
        }

        var controls = WorkflowFormRuleValidator.ApplyDeclarativeControls(version.FormContent, formData, null);
        var hiddenFields = WorkflowFormFieldPermissionConfig.FieldsWithMode(applyNode,
                WorkflowFormFieldPermissionConfig.Hidden)
            .Concat(controls.Hidden).ToArray();
        var requiredFields = WorkflowFormFieldPermissionConfig.FieldsWithMode(applyNode,
                WorkflowFormFieldPermissionConfig.Required)
            .Concat(controls.Required).ToArray();
        WorkflowFormRuleValidator.ApplyCalculations(version.FormContent, formData, hiddenFields);
        formData = await WorkflowFormBillCodes.IssueAsync(version.FormContent, formData, hiddenFields,
            billCodes, ct) ?? formData;
        WorkflowFormRuleValidator.ValidateData(version.FormContent, formData,
            new WorkflowFormRuleValidator.FormValidationContext(hiddenFields, requiredFields, controls.Rows));
        if (attachmentUserId is { } userId)
        {
            await attachments.ValidateForUserAsync(version.FormContent, formData, null, userId,
                attachmentUserIsAdmin, ct);
        }
        else
        {
            await attachments.ValidateAsync(version.FormContent, formData, null, ct);
        }

        var variables = new Dictionary<string, object?>(inputVariables, StringComparer.OrdinalIgnoreCase)
        {
            [WorkflowVariables.FormData] = formData
        };
        return new WorkflowFormStartPreparation(form, version, variables);
    }

    /// <summary>实例启动后投影 formData；版本固定为准备阶段加载的发布版本。</summary>
    public async Task ProjectAsync(FlowDefinition definition, long instanceId, string businessId,
        WorkflowFormStartPreparation preparation, CancellationToken ct = default)
    {
        var instance = await runtime.GetInstanceAsync(instanceId, ct)
                       ?? throw new ServiceException("流程实例不存在");
        await formData.UpsertAsync(new FlowFormData
        {
            FormId = preparation.Form.Id,
            FormVersionId = preparation.Version.Id,
            DefinitionId = definition.Id,
            InstanceId = instanceId,
            BusinessId = businessId,
            BusinessTitle = instance.BusinessTitle,
            Data = WorkflowVariables.SerializeFormData(instance.Variable)
        }, ct);
    }
}
