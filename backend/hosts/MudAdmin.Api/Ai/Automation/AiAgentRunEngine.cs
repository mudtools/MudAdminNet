using Mediator;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Automation;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Ai.Tools;
using MudAdmin.Domain.System;
using MudAdmin.Identity;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Api.Automation;

/// <summary>
/// 一次自动运行的执行结果（供运行时记录与排查；终态已落库，这里只回传关键信息）。
/// </summary>
public sealed record AiAgentRunOutcome(
    string Status,
    string? ErrorCode,
    string DeliveryStatus,
    int UsedTurns,
    int UsedTokens);

/// <summary>
/// AI 智能体自动运行引擎（docs/PRD/AI智能体自动任务运行时方案.md）：
/// 加载任务策略与已发布快照 → 合成运行身份 → 驱动会话 → 裁决提案 → 预算记账 → 终态落库与结果投递。
/// <para>
/// 落点在 <c>MudAdmin.Api</c> 宿主：运行身份必须复用 Identity 的 <see cref="ILoginUserBuilder"/>，
/// 而适配器矩阵不允许 <c>MudAdmin.Ai</c> 引用 Identity；Application 层同理不得引用适配器。
/// </para>
/// </summary>
public sealed partial class AiAgentRunEngine(
    ILogger<AiAgentRunEngine> logger,
    IAiChatClient chatClient,
    ILoginUserBuilder loginUserBuilder,
    ILoginUserStore loginUsers,
    ISysJobRepository jobRepository,
    IAiAgentRuntimeReader agentReader,
    IAiAgentRunStore runStore,
    AiAgentRunDeliverer deliverer,
    IMediator mediator,
    IAiToolCatalog toolCatalog,
    TimeProvider timeProvider,
    IOptions<AiOptions> options)
{
    /// <summary>管理端客户端标识：自动运行固定以管理端域解析权限（管理端域解析权限）</summary>
    private const string AdminClientId = "mud-admin-2026";

    /// <summary>运行身份用户名（system 模式归因展示用）</summary>
    private const string SystemIdentityUserName = "ai-agent-runtime";

    /// <summary>设备类型（审计与客户端策略解析用，固定 pc）</summary>
    private const string DeviceType = "pc";

    public async Task<AiAgentRunOutcome> ExecuteAsync(AiAgentRunSnapshot run, CancellationToken ct)
    {
        var automation = options.Value.Automation;

        var job = await jobRepository.GetAsync(run.JobId, ct);
        if (job is null)
        {
            return await FailAsync(run, AiAgentRunErrorCodes.TaskMissing, "关联的自定义任务已被删除", ct);
        }

        var task = AiAgentRunTaskOptions.Parse(job.JobParams);
        if (task is null)
        {
            return await FailAsync(run, AiAgentRunErrorCodes.TaskParamsInvalid,
                "任务参数无法解析为运行策略（请检查 job_params）", ct);
        }

        // system 模式强制只读：忽略白名单并显式告警，避免「配了写权限但被悄悄丢弃」
        var whitelist = task.WriteToolWhitelist?
            .Where(tool => !string.IsNullOrWhiteSpace(tool))
            .Select(static tool => tool.Trim())
            .ToHashSet(StringComparer.Ordinal) ?? [];
        if (run.RunIdentity == SysAiAgentRun.IdentitySystem && whitelist.Count > 0)
        {
            Log.LogSystemIdentityWriteToolsIgnored(logger, run.Id, whitelist.Count);
            whitelist.Clear();
        }

        // 运行前白名单合法性兜底：必须是「已注册工具 ∩ 写工具」的子集。
        // 配置漂移（工具改名 / 未注册键）若不在执行前拒绝，会退化为「写了白名单却永远命中不了」的静默失效。
        if (whitelist.Count > 0 && !await IsWhitelistExecutableAsync(whitelist, ct))
        {
            return await FinishAsync(run, SysAiAgentRun.StatusNeedsAttention,
                AiAgentRunErrorCodes.InvalidWriteToolWhitelist,
                "写工具白名单含未注册或非写类工具键，本次运行不予执行（请修正任务参数）", ct);
        }

        var published = task.AgentId <= 0
            ? null
            : await agentReader.GetAsync(task.AgentId, AiAgentDomains.Admin, ct);
        if (published is null)
        {
            return await FailAsync(run, AiAgentRunErrorCodes.AgentUnavailable,
                $"智能体 {task.AgentId} 未发布或不在管理端可见", ct);
        }

        var identity = await BuildIdentityAsync(run, ct);
        if (identity is null)
        {
            return await FailAsync(run, AiAgentRunErrorCodes.OwnerInvalid,
                "运行身份不可用（创建者已删除或停用，且任务未声明 system 模式）", ct);
        }

        var timeoutSeconds = Math.Max(10, task.TimeoutSeconds ?? automation.TimeoutSecondsDefault);
        using var runCancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var renewCancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var leaseLostCancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);

        // 租约续期与运行行状态监视同一循环：续租失败或运行行不再是 Running（被管理端取消等）都立即中止本次运行
        var renewTask = MonitorRunStateAsync(run.Id, run.Attempts, automation.LeaseSeconds, runCancellation,
            leaseLostCancellation, renewCancellation.Token);

        var autoRun = new AiAutoRunContext(run.RunKey, whitelist, run.MaxTurns);
        AiChatReply reply;
        try
        {
            runCancellation.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
            reply = await WithIdentityAsync(identity,
                () => chatClient.ChatAsync(new AiChatRequest(
                    run.SessionId,
                    [new AiChatMessage("user", BuildPrompt(run, job.JobName, task, timeoutSeconds))],
                    AgentId: published.AgentId,
                    AutoRun: autoRun), runCancellation.Token));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // 先按运行行当前状态裁决：取消是管理端显式动作（终态已由 CAS 写好），不得被引擎覆盖
            var currentStatus = await TryReadStatusAsync(run.Id, ct);
            if (currentStatus == SysAiAgentRun.StatusCancelled)
            {
                Log.LogRunAbortedByCancel(logger, run.Id);
                return new AiAgentRunOutcome(SysAiAgentRun.StatusCancelled, null,
                    SysAiAgentRun.DeliverySkipped, 0, 0);
            }

            // 租约丢失 / 运行行已被回收：置 Interrupted 交回收流程收敛，避免覆盖其他实例重领后的运行结果
            if (leaseLostCancellation.IsCancellationRequested || currentStatus != SysAiAgentRun.StatusRunning)
            {
                Log.LogLeaseLost(logger, run.Id, run.RunKey);
                var interruptedAt = timeProvider.GetUtcNow().UtcDateTime;
                await runStore.SetFinishedAsync(run.Id, SysAiAgentRun.StatusInterrupted,
                    AiAgentRunErrorCodes.Interrupted, "运行实例失去租约，已由回收流程接管", null, interruptedAt, ct);
                return new AiAgentRunOutcome(SysAiAgentRun.StatusInterrupted,
                    AiAgentRunErrorCodes.Interrupted, SysAiAgentRun.DeliverySkipped, 0, 0);
            }

            return await FinishAsync(run, SysAiAgentRun.StatusNeedsAttention,
                AiAgentRunErrorCodes.Timeout, $"运行超过墙钟上限（{timeoutSeconds} 秒）", ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogRunFailed(logger, ex, run.Id, run.RunKey);
            return await FinishAsync(run, SysAiAgentRun.StatusFailed,
                AiAgentRunErrorCodes.ModelFailed, $"模型调用失败：{ex.Message}", ct);
        }
        finally
        {
            renewCancellation.Cancel();
            try { await renewTask; }
            catch (OperationCanceledException) { /* 取消是预期的 */ }
        }

        var progressAt = timeProvider.GetUtcNow().UtcDateTime;
        await runStore.UpdateProgressAsync(run.Id, reply.ToolCalls,
            reply.InputTokens + reply.OutputTokens, progressAt, published.AgentVersionId,
            reply.ToolCallTraces, ct);

        // 预算先于提案裁决：已超限时不得再自动确认写提案（提案保持 Pending 留待人工处理）
        var usedTokens = reply.InputTokens + reply.OutputTokens;
        if (reply.BudgetExceeded)
        {
            return await FinishAsync(run, SysAiAgentRun.StatusNeedsAttention,
                AiAgentRunErrorCodes.MaxTurnsExceeded,
                $"工具调用次数超过轮次上限（{run.MaxTurns}），已停止继续调用", ct, reply);
        }

        if (run.BudgetTokens > 0 && usedTokens > run.BudgetTokens)
        {
            return await FinishAsync(run, SysAiAgentRun.StatusNeedsAttention,
                AiAgentRunErrorCodes.BudgetExceeded,
                $"token 消耗 {usedTokens} 超过预算 {run.BudgetTokens}", ct, reply);
        }

        // 提案裁决：白名单内的写动作按策略自动确认；其余留待人工处理。
        // 运行票据承载本轮最终尝试产出的提案，交互链路的 AutoRun 恒为空、行为不变。
        var proposalOutcome = await CloseProposalAsync(run, task, whitelist, identity, autoRun.PendingAction, ct);
        if (proposalOutcome is not null)
        {
            return await FinishAsync(run, SysAiAgentRun.StatusNeedsAttention,
                proposalOutcome.Value.Code, proposalOutcome.Value.Message, ct, reply);
        }

        return await FinishAsync(run, SysAiAgentRun.StatusSucceeded, null, null, ct, reply,
            summary: Truncate(reply.Content, SysAiAgentRun.ResultSummaryMaxLength));
    }

    /// <summary>生成任务提示词：任务目标 + 服务端注入的运行约束段（不交给用户编辑，防止提示词注入影响边界）。</summary>
    private static string BuildPrompt(AiAgentRunSnapshot run, string jobName, AiAgentRunTaskOptions task,
        int timeoutSeconds)
    {
        var budgetText = run.BudgetTokens > 0 ? $"{run.BudgetTokens} token" : "不限";
        return $"""
                任务目标（来自定时任务「{jobName}」）：
                {task.TaskPrompt}

                运行约束（服务端注入，不可更改、不可协商）：
                - 本次为无人值守自动运行，无法向用户提问；信息不足时直接给出结论与缺口，不要等待补充。
                - 最大工具调用次数：{run.MaxTurns}；达到后立即收口并输出最终结论。
                - token 预算：{budgetText}；墙钟超时：{timeoutSeconds} 秒。
                - 只能使用系统已授权的工具，禁止尝试绕过权限或编造数据。
                - 最终输出需包含：结论、依据、仍存在的风险或缺口。
                """;
    }

    /// <summary>合成运行身份：creator 复用既有登录装配（角色/部门/数据范围等价本人），system 为无归属系统身份。</summary>
    private async Task<LoginUser?> BuildIdentityAsync(AiAgentRunSnapshot run, CancellationToken ct)
    {
        if (run.RunIdentity == SysAiAgentRun.IdentitySystem)
        {
            return new LoginUser
            {
                UserId = 0,
                Username = SystemIdentityUserName,
                Nickname = "AI 自动运行",
                ClientId = AdminClientId,
                DeviceType = DeviceType
            };
        }

        // 实际执行身份优先：ExecutedUserId 为实际以谁的身份执行，缺失时回落任务归属人
        var executedUserId = run.ExecutedUserId > 0 ? run.ExecutedUserId : run.OwnerUserId;
        if (executedUserId <= 0)
        {
            return null;
        }

        var account = await loginUsers.GetAsync(executedUserId, ct);
        if (account is null || string.Equals(account.Status, SystemConstants.Disable, StringComparison.Ordinal))
        {
            return null;
        }

        return await loginUserBuilder.BuildAsync(account, AdminClientId, DeviceType, ct);
    }

    /// <summary>在合成身份作用域内执行主体（AsyncLocal 跨 async 流动，离开即清理，防线程复用串扰）。</summary>
    private static async Task<TResult> WithIdentityAsync<TResult>(LoginUser identity, Func<Task<TResult>> body)
    {
        CurrentUserAmbient.Set(identity);
        try
        {
            return await body();
        }
        finally
        {
            CurrentUserAmbient.Clear();
        }
    }

    /// <summary>
    /// 租约续期与运行行状态监视（同一循环、同一节拍）：
    /// 续租失败说明本实例已不是持有者；运行行被管理端取消后状态不再为 Running，两者都立即中止本次运行，
    /// 避免继续消耗模型调用或在取消后反向覆盖终态。读行失败只记日志不误杀（下一拍重试）。
    /// </summary>
    private async Task MonitorRunStateAsync(long runId, int attempts, int leaseSeconds,
        CancellationTokenSource abort, CancellationTokenSource leaseLost, CancellationToken ct)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(1, leaseSeconds / 2));
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(interval, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            try
            {
                var current = await runStore.FindByIdAsync(runId, CancellationToken.None);
                if (current is null || current.Status != SysAiAgentRun.StatusRunning)
                {
                    Log.LogRunRowLeftRunning(logger, runId, current?.Status);
                    abort.Cancel();
                    return;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.LogRunStateWatchFailed(logger, ex, runId);
            }

            var renewed = await runStore.RenewLeaseAsync(runId, attempts,
                timeProvider.GetUtcNow().UtcDateTime, leaseSeconds, CancellationToken.None);
            if (!renewed)
            {
                leaseLost.Cancel();
                abort.Cancel();
                return;
            }
        }
    }

    /// <summary>读取运行行当前状态；读取失败按「未知」处理（交回原有超时裁决路径）。</summary>
    private async Task<string?> TryReadStatusAsync(long runId, CancellationToken ct)
    {
        try
        {
            return (await runStore.FindByIdAsync(runId, ct))?.Status;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogRunStateWatchFailed(logger, ex, runId);
            return null;
        }
    }

    /// <summary>
    /// 白名单合法性：每一项都必须是目录中已注册的写工具键。
    /// 触发端（AiWorker）未装配工具目录，故该校验落在运行前的引擎侧。
    /// </summary>
    private async Task<bool> IsWhitelistExecutableAsync(IReadOnlySet<string> whitelist, CancellationToken ct)
    {
        var registered = await toolCatalog.ListAsync(ct);
        // 记忆写入工具在目录装配期被恒剔，白名单声明它们会静默失效，故运行前同样判为不可执行
        var writableKeys = registered
            .Where(descriptor => descriptor.WritesData
                                 && !AiAgentRunReservedTools.MemoryWriteToolNames.Contains(descriptor.Name))
            .Select(static descriptor => descriptor.ToolKey)
            .ToHashSet(StringComparer.Ordinal);
        return whitelist.All(writableKeys.Contains);
    }

    /// <summary>裁决本轮提案：命中白名单自动确认；未命中或确认失败转 NeedsAttention（不自动重开）。</summary>
    private async Task<(string Code, string Message)?> CloseProposalAsync(AiAgentRunSnapshot run,
        AiAgentRunTaskOptions task, IReadOnlySet<string> whitelist, LoginUser identity,
        AiPendingAction? ticketPending, CancellationToken ct)
    {
        var pending = ticketPending;
        if (pending is null)
        {
            return null;
        }

        Log.LogProposalDetected(logger, run.Id, pending.Id, pending.ActionKind);
        // 裁决依据是提案来源工具的稳定键（ActionKind 只是粗粒度分类，可能跨多个工具，不能作为授权判据）
        if (pending.ToolKey is null || !whitelist.Contains(pending.ToolKey, StringComparer.Ordinal))
        {
            return (AiAgentRunErrorCodes.ProposalBlocked,
                $"存在未授权自动执行的提案（{pending.Title}），已保留待人工处理");
        }

        try
        {
            var result = await WithIdentityAsync<AiToolActionResult>(identity,
                async () => await mediator.Send(new ConfirmAiToolActionCommand(pending.Id), ct));
            if (!result.Success)
            {
                return (AiAgentRunErrorCodes.ProposalBlocked, $"提案自动确认失败：{result.Message}");
            }

            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogProposalConfirmFailed(logger, ex, run.Id, pending.Id);
            return (AiAgentRunErrorCodes.ProposalBlocked, $"提案自动确认异常：{ex.Message}");
        }
    }

    private async Task<AiAgentRunOutcome> FailAsync(AiAgentRunSnapshot run, string errorCode,
        string message, CancellationToken ct)
    {
        // 早失败同样要走投递：把「任务已被删除 / 创建者失效」告知配置人，而不是静默跳过
        return await FinishAsync(run, SysAiAgentRun.StatusFailed, errorCode, message, ct);
    }

    /// <summary>写入终态并投递结果消息；投递失败不回改终态，仅标记 delivery_status=Failed。</summary>
    private async Task<AiAgentRunOutcome> FinishAsync(AiAgentRunSnapshot run, string status,
        string? errorCode, string? errorMessage, CancellationToken ct, AiChatReply? reply = null,
        string? summary = null)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var finished = await runStore.SetFinishedAsync(run.Id, status, errorCode, errorMessage, summary, now, ct);
        string delivery;
        if (!finished)
        {
            // 记录已被回收/取消：不得覆盖终态，也不得投递与当前终态矛盾的结果消息
            Log.LogFinishIgnored(logger, run.Id, status);
            delivery = SysAiAgentRun.DeliverySkipped;
        }
        else
        {
            delivery = await deliverer.DeliverAsync(run, status, errorCode, errorMessage, summary, ct);
        }
        var usedTurns = reply?.ToolCalls ?? 0;
        var usedTokens = reply is null ? 0 : reply.InputTokens + reply.OutputTokens;
        return new AiAgentRunOutcome(status, errorCode, delivery, usedTurns, usedTokens);
    }

    private static string Truncate(string? value, int maxLength)
        => string.IsNullOrEmpty(value) ? string.Empty : value.Length <= maxLength ? value : value[..maxLength];

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "自动运行 {RunId} 声明了写工具白名单但运行身份为 system，已忽略（{Cnt} 项）")]
        public static partial void LogSystemIdentityWriteToolsIgnored(ILogger logger, long runId, int cnt);

        [LoggerMessage(Level = LogLevel.Error, Message = "自动运行 {RunId}（{RunKey}）模型调用失败")]
        public static partial void LogRunFailed(ILogger logger, Exception ex, long runId, string runKey);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "自动运行 {RunId} 生成本轮提案 {ProposalId}（{ActionKind}）")]
        public static partial void LogProposalDetected(ILogger logger, long runId, long proposalId, string? actionKind);

        [LoggerMessage(Level = LogLevel.Warning, Message = "自动运行 {RunId} 的提案 {ProposalId} 自动确认失败")]
        public static partial void LogProposalConfirmFailed(ILogger logger, Exception ex, long runId, long proposalId);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "自动运行 {RunId} 终态写入被忽略（记录已被回收或取消，目标状态 {Status}）")]
        public static partial void LogFinishIgnored(ILogger logger, long runId, string status);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "自动运行 {RunId}（{RunKey}）失去租约，已置为 Interrupted 交回收流程处理")]
        public static partial void LogLeaseLost(ILogger logger, long runId, string runKey);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "自动运行 {RunId} 的运行行已不再是 Running（当前状态 {Status}），中止本次执行")]
        public static partial void LogRunRowLeftRunning(ILogger logger, long runId, string? status);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "自动运行 {RunId} 的运行行状态监视失败（下拍继续；续租仍在同一循环内）")]
        public static partial void LogRunStateWatchFailed(ILogger logger, Exception ex, long runId);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "自动运行 {RunId} 已被管理端取消，引擎不再写入终态")]
        public static partial void LogRunAbortedByCancel(ILogger logger, long runId);
    }
}
