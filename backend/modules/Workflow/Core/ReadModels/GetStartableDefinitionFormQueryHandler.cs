using System.Globalization;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>按指定已发布定义读取发起表单，内容取流程绑定的精确表单版本，并返回同源发起上下文。</summary>
public sealed class GetStartableDefinitionFormQueryHandler(
    IFreeSql fsql,
    IFlowFormRepository forms,
    IWorkflowStartAuthorizer startAuthorizer)
    : IQueryHandler<GetStartableDefinitionFormQuery, FlowFormVo>
{
    public async ValueTask<FlowFormVo> Handle(GetStartableDefinitionFormQuery query,
        CancellationToken cancellationToken)
    {
        var definition = await fsql.Select<FlowDefinition>()
            .Where(item => item.Id == query.DefinitionId
                           && item.IsPublish == WorkflowPublishStatus.Published
                           && item.ActivityStatus == WorkflowActivityStatus.Active
                           && (item.DelFlag == null || item.DelFlag != "1"))
            .FirstAsync(cancellationToken)
            ?? throw new DomainException("流程不存在或当前不可发起");
        await startAuthorizer.EnsureCanStartAsync(definition.Id, cancellationToken);

        var nodes = await fsql.Select<FlowNode>()
            .Where(item => item.DefinitionId == definition.Id
                           && (item.DelFlag == null || item.DelFlag != "1"))
            .ToListAsync(cancellationToken);
        var skips = await fsql.Select<FlowSkip>()
            .Where(item => item.DefinitionId == definition.Id
                           && (item.DelFlag == null || item.DelFlag != "1"))
            .ToListAsync(cancellationToken);
        var applyNode = WorkflowPath.ResolveApplyNode(nodes, skips);
        var binding = WorkflowFormBinding.ResolveForStart(applyNode);
        if (!binding.IsOnline)
        {
            throw new DomainException("该流程绑定业务表单");
        }

        var form = await forms.GetAsync(binding.FormId!.Value, cancellationToken)
                   ?? throw new DomainException("流程绑定的表单不存在");
        if (form.FormType != FlowForm.TypeInternal)
        {
            throw new DomainException("流程绑定的是业务表单");
        }

        var version = await forms.GetVersionAsync(binding.FormVersionId!.Value, cancellationToken)
                      ?? throw new DomainException("流程绑定的精确表单版本不存在");
        if (version.FormId != form.Id || version.IsPublish == FlowFormVersionRecord.Draft)
        {
            throw new DomainException("流程绑定的精确表单版本尚未发布");
        }

        var permissions = new Dictionary<string, string>(
            WorkflowFormFieldPermissionConfig.Parse(applyNode), StringComparer.OrdinalIgnoreCase);
        var vo = DesignerDefaults.MapForm(form, version);
        vo.StartContext = new StartableFormContextVo
        {
            DesignRevision = definition.DesignRevision.ToString(CultureInfo.InvariantCulture),
            FormVersionId = binding.FormVersionId!.Value,
            FieldPermissions = permissions.Count > 0 ? permissions : null
        };
        return vo;
    }
}
