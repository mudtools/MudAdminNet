using Mediator;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.Api.Contracts.Commands;

namespace MudAdmin.Application.Ai.Automation;

/// <summary>
/// 取消一次自动运行（docs/需求说明-05-AI.md）：仅 Pending / Running 可取消，
/// 存储层条件更新保证终态不可逆；非归属人且非超管按「不存在」处理（越权与不存在同语义）。
/// </summary>
public sealed record CancelAiAgentRunCommand(long Id) : ICommand<bool>;

public sealed class CancelAiAgentRunCommandHandler(
    IAiAgentRunStore runStore,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : ICommandHandler<CancelAiAgentRunCommand, bool>
{
    public async ValueTask<bool> Handle(CancelAiAgentRunCommand command, CancellationToken cancellationToken)
    {
        var user = currentUser.LoginUser ?? throw new NotLoginException("未登录，无法取消自动运行");
        var run = await runStore.FindByIdAsync(command.Id, cancellationToken);
        if (run is null || (!user.IsSuperAdmin && run.OwnerUserId != currentUser.UserId))
        {
            return false;
        }

        return await runStore.CancelAsync(command.Id, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
    }
}

/// <summary>
/// 删除一条运行记录（物理删除；长期审计靠轮次与操作日志表）：同样做归属校验。
/// </summary>
public sealed record DeleteAiAgentRunCommand(long Id) : ICommand<bool>;

public sealed class DeleteAiAgentRunCommandHandler(
    IAiAgentRunStore runStore,
    ICurrentUser currentUser) : ICommandHandler<DeleteAiAgentRunCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteAiAgentRunCommand command, CancellationToken cancellationToken)
    {
        var user = currentUser.LoginUser ?? throw new NotLoginException("未登录，无法删除运行记录");
        var run = await runStore.FindByIdAsync(command.Id, cancellationToken);
        if (run is null || (!user.IsSuperAdmin && run.OwnerUserId != currentUser.UserId))
        {
            return false;
        }

        return await runStore.DeleteAsync(command.Id, cancellationToken);
    }
}

/// <summary>
/// 人工重跑（docs/需求说明-05-AI.md）：仅 <c>Failed</c> / <c>NeedsAttention</c>
/// 终态可重跑；按当前任务策略新落一条 Pending，使用独立 run_key（后缀 -manual-{n}），不覆盖原记录。
/// </summary>
public sealed record RetryAiAgentRunCommand(long Id) : ICommand<long>;

