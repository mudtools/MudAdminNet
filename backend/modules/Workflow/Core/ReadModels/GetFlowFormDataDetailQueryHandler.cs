using FreeSql;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 单据详情 Handler：先过数据范围（不可见等价不存在，防 IDOR），再过实例参与人（发起/办理/抄送）。
/// 只读渲染所需表单内容随详情返回，避免前端二次拼装。
/// </summary>
public sealed class GetFlowFormDataDetailQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope,
    IFlowFormRepository forms,
    ISystemDirectory directory)
    : IQueryHandler<GetFlowFormDataDetailQuery, FlowFormDataDetailVo>
{
    public async ValueTask<FlowFormDataDetailVo> Handle(GetFlowFormDataDetailQuery query,
        CancellationToken cancellationToken)
    {
        var select = await WorkflowParticipantGuard.ScopeFormDataAsync(fsql, fsql.Select<FlowFormData>(),
            currentUser, dataScope, "workflow:form:data:list", cancellationToken);
        var data = await select.Where(a => a.Id == query.Id).FirstAsync(cancellationToken)
                       ?? throw new DomainException("单据不存在");

        var instance = await fsql.Select<FlowInstance>()
                           .Where(a => a.Id == data.InstanceId && (a.DelFlag == null || a.DelFlag != "1"))
                           .FirstAsync(cancellationToken)
                       ?? throw new DomainException("单据不存在");
        await WorkflowParticipantGuard.EnsureAsync(fsql, currentUser, instance, "无权查看该单据", cancellationToken);

        var form = await forms.GetAsync(data.FormId, cancellationToken);
        var version = await forms.GetVersionAsync(data.FormVersionId, cancellationToken);
        var names = data.CreateBy is { } creator
            ? await directory.GetUserNamesAsync([creator], cancellationToken)
            : new Dictionary<long, string>();

        return new FlowFormDataDetailVo
        {
            Id = data.Id,
            FormId = data.FormId,
            FormCode = form?.FormCode,
            FormVersion = version is null ? null : FlowFormVersion.Format(version.Version),
            DefinitionId = data.DefinitionId,
            InstanceId = data.InstanceId,
            BusinessId = data.BusinessId,
            BusinessTitle = data.BusinessTitle,
            Status = instance.FlowStatus,
            NodeName = instance.NodeName,
            CreateBy = data.CreateBy,
            CreateByName = data.CreateBy is { } id ? names.GetValueOrDefault(id) : null,
            CreateTime = data.CreateTime,
            Data = WorkflowVariables.DeserializeFormData(data.Data),
            Form = form is null ? null : DesignerDefaults.MapForm(form, version)
        };
    }
}
