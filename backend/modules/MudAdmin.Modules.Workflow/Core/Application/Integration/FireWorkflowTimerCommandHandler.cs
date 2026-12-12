using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.RateLimiting;
using MudAdmin.Modules.Workflow.Application.Observability;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Integration;

public sealed class FireWorkflowTimerCommandHandler(WorkflowTriggerDispatcher dispatcher)
    : ICommandHandler<FireWorkflowTimerCommand, IReadOnlyList<long>>
{
    public ValueTask<IReadOnlyList<long>> Handle(FireWorkflowTimerCommand command, CancellationToken cancellationToken)
        => new(dispatcher.FireTimerInTransactionAsync(command.TriggerId, command.NowUtc, cancellationToken));
}
