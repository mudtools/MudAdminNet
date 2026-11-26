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

public sealed class ExecuteWorkflowTriggerRecordCommandHandler(WorkflowTriggerDispatcher dispatcher)
    : ICommandHandler<ExecuteWorkflowTriggerRecordCommand, bool>
{
    public ValueTask<bool> Handle(ExecuteWorkflowTriggerRecordCommand command, CancellationToken cancellationToken)
        => new(dispatcher.ExecuteRecordInTransactionAsync(command.RecordId, command.LockOwner,
            command.SourceLabel, cancellationToken));
}
