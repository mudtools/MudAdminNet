using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Application.Forms;

/// <summary>办理前经过表单管线处理的数据与实例固化版本。</summary>
public sealed record WorkflowFormSubmissionPreparation(
    long DefinitionId,
    FlowForm? OnlineForm,
    FlowFormVersionRecord? OnlineVersion,
    Dictionary<string, object?>? Variables);

/// <summary>
/// 在线表单办理的表单应用服务：按实例固化版本加载表单，做字段权限、声明式联动、公式重算、
/// 单据编号沿用、数据校验与附件校验；调用方负责授权守卫与引擎办理，本服务只负责表单准备与办理后投影。
/// </summary>
public sealed partial class WorkflowFormSubmissionService(
    IFlowDefinitionRepository definitions,
    IFlowFormRepository forms,
    IFlowFormDataRepository formDataRepository,
    WorkflowFormAttachmentGuard attachmentGuard,
    IBillCodeGenerator billCodes,
    ILogger<WorkflowFormSubmissionService> logger)
{
    /// <summary>
    /// 办理前准备：加载定义/节点/表单版本并跑校验管线，不写表单与实例数据、不发通知。
    /// 返回的 <see cref="WorkflowFormSubmissionPreparation.Variables"/> 即应写入实例的 formData 变量。
    /// </summary>
    public async Task<WorkflowFormSubmissionPreparation> PrepareAsync(FlowTask task, FlowInstance instance,
        FlowExecuteHandleBo body, CancellationToken ct = default)
    {
        var definition = await definitions.GetAsync(instance.DefinitionId, ct)
                         ?? throw new ServiceException(WorkflowMessages.DefinitionNotFound);
        var node = (await definitions.GetNodesAsync(definition.Id, ct))
            .FirstOrDefault(item => item.NodeCode == task.NodeCode);

        var formData = body.PreserveFormData
            ? WorkflowFormRuleValidator.ToDataDictionary(WorkflowVariables.ReadFormData(instance.Variable))
            : body.FormData;
        FlowForm? onlineForm = null;
        FlowFormVersionRecord? onlineVersion = null;
        // 任务行绑定快照即生效绑定（发起时已把定义级默认落到开始节点）
        var binding = WorkflowFormBinding.FromStorage(task.FormBinding);
        if (binding.IsOnline && binding.FormId is { } id)
        {
            var form = await forms.GetAsync(id, ct) ?? throw new ServiceException("表单不存在");
            if (form.FormType == FlowForm.TypeInternal)
            {
                onlineForm = form;
                onlineVersion = await ResolveInstanceVersionAsync(forms, formDataRepository, form, task.InstanceId,
                                     ct)
                                 ?? throw new ServiceException("表单版本不存在");
                var previous = WorkflowFormRuleValidator.ToDataDictionary(
                    WorkflowVariables.ReadFormData(instance.Variable));
                var permissions = WorkflowFormFieldPermissionConfig.Parse(node);
                if (permissions.Count > 0)
                {
                    formData = WorkflowFormRuleValidator.ApplyFieldPermissions(formData, permissions, previous);
                }
                // 声明式联动先于数据校验：隐藏字段剥离、required 追加、disabled 回填历史值
                var controls = WorkflowFormRuleValidator.ApplyDeclarativeControls(onlineVersion.FormContent,
                    formData, previous);
                var hiddenFields = WorkflowFormFieldPermissionConfig.FieldsWithMode(node,
                        WorkflowFormFieldPermissionConfig.Hidden)
                    .Concat(controls.Hidden).ToArray();
                var requiredFields = WorkflowFormFieldPermissionConfig.FieldsWithMode(node,
                        WorkflowFormFieldPermissionConfig.Required)
                    .Concat(controls.Required).ToArray();
                // 公式先于数据校验：服务端重算覆盖客户端值（strict 模式反向校验客户端口径）
                WorkflowFormRuleValidator.ApplyCalculations(onlineVersion.FormContent, formData, hiddenFields);
                // 单据编号只沿用历史值，办理环节不允许改号；历史缺失时补生成一次
                formData = await WorkflowFormBillCodes.PreserveAsync(onlineVersion.FormContent, formData, hiddenFields,
                    previous, billCodes, logger, ct);
                WorkflowFormRuleValidator.ValidateData(onlineVersion.FormContent, formData,
                    new WorkflowFormRuleValidator.FormValidationContext(hiddenFields, requiredFields, controls.Rows));
                await attachmentGuard.ValidateAsync(onlineVersion.FormContent, formData, previous, ct);
            }
        }

        Dictionary<string, object?>? variables = formData is null
            ? null
            : new Dictionary<string, object?> { [WorkflowVariables.FormData] = formData };

        // 流程附件（fileId）不受表单模式限制，统一在落盘前校验存在性与上传人
        await attachmentGuard.ValidateAttachmentsAsync(body.FileId, ct);

        return new WorkflowFormSubmissionPreparation(definition.Id, onlineForm, onlineVersion, variables);
    }

    /// <summary>办理后投影 formData 到单据表；版本取准备阶段固化的版本，业务字段随实例回写。</summary>
    public async Task ProjectAsync(WorkflowFormSubmissionPreparation preparation, FlowInstance updated,
        CancellationToken ct = default)
    {
        if (preparation.OnlineForm is null || preparation.OnlineVersion is null)
        {
            return;
        }
        await formDataRepository.UpsertAsync(new FlowFormData
        {
            FormId = preparation.OnlineForm.Id,
            FormVersionId = preparation.OnlineVersion.Id,
            DefinitionId = preparation.DefinitionId,
            InstanceId = updated.Id,
            BusinessId = updated.BusinessId,
            BusinessTitle = updated.BusinessTitle,
            Data = WorkflowVariables.SerializeFormData(updated.Variable)
        }, ct);
    }

    /// <summary>只加载实例固化的表单版本；投影或版本缺失时拒绝，不回退到当前发布版/草稿</summary>
    internal static async Task<FlowFormVersionRecord?> ResolveInstanceVersionAsync(IFlowFormRepository forms,
        IFlowFormDataRepository formDataRepository, FlowForm form, long instanceId, CancellationToken ct)
    {
        var data = await formDataRepository.GetByInstanceAsync(instanceId, ct);
        if (data is null || data.FormId != form.Id)
        {
            return null;
        }
        var frozen = await forms.GetVersionAsync(data.FormVersionId, ct);
        return frozen?.FormId == form.Id ? frozen : null;
    }
}
