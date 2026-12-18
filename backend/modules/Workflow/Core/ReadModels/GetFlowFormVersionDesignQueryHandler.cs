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

/// <summary>按表头与版本主键读取设计内容，拒绝跨表单版本。</summary>
public sealed class GetFlowFormVersionDesignQueryHandler(IFlowFormRepository forms)
    : IQueryHandler<GetFlowFormVersionDesignQuery, WorkflowFormDesignVo>
{
    public async ValueTask<WorkflowFormDesignVo> Handle(GetFlowFormVersionDesignQuery query,
        CancellationToken cancellationToken)
    {
        var form = await forms.GetAsync(query.FormId, cancellationToken) ?? throw new ServiceException("表单不存在");
        var version = await forms.GetVersionAsync(query.VersionId, cancellationToken)
                      ?? throw new ServiceException("表单版本不存在");
        if (version.FormId != form.Id)
        {
            throw new DomainException("表单版本不属于该表单");
        }
        return WorkflowFormDesignMapper.Map(form, version);
    }
}
