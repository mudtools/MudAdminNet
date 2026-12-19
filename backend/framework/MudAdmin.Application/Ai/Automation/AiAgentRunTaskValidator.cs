using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Domain.System;

namespace MudAdmin.Application.Ai.Automation;

/// <summary>
/// 自动运行任务策略的应用层校验（docs/PRD/AI智能体自动任务运行时方案.md）：
/// Schema 不支持长度 / 条数约束，触发侧与任务保存侧统一走这里兜底，避免两处各写一套漂移。
/// </summary>
public static class AiAgentRunTaskValidator
{
    /// <summary>校验通过返回 true 且 <paramref name="error"/> 为 null；否则返回 false 并给出可读原因</summary>
    public static bool Validate(AiAgentRunTaskOptions task, out string? error)
    {
        if (task.AgentId <= 0)
        {
            error = "必须指定目标智能体（agentId）";
            return false;
        }

        if (string.IsNullOrWhiteSpace(task.TaskPrompt))
        {
            error = "任务提示词不能为空";
            return false;
        }

        if (task.TaskPrompt.Length > AiAgentRunTaskOptions.MaxTaskPromptChars)
        {
            error = $"任务提示词超长（上限 {AiAgentRunTaskOptions.MaxTaskPromptChars} 字符）";
            return false;
        }

        if (task.RunIdentity is not null
            && !string.Equals(task.RunIdentity, SysAiAgentRun.IdentityCreator, StringComparison.Ordinal)
            && !string.Equals(task.RunIdentity, SysAiAgentRun.IdentitySystem, StringComparison.Ordinal))
        {
            error = $"运行身份仅支持 {SysAiAgentRun.IdentityCreator} / {SysAiAgentRun.IdentitySystem}";
            return false;
        }

        if (task.MaxTurns is < 1 or > 50)
        {
            error = "最大工具调用次数需在 1~50 之间";
            return false;
        }

        if (task.TimeoutSeconds is < 10 or > 3_600)
        {
            error = "墙钟超时需在 10~3600 秒之间";
            return false;
        }

        if (task.BudgetTokens is < 0)
        {
            error = "token 预算不能为负";
            return false;
        }

        if (task.WriteToolWhitelist is { Count: > AiAgentRunTaskOptions.MaxWriteToolWhitelist })
        {
            error = $"写工具白名单最多 {AiAgentRunTaskOptions.MaxWriteToolWhitelist} 项";
            return false;
        }

        if (task.WriteToolWhitelist is { } whitelist && whitelist.Any(static tool => string.IsNullOrWhiteSpace(tool)))
        {
            error = "写工具白名单不能包含空白工具键";
            return false;
        }

        if (task.RecipientUserIds is { Count: > AiAgentRunTaskOptions.MaxRecipientUserIds })
        {
            error = $"接收人最多 {AiAgentRunTaskOptions.MaxRecipientUserIds} 人";
            return false;
        }

        if (task.RecipientUserIds is { } recipients && recipients.Any(static id => id <= 0))
        {
            error = "接收人主键必须为正数";
            return false;
        }

        if (task.ResumeRunId is <= 0)
        {
            error = "续跑来源运行主键必须为正数（resumeRunId）";
            return false;
        }

        error = null;
        return true;
    }
}
