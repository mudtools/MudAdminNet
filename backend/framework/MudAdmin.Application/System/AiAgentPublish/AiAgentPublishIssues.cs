using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.Application.System;

internal static class AiAgentPublishIssues
{
    internal static AiAgentPublishIssue Blocking(string code, string message,
        string? nodeId = null, string? field = null)
        => new(code, AiAgentPublishIssueLevels.Blocking, message, nodeId, field);

    internal static AiAgentPublishIssue Warning(string code, string message,
        string? nodeId = null, string? field = null)
        => new(code, AiAgentPublishIssueLevels.Warning, message, nodeId, field);
}
