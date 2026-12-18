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

/// <summary>表单版本历史 Handler：表头全部版本按更新时间倒序；引用数为表头口径（绑定点指向表头）</summary>
public sealed class GetFlowFormVersionHistoryQueryHandler(IFlowFormRepository forms)
    : IQueryHandler<GetFlowFormVersionHistoryQuery, IReadOnlyList<FlowFormVersionVo>>
{
    public async ValueTask<IReadOnlyList<FlowFormVersionVo>> Handle(GetFlowFormVersionHistoryQuery query,
        CancellationToken cancellationToken)
    {
        var form = await forms.GetAsync(query.Id, cancellationToken) ?? throw new ServiceException("表单不存在");
        var versions = await forms.GetVersionsAsync(form.Id, cancellationToken);
        var referenceCount = (await forms.CountReferencesAsync([form.Id], cancellationToken))
            .GetValueOrDefault(form.Id);
        return versions
            .OrderByDescending(item => item.UpdateTime ?? item.CreateTime)
            .ThenByDescending(item => item.Id)
            .Select(item => new FlowFormVersionVo
            {
                Id = item.Id,
                Version = FlowFormVersion.Format(item.Version),
                FormName = form.FormName,
                IsPublish = item.IsPublish,
                ReferenceCount = referenceCount,
                PublishedAt = item.PublishedAt,
                UpdateTime = item.UpdateTime ?? item.CreateTime
            })
            .ToList();
    }
}