public sealed class RetryAiAgentRunCommandHandler(
    IAiAgentRunStore runStore,
    ISysJobRepository jobRepository,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    IOptions<AiOptions> options) : ICommandHandler<RetryAiAgentRunCommand, long>
{
    /// <summary>同秒多次重跑的追加序号上限（基础键 + 9 个后缀 = 10 次尝试）</summary>
    private const int MaxRetrySuffixAttempts = 9;

    public async ValueTask<long> Handle(RetryAiAgentRunCommand command, CancellationToken cancellationToken)
    {
        var user = currentUser.LoginUser ?? throw new NotLoginException("未登录，无法重跑自动运行");
        var source = await runStore.FindByIdAsync(command.Id, cancellationToken);
        if (source is null || (!user.IsSuperAdmin && source.OwnerUserId != currentUser.UserId))
        {
            return 0;
        }

        if (source.Status is not (SysAiAgentRun.StatusFailed or SysAiAgentRun.StatusNeedsAttention))
        {
            throw new ServiceException("仅失败或需人工处理的运行可重跑");
        }

        var job = await jobRepository.GetAsync(source.JobId, cancellationToken)
            ?? throw new ServiceException("关联的自定义任务已被删除，无法重跑");
        var task = AiAgentRunTaskOptions.Parse(job.JobParams)
            ?? throw new ServiceException("任务参数无法解析为运行策略，无法重跑");
        if (!AiAgentRunTaskValidator.Validate(task, out var taskError))
        {
            throw new ServiceException($"任务参数非法，无法重跑：{taskError}");
        }

        var identity = NormalizeIdentity(task.RunIdentity);
        if (identity == SysAiAgentRun.IdentitySystem && task.HasWriteToolWhitelist)
        {
            throw new ServiceException("system 模式任务不允许声明写工具，无法重跑");
        }

        // 续跑：与触发端同口径，按任务当前策略解析 resumeRunId 并复用来源会话；来源非法则拒绝重跑
        string? resumeSessionId = null;
        if (task.ResumeRunId is { } resumeRunId)
        {
            var resumeSource = await runStore.FindByIdAsync(resumeRunId, cancellationToken);
            if (resumeSource is null || resumeSource.JobId != source.JobId
                || resumeSource.OwnerUserId != source.OwnerUserId)
            {
                throw new ServiceException("续跑来源运行不存在、不属于本任务或已不可见，无法重跑");
            }

            resumeSessionId = resumeSource.SessionId;
        }

        var now = timeProvider.GetUtcNow();
        var baseRunKey = SysAiAgentRun.BuildRunKey(source.JobId, now);
        for (var attempt = 1; attempt <= MaxRetrySuffixAttempts; attempt++)
        {
            var runKey = SysAiAgentRun.BuildManualRetryRunKey(baseRunKey, attempt);
            if (runKey.Length > SysAiAgentRun.RunKeyMaxLength)
            {
                throw new ServiceException("重跑标识超长，无法生成独立运行键");
            }

            var inserted = await runStore.TryInsertPendingAsync(new AiAgentRunCreate(
                runKey,
                source.JobId,
                job.JobName,
                source.OwnerUserId,
                identity,
                identity == SysAiAgentRun.IdentitySystem ? 0 : source.OwnerUserId,
                resumeSessionId ?? runKey,
                task.AgentId,
                Math.Max(1, task.MaxTurns ?? options.Value.Automation.MaxTurnsDefault),
                Math.Max(0, task.BudgetTokens ?? 0),
                now.UtcDateTime), cancellationToken);
            if (!inserted)
            {
                continue;
            }

            var created = await runStore.FindByRunKeyAsync(runKey, cancellationToken);
            return created?.Id ?? 0;
        }

        throw new ServiceException("同一时间窗口重跑次数已达上限，请稍后再试");
    }

    /// <summary>归一化身份模式：未知取值回落 creator（与触发端同口径）</summary>
    private static string NormalizeIdentity(string? runIdentity)
        => string.Equals(runIdentity, SysAiAgentRun.IdentitySystem, StringComparison.OrdinalIgnoreCase)
            ? SysAiAgentRun.IdentitySystem
            : SysAiAgentRun.IdentityCreator;
}

/// <summary>
/// 投递失败重试：仅终态且 delivery_status=Failed 的运行可重投；
/// 复用与引擎终态相同的投递逻辑，成功/跳过返回 true，仍失败返回 false。
/// </summary>
public sealed record RedeliverAiAgentRunCommand(long Id) : ICommand<bool>, INonTransactionalCommand;

public sealed class RedeliverAiAgentRunCommandHandler(
    IAiAgentRunStore runStore,
    AiAgentRunDeliverer deliverer,
    ICurrentUser currentUser) : ICommandHandler<RedeliverAiAgentRunCommand, bool>
{
    public async ValueTask<bool> Handle(RedeliverAiAgentRunCommand command, CancellationToken cancellationToken)
    {
        var user = currentUser.LoginUser ?? throw new NotLoginException("未登录，无法重投结果");
        var run = await runStore.FindByIdAsync(command.Id, cancellationToken);
        if (run is null || (!user.IsSuperAdmin && run.OwnerUserId != currentUser.UserId))
        {
            return false;
        }

        if (!SysAiAgentRun.TerminalStatuses.Contains(run.Status))
        {
            throw new ServiceException("仅已结束的运行可重投结果");
        }

        if (run.DeliveryStatus != SysAiAgentRun.DeliveryFailed)
        {
            throw new ServiceException("仅投递失败的运行需要重投");
        }

        var delivery = await deliverer.DeliverAsync(run, run.Status, run.ErrorCode, run.ErrorMessage,
            run.ResultSummary, cancellationToken);
        return delivery != SysAiAgentRun.DeliveryFailed;
    }
}
