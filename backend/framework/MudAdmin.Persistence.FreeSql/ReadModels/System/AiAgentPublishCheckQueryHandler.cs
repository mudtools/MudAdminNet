using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System;
using MudAdmin.Application.System.AiAsset;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>发布体检：与发布命令共用 AiAgentPublishValidator，只返回诊断。</summary>
public sealed class GetAiAgentPublishCheckQueryHandler(
    ISysAiAgentRepository repository,
    AiAgentPublishValidator validator)
    : IQueryHandler<GetAiAgentPublishCheckQuery, AiAgentPublishCheckResult>
{
    public async ValueTask<AiAgentPublishCheckResult> Handle(GetAiAgentPublishCheckQuery query,
        CancellationToken cancellationToken)
    {
        var agent = await repository.GetAsync(query.AgentId, cancellationToken)
                    ?? throw new ServiceException("智能体不存在");
        var version = await repository.GetVersionAsync(query.AgentVersionId, cancellationToken)
                      ?? throw new ServiceException("智能体版本不存在");
        if (version.AgentId != agent.Id)
        {
            throw new ServiceException("智能体版本不属于当前智能体");
        }
        if (version.Status != SysAiAgentVersion.Draft)
        {
            return new AiAgentPublishCheckResult(
                [new AiAgentPublishIssue("version_not_draft", AiAgentPublishIssueLevels.Blocking, "只有草稿版本可以发布")]);
        }
        try
        {
            return (await validator.ValidateAsync(agent, version, cancellationToken)).Check;
        }
        catch (ServiceException ex)
        {
            return new AiAgentPublishCheckResult(
                [new AiAgentPublishIssue("config_invalid", AiAgentPublishIssueLevels.Blocking, ex.Message)]);
        }
    }
}
