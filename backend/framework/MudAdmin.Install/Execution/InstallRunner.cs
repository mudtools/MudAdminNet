using System.Diagnostics;

using Microsoft.Extensions.Logging;

using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Install;

/// <summary>
/// 后台安装编排：按目录顺序执行步骤，维护步骤状态与日志；失败收敛为可重试状态，全部成功后写安装标记。
/// 只在开始/结束的短临界区持门禁锁，步骤执行期间状态接口保持可读。
/// </summary>
public sealed partial class InstallRunner(InstallAccessGate gate, InstallStepCatalog catalog, InstallJournal journal,
    InstallDatabaseProvisioner provisioner, ILogger<InstallRunner> logger)
{
    /// <summary>启动后台安装任务并立即返回；异常由后台收敛为 failed 状态，不向外抛。</summary>
    public void Start(InstallRunContext context, bool runSlotAcquired)
        => _ = Task.Run(() => RunAsync(context, runSlotAcquired, CancellationToken.None), CancellationToken.None);

    /// <summary>执行一次完整安装（后台任务调用）；结束后一定释放运行槽。</summary>
    /// <param name="runSlotAcquired">门面的持锁启动路径已占用运行槽时为 true，避免重复占位。</param>
    public async Task RunAsync(InstallRunContext context, bool runSlotAcquired, CancellationToken cancellationToken)
    {
        if (!runSlotAcquired && !gate.TryBeginRun())
        {
            // 门面已用同一把锁拦截并发启动，走到这里说明状态被并发修改，按“进行中”处理
            Log.LogRunActive(logger);
            return;
        }

        var state = context.State;
        var spec = context.Spec;
        try
        {
            foreach (var step in catalog.Ordered)
            {
                await RunStepAsync(context, step, cancellationToken);
            }

            // 只有管理员、配置、启动同步与运行期自检全部通过后才写安装标记
            await provisioner.MarkInstallCompletedAsync(spec, cancellationToken);
            var completed = await CompleteAsync(context, cancellationToken);
            // 报告与收尾日志不占用门禁锁，避免阻塞前端状态轮询
            await journal.WriteReportAsync(completed, context.Mode, context.ConfigWritable, cancellationToken);
            await journal.AppendLogAsync("安装完成", cancellationToken);
            Log.LogInstalled(logger, spec.Admin.UserName);
        }
        catch (InstallStepException ex)
        {
            await MarkFailedAsync(context, ex, cancellationToken);
        }
        catch (Exception ex)
        {
            Log.LogUnexpectedError(logger, ex);
            await MarkFailedAsync(context,
                new InstallStepException("internal", "安装过程中发生未预期错误", "请下载安装日志并联系技术支持。", ex),
                cancellationToken);
        }
        finally
        {
            gate.EndRun();
        }
    }

    private async Task RunStepAsync(InstallRunContext context, IInstallStep step, CancellationToken cancellationToken)
    {
        var state = context.State;
        var stepState = state.Steps.FirstOrDefault(s => s.Key == step.Key);
        if (stepState is null)
        {
            stepState = new InstallStepState { Key = step.Key, Name = step.Key };
            state.Steps.Add(stepState);
        }

        // 重试时跳过已成功步骤；写配置 + 自检例外（ForceRunOnRetry）——它们要对当前进程生效
        if (stepState.Status == InstallStepStatuses.Success && !step.ForceRunOnRetry)
        {
            return;
        }

        stepState.Status = InstallStepStatuses.Running;
        stepState.Message = null;
        await journal.SaveStateAsync(state, cancellationToken);

        var stopwatch = Stopwatch.StartNew();
        try
        {
            var message = await step.ExecuteAsync(context, cancellationToken);
            stepState.Status = InstallStepStatuses.Success;
            stepState.Message = message;
        }
        catch (Exception ex)
        {
            stepState.Status = InstallStepStatuses.Failed;
            stepState.Message = ex is InstallStepException stepException
                ? stepException.Message
                : "安装步骤执行失败";
            stopwatch.Stop();
            stepState.ElapsedMs = stopwatch.ElapsedMilliseconds;
            await journal.SaveStateAsync(state, cancellationToken);
            await journal.AppendLogAsync($"步骤失败：{stepState.Name}（{ex.GetType().Name}）{ex.Message}",
                cancellationToken);

            if (ex is InstallStepException stepFailure)
            {
                stepFailure.StepKey = step.Key;
                throw;
            }

            Log.LogStepFailed(logger, ex, step.Key);
            throw new InstallStepException("internal", "安装步骤执行失败", "请下载安装日志并联系技术支持。", ex)
            {
                StepKey = step.Key
            };
        }

        stopwatch.Stop();
        stepState.ElapsedMs = stopwatch.ElapsedMilliseconds;
        await journal.SaveStateAsync(state, cancellationToken);
        await journal.AppendLogAsync($"步骤完成：{stepState.Name}（{stopwatch.ElapsedMilliseconds} ms）{stepState.Message}",
            cancellationToken);
    }

    /// <summary>在短临界区内把状态收敛为已安装并返回最终快照（供锁外写报告）。</summary>
    private async Task<InstallState> CompleteAsync(InstallRunContext context, CancellationToken cancellationToken)
    {
        return await gate.RunExclusiveAsync(async ct =>
        {
            var state = await journal.LoadStateAsync(ct) ?? context.State;
            state.Status = InstallStatuses.Installed;
            state.CompletedAt = DateTimeOffset.UtcNow;
            state.AdminUserName = context.Spec.Admin.UserName;
            state.Version = context.Version;
            state.DemoData = context.Spec.DemoData;
            state.SecretsProvisioned = context.SecretsProvisioned;
            state.VectorStoreProvider = context.Spec.VectorStore.Provider;
            // 复用部署配置时运行期连接本来就指向新库；写文件时以热加载结果为准。
            // 向量存储是启动期快照，即使热加载成功也必须重启才生效。
            state.RequiresRestart = (!context.UseCurrentConfig && !context.ReloadOk) || context.VectorChanged;
            state.RestartHint = InstallStateEvaluator.BuildRestartHint(context.UseCurrentConfig, context.ReloadOk,
                context.VectorChanged, context.Spec.VectorStore.Provider);
            await journal.SaveStateAsync(state, ct);
            return state;
        }, cancellationToken);
    }

    /// <summary>失败收敛：门禁锁内落 failed 字段，锁外追加失败日志并告警（与旧实现口径一致）。</summary>
    private async Task MarkFailedAsync(InstallRunContext context, InstallStepException exception,
        CancellationToken cancellationToken)
    {
        await gate.RunExclusiveAsync(async ct =>
        {
            var current = await journal.LoadStateAsync(ct) ?? context.State;
            await journal.WriteFailedAsync(current, exception, ct);
        }, cancellationToken);

        await journal.AppendLogAsync($"安装失败：{exception.Message}；建议：{exception.Advice}", cancellationToken);
        Log.LogInstallFailed(logger, exception.InnerException ?? exception, exception.Message);
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "已有安装任务正在执行，忽略本次启动请求")]
        public static partial void LogRunActive(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "安装完成，超级管理员：{AdminUserName}")]
        public static partial void LogInstalled(ILogger logger, string adminUserName);

        [LoggerMessage(Level = LogLevel.Warning, Message = "安装失败：{Message}")]
        public static partial void LogInstallFailed(ILogger logger, Exception exception, string? message);

        [LoggerMessage(Level = LogLevel.Error, Message = "安装步骤执行失败：{StepKey}")]
        public static partial void LogStepFailed(ILogger logger, Exception exception, string stepKey);

        [LoggerMessage(Level = LogLevel.Error, Message = "安装过程中发生未预期错误")]
        public static partial void LogUnexpectedError(ILogger logger, Exception exception);
    }
}
