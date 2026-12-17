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

/// <summary>表单字段元数据 Handler（解析工作版本 rule，供字段权限下拉）</summary>
public sealed class GetFlowFormFieldsQueryHandler(IFlowFormRepository forms)
    : IQueryHandler<GetFlowFormFieldsQuery, IReadOnlyList<WorkflowFieldDescriptor>>
{
    public async ValueTask<IReadOnlyList<WorkflowFieldDescriptor>> Handle(GetFlowFormFieldsQuery query,
        CancellationToken cancellationToken)
    {
        var form = await forms.GetAsync(query.Id, cancellationToken) ?? throw new ServiceException("表单不存在");
        var version = query.VersionId is { } versionId
            ? await forms.GetVersionAsync(versionId, cancellationToken)
            : await forms.GetWorkingVersionAsync(form.Id, cancellationToken);
        if (version is not null && version.FormId != form.Id)
        {
            throw new DomainException("表单版本不属于该表单");
        }
        return WorkflowFormFieldDescriptorBuilder.Build(version?.FormContent);
    }
}
