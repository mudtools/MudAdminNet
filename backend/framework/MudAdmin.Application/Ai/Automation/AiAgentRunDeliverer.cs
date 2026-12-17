using System.Text.Json;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Application.Ai.Automation;

/// <summary>
/// 自动运行结果投递（docs/PRD/AI智能体自动任务运行时方案.md）：
/// 接收人取任务声明、缺省回落任务归属人；投递失败只回写 delivery_status=Failed，不改运行终态。
/// 引擎终态路径与人工重投命令共用本类，避免两处各写一套接收人/文案逻辑而漂移。
/// </summary>
public sealed partial class AiAgentRunDeliverer(
    ILogger<AiAgentRunDeliverer> logger,
    IAiAgentRunStore runStore,
    ISysJobRepository jobRepository,
    IMessageService messageService,
    IDictService dictService)
{
    /// <summary>投递并回写状态，返回本次投递状态（Delivered / Failed / Skipped）</summary>
    public async Task<string> DeliverAsync(AiAgentRunSnapshot run, string status, string? errorCode,
        string? errorMessage, string? summary, CancellationToken ct = default)
    {
        var recipients = (await LoadRecipientsAsync(run, ct)).Distinct().ToList();
        if (recipients.Count == 0)
        {
            return await MarkDeliveryAsync(run.Id, SysAiAgentRun.DeliverySkipped, ct);
        }

        var succeeded = status == SysAiAgentRun.StatusSucceeded;
        // 终态文案取自 ai_agent_run_status 字典，缺项时回退状态码，避免通知标题空白
        var statusText = await dictService
            .GetDictLabelAsync("ai_agent_run_status", status, null, ct)
            ?? status;
        var title = succeeded ? "AI 自动任务完成" : $"AI 自动任务{statusText}";
        var payload = PushPayload.Of(PushType.Message, PushSource.Backend,
            $"{title}｜任务 {run.JobId}\n{summary ?? errorMessage ?? "无摘要"}"
            + (errorCode is null ? string.Empty : $"\n错误码：{errorCode}"),
            null, $"/ai/agent-run/index?id={run.Id}");
        try
        {
            await messageService.PublishMessageAsync(recipients, payload, ct);
            return await MarkDeliveryAsync(run.Id, SysAiAgentRun.DeliveryDelivered, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogDeliverFailed(logger, ex, run.Id);
            return await MarkDeliveryAsync(run.Id, SysAiAgentRun.DeliveryFailed, ct);
        }
    }

    /// <summary>接收人：任务声明优先，否则任务归属人；都没有则跳过投递。</summary>
    private async Task<IReadOnlyList<long>> LoadRecipientsAsync(AiAgentRunSnapshot run, CancellationToken ct)
    {
        var recipients = new List<long>();
        if (run.OwnerUserId > 0)
        {
            recipients.Add(run.OwnerUserId);
        }

        var job = await jobRepository.GetAsync(run.JobId, ct);
        var task = job is null ? null : ParseTaskOptions(job.JobParams);
        if (task?.RecipientUserIds is { Count: > 0 })
        {
            recipients.Clear();
            recipients.AddRange(task.RecipientUserIds.Where(id => id > 0));
        }

        return recipients;
    }

    private static AiAgentRunTaskOptions? ParseTaskOptions(string? jobParams)
    {
        if (string.IsNullOrWhiteSpace(jobParams))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<AiAgentRunTaskOptions>(jobParams, JsonDefaults.Storage);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<string> MarkDeliveryAsync(long runId, string status, CancellationToken ct)
    {
        await runStore.MarkDeliveryAsync(runId, status, ct);
        return status;
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "自动运行 {RunId} 结果投递失败（不影响终态）")]
        public static partial void LogDeliverFailed(ILogger logger, Exception ex, long runId);
    }
}
