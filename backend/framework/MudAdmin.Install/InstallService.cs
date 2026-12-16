using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Dtos.Install;
using MudAdmin.Application.Install;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Install;

/// <summary>
/// 安装向导端口门面：只做令牌/门禁/状态读写的编排，具体探测、规范化与执行全部下沉到协作类。
/// 失败一律转换为面向非技术客户的中文提示，技术细节只写安装日志。
/// </summary>
public sealed partial class InstallService(
    InstallAccessGate gate,
    InstallStatusService statusService,
    InstallProbeService probeService,
    InstallSpecNormalizer normalizer,
    InstallRunner runner,
    InstallJournal journal,
    ILogger<InstallService> logger) : IInstallService
{
    /// <summary>是否托管部署（环境变量/编排托管，向导不写配置）。</summary>
    public bool IsManagedMode => statusService.IsManagedMode;

    /// <summary>部署目录是否可写配置。</summary>
    public bool IsConfigWritable => statusService.IsConfigWritable;

    /// <summary>当前部署形态：single / managed。</summary>
    public string Mode => statusService.Mode;

    /// <inheritdoc />
    public async Task<InstallStatusVo> GetStatusAsync(string? token, bool localRequest,
        CancellationToken cancellationToken = default)
    {
        return await gate.RunExclusiveAsync(async ct =>
        {
            var state = await statusService.LoadOrDetectAsync(ct);
            return statusService.BuildStatus(state, token, localRequest);
        }, cancellationToken);
    }

    /// <summary>
    /// 启动期校正安装状态：已安装标记与部署连接配置不一致时重新开放安装入口，
    /// 避免"安装入口已关闭但数据库不可用"的死锁。
    /// </summary>
    public Task<InstallState> EnsureStateAsync(CancellationToken cancellationToken = default)
        => gate.RunExclusiveAsync(statusService.LoadOrDetectAsync, cancellationToken);

    /// <inheritdoc />
    public async Task<InstallPrecheckVo> PrecheckAsync(string? token, bool localRequest,
        CancellationToken cancellationToken = default)
    {
        return await gate.RunExclusiveAsync(async ct =>
        {
            var state = await statusService.LoadOrDetectAsync(ct);
            await gate.EnsureTokenAsync(state, token, localRequest, ct);
            return statusService.BuildPrecheckVo(localRequest);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<InstallTestResultVo> TestDatabaseAsync(InstallDatabaseBo database, string? token,
        bool localRequest, CancellationToken cancellationToken = default)
    {
        await AuthorizedStateAsync(token, localRequest, cancellationToken);
        var spec = InstallRequestMapper.NormalizeDatabase(database);
        var probe = await probeService.ProbeDatabaseAsync(spec, cancellationToken);
        await RecordProbeResultAsync("数据库", spec.Provider, $"{spec.Host}:{spec.Port}", probe.Success,
            probe.Message, probe.Advice, probe.Detail, cancellationToken);
        return new InstallTestResultVo(probe.Success, probe.Message, probe.Detail, probe.Advice);
    }

    /// <inheritdoc />
    public async Task<InstallTestResultVo> TestRedisAsync(InstallRedisBo redis, string? token, bool localRequest,
        CancellationToken cancellationToken = default)
    {
        await AuthorizedStateAsync(token, localRequest, cancellationToken);
        var spec = InstallRequestMapper.NormalizeRedis(redis);
        var probe = await probeService.ProbeRedisAsync(spec, cancellationToken);
        await RecordProbeResultAsync("缓存", "redis", $"{spec.Host}:{spec.Port}", probe.Success,
            probe.Message, probe.Advice, probe.Detail, cancellationToken);
        return new InstallTestResultVo(probe.Success, probe.Message, probe.Detail, probe.Advice);
    }

    /// <inheritdoc />
    public async Task<InstallVectorTestResultVo> TestVectorStoreAsync(InstallVectorTestBo? body, string? token,
        bool localRequest, CancellationToken cancellationToken = default)
    {
        var (database, vector) = await gate.RunExclusiveAsync(async ct =>
        {
            var state = await statusService.LoadOrDetectAsync(ct);
            await gate.EnsureTokenAsync(state, token, localRequest, ct);
            var spec = body?.Database is not null
                ? InstallRequestMapper.NormalizeDatabase(body.Database)
                : normalizer.ReadConfiguredConnection()?.Database
                  ?? throw new ServiceException("请先完成第 1 步的数据库配置，或改用部署配置中的连接");
            // 未显式提交向量配置时（托管部署 / 复用部署配置），直接校验部署文件中的现网设置
            var store = body?.VectorStore is not null
                ? InstallSpecNormalizer.NormalizeVectorStore(body.VectorStore, spec)
                : normalizer.ReadConfiguredVectorStore(spec);
            return (spec, store);
        }, cancellationToken);

        var probe = await probeService.ProbeVectorStoreAsync(database, vector, cancellationToken);
        await RecordProbeResultAsync("向量存储", probe.Provider, vector.Provider, probe.Success,
            probe.Message, probe.Advice, probe.Detail, cancellationToken);
        return new InstallVectorTestResultVo(probe.Success, probe.Message, probe.Detail, probe.Advice,
            probe.Provider, probe.ExtensionDetected, probe.ExtensionVersion);
    }

    /// <inheritdoc />
    public async Task<InstallStatusVo> ExecuteAsync(InstallExecuteBo request, string? token, bool localRequest,
        CancellationToken cancellationToken = default)
    {
        InstallRunContext? context = null;
        await gate.RunExclusiveAsync(async ct =>
        {
            var state = await statusService.LoadOrDetectAsync(ct);
            state = await gate.EnsureTokenAsync(state, token, localRequest, ct);
            if (state.Status == InstallStatuses.Installed || (state.Status == InstallStatuses.Installing && gate.IsRunActive))
            {
                return;
            }

            if (!request.Confirm)
            {
                throw new ServiceException("请先确认配置无误后再开始安装");
            }

            // 托管部署与"已手工配置连接串"两种情形都直接使用部署配置，不写回配置文件
            var useCurrentConfig = Mode == "managed" || request.UseCurrentConfig;
            var spec = useCurrentConfig
                ? normalizer.BuildConfiguredSpec(request.Admin, request.DemoData)
                : normalizer.NormalizeSpec(request);
            if (!InstallStateEvaluator.SameTarget(state.LastConfig, spec.Database))
            {
                state.DemoDataSeedStarted = false;
            }

            if (!spec.DemoData && !InstallStateEvaluator.CanDisableDemoData(state, spec.Database))
            {
                throw new ServiceException("上次安装已开始写入演示数据，不能在原数据库关闭演示开关");
            }

            // 仅允许上次已通过目标校验的未完成安装续跑；首次校验失败后重试不能绕过冲突保护
            var allowExistingTables = InstallStateEvaluator.CanResumeInterruptedInstall(state, spec.Database);
            var fingerprint = InstallStateEvaluator.Fingerprint(spec);
            if (!string.Equals(state.ConfigFingerprint, fingerprint, StringComparison.Ordinal))
            {
                state.Steps = InstallSteps.Create();
                state.SeedModules = [];
                state.ConfigFingerprint = fingerprint;
            }

            state.Status = InstallStatuses.Installing;
            state.AdminUserName = spec.Admin.UserName;
            state.DemoData = spec.DemoData;
            state.StartedAt = DateTimeOffset.UtcNow;
            state.CompletedAt = null;
            state.ErrorStepKey = null;
            state.ErrorCategory = null;
            state.ErrorMessage = null;
            state.ErrorAdvice = null;
            state.RequiresRestart = false;
            state.RestartHint = null;
            state.LastConfig = InstallStateEvaluator.ToConnectionState(spec.Database, spec.Redis);
            await journal.SaveStateAsync(state, ct);

            // 在持锁期间占位运行槽，避免并发请求把刚开始的安装误判为"上次任务已中断"
            if (!gate.TryBeginRun())
            {
                return;
            }

            var target = spec.Database.IsSqlite
                ? $"SQLite 文件 {spec.Database.Database}"
                : $"{spec.Database.Provider} {spec.Database.Host}:{spec.Database.Port}/{spec.Database.Database}";
            var source = useCurrentConfig ? "部署配置" : "向导填写";
            await journal.AppendLogAsync(
                $"开始安装：数据库 {target}，管理员 {spec.Admin.UserName}，连接配置来源：{source}", ct);
            context = new InstallRunContext(spec, state, allowExistingTables, useCurrentConfig, statusService.Version,
                Mode, IsConfigWritable);
        }, cancellationToken);

        // 释放短锁后启动后台任务；异常全部由 Runner 收敛为 failed 状态
        if (context is not null)
        {
            runner.Start(context, runSlotAcquired: true);
        }

        return await gate.RunExclusiveAsync(async ct =>
        {
            var current = await statusService.LoadOrDetectAsync(ct);
            return statusService.BuildStatus(current, token, localRequest);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<byte[]> GetReportAsync(string? token, bool localRequest,
        CancellationToken cancellationToken = default)
    {
        await AuthorizedStateAsync(token, localRequest, cancellationToken, allowInstalled: false);
        return await gate.RunExclusiveAsync(async ct =>
        {
            var state = await statusService.LoadOrDetectAsync(ct);
            return journal.BuildReportBytes(state, Mode, IsConfigWritable);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<byte[]> GetLogsAsync(string? token, bool localRequest,
        CancellationToken cancellationToken = default)
    {
        await AuthorizedStateAsync(token, localRequest, cancellationToken, allowInstalled: false);
        return await journal.ReadLogsAsync(cancellationToken);
    }

    /// <summary>读取状态并在需要时校验安装令牌（本机豁免与锁定策略由闸门统一处理）。</summary>
    private Task<InstallState> AuthorizedStateAsync(string? token, bool localRequest,
        CancellationToken cancellationToken, bool allowInstalled = true)
        => gate.RunExclusiveAsync(async ct =>
        {
            var state = await statusService.LoadOrDetectAsync(ct);
            return await gate.EnsureTokenAsync(state, token, localRequest, ct, allowInstalled);
        }, cancellationToken);

    /// <summary>连接测试结果落服务端日志；失败额外写安装日志，便于排障。</summary>
    private async Task RecordProbeResultAsync(string kind, string provider, string target, bool success,
        string message, string? advice, string? detail, CancellationToken cancellationToken)
    {
        if (success)
        {
            Log.LogProbePassed(logger, kind, target, detail);
            return;
        }

        Log.LogProbeFailed(logger, kind, target, message, advice);
        await journal.AppendLogAsync($"{kind}连接测试失败：{target}（{provider}）；{message}；{advice}",
            cancellationToken);
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "{Kind}连接测试通过：{Target} {Detail}")]
        public static partial void LogProbePassed(ILogger logger, string kind, string target, string? detail);

        [LoggerMessage(Level = LogLevel.Warning, Message = "{Kind}连接测试失败：{Target}；{Message}；{Advice}")]
        public static partial void LogProbeFailed(ILogger logger, string kind, string target, string message,
            string? advice);
    }
}
