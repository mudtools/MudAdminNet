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

/// <summary>推进一个定时触发器并写入本轮所有应触发记录；CAS 与插入由命令事务保证原子。</summary>
public sealed record FireWorkflowTimerCommand(long TriggerId, DateTime NowUtc) : ICommand<IReadOnlyList<long>>,
    ITransactionalCommand;
