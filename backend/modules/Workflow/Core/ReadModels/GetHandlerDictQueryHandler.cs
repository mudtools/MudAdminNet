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

/// <summary>表达式下拉 Handler（源 handler-dict 的默认兜底项）</summary>
public sealed class GetHandlerDictQueryHandler : IQueryHandler<GetHandlerDictQuery, IReadOnlyList<DictVo>>
{
    public ValueTask<IReadOnlyList<DictVo>> Handle(GetHandlerDictQuery query, CancellationToken cancellationToken)
        => new(new List<DictVo>
        {
            new() { Label = "默认表达式", Value = "${handler}" },
            new() { Label = "spel表达式", Value = "#{@user.evalVar(#handler)}" },
            new() { Label = "其他", Value = string.Empty }
        });
}
