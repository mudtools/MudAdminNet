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

/// <summary>
/// 监听器下拉 Handler（源 ListenerListService 的等价物）：列出应用注册的 <see cref="IWorkflowListener"/>。
/// 源端该 SPI 由宿主实现（MudAdmin 未提供即返回空），本端默认同样为空，注册实现后设计器即可选到。
/// </summary>
public sealed class GetListenerListQueryHandler(WorkflowListenerDispatcher dispatcher)
    : IQueryHandler<GetListenerListQuery, IReadOnlyList<ListenerVo>>
{
    public ValueTask<IReadOnlyList<ListenerVo>> Handle(GetListenerListQuery query, CancellationToken cancellationToken)
        => new(dispatcher.Registered()
            .Select(item => new ListenerVo { Path = item.Path, Description = item.Description })
            .ToList());
}
