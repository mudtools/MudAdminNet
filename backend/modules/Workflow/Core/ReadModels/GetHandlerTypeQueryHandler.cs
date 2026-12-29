using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Utils;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>办理人页签 Handler（源 handler-type）</summary>
public sealed class GetHandlerTypeQueryHandler : IQueryHandler<GetHandlerTypeQuery, IReadOnlyList<string>>
{
    public ValueTask<IReadOnlyList<string>> Handle(GetHandlerTypeQuery query, CancellationToken cancellationToken)
        => new(WorkflowAssigneeStorage.HandlerTypes);
}
