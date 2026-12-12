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

/// <summary>执行一条已抢占的触发记录；实例写入与 SUCCESS 状态在同一事务提交。</summary>
public sealed record ExecuteWorkflowTriggerRecordCommand(long RecordId, string LockOwner, string SourceLabel)
    : ICommand<bool>, ITransactionalCommand;
