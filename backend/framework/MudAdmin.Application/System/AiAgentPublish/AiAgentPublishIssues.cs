using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Application.System.AiAgentPublish;

internal static class AiAgentPublishIssues
{
    internal static AiAgentPublishIssue Blocking(string code, string message)
        => new(code, AiAgentPublishIssueLevels.Blocking, message);

    internal static AiAgentPublishIssue Warning(string code, string message)
        => new(code, AiAgentPublishIssueLevels.Warning, message);
}
