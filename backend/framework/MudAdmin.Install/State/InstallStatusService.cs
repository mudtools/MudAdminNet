using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Dtos.Install;

namespace MudAdmin.Install;

/// <summary>
/// 安装状态加载与校正：已安装标记与部署连接/数据库事实不一致时重新开放安装入口；
/// 组装状态与预检 VO。只经探针端口判定数据库事实，不直接写 SQL。
/// </summary>
public sealed partial class InstallStatusService(
    InstallStateStore store,
    IOptions<InstallOptions> options,
    InstallSpecNormalizer normalizer,
    InstallProbeService probeService,
    IRuntimeConfigurationReloader reloader,
    TimeProvider timeProvider,
    ILogger<InstallStatusService> logger)
{
    private readonly Lazy<bool> _configWritable = new(() => ProbeConfigWritable(options));

    /// <summary>是否托管部署（环境变量/编排托管，向导不写配置）。</summary>
    public bool IsManagedMode => options.Value.ManagedMode
        ?? (string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true",
                StringComparison.OrdinalIgnoreCase)
            || string.Equals(Environment.GetEnvironmentVariable("MUDADMIN_INSTALL_MODE"), "managed",
                StringComparison.OrdinalIgnoreCase));

    /// <summary>部署目录是否可写配置。</summary>
    public bool IsConfigWritable => _configWritable.Value;

    /// <summary>当前部署形态：single / managed。</summary>
    public string Mode => IsManagedMode || !IsConfigWritable ? "managed" : "single";

    /// <summary>完成态写入的产品版本（来自部署配置）。</summary>
    public string Version => options.Value.Version;

    /// <summary>读取状态并按需校正（已安装标记与部署事实双向对齐）。</summary>
    public async Task<InstallState> LoadOrDetectAsync(CancellationToken cancellationToken)
    {
        var state = await store.ReadAsync(cancellationToken);
        if (state is not null)
        {
            if (state.Status == InstallStatuses.Installed)
            {
                if (state.RequiresRestart)
                {
                    // 待重启时进程内仍是旧连接，不能用旧配置否定已写入的安装目标。
                    if (await RestartTargetAppliedAsync(state, cancellationToken))
                    {
                        state.RequiresRestart = false;
                        state.RestartHint = null;
                        await store.WriteAsync(state, cancellationToken);
                    }

                    return state;
                }

                var configured = normalizer.ReadConfiguredConnection();
                if (configured is null || !InstallStateEvaluator.InstalledTargetMatches(state, configured.Database))
                {
                    InstallStateEvaluator.ResetToNotInstalled(state);
                    await store.WriteAsync(state, cancellationToken);
                    Log.LogTargetChanged(logger, state.Token);
                }
                else if (await IsInstalledDatabaseMissingAsync(configured.Database, cancellationToken))
                {
                    InstallStateEvaluator.ResetToNotInstalled(state);
                    await store.WriteAsync(state, cancellationToken);
                    Log.LogDatabaseMissing(logger, state.Token);
                }
            }
            else if (state.Status == InstallStatuses.NotInstalled)
            {
                // 反向校正：安装记录尚未开始（notInstalled）但部署配置里的库已完成过安装
                // （运维预先注入连接串/从旧部署带回了 install-state.json）时，以数据库事实为准。
                // 前端安装门禁直接按本状态判定，状态一旦说谎就会把可正常使用的部署挡在初始化向导里。
                var configured = normalizer.ReadConfiguredConnection();
                if (configured is not null && await InstallProbeService.DetectInstalledDatabaseAsync(configured.Database,
                        cancellationToken))
                {
                    state.Status = InstallStatuses.Installed;
                    state.CompletedAt = timeProvider.GetUtcNow();
                    state.RequiresRestart = false;
                    state.LastConfig = InstallStateEvaluator.ToConnectionState(configured.Database, configured.Redis);
                    foreach (var step in state.Steps)
                    {
                        step.Status = InstallStepStatuses.Success;
                    }

                    await store.WriteAsync(state, cancellationToken);
                    Log.LogAdjustedByDatabaseFact(logger, configured.Database.Provider, configured.Database.Database);
                }
            }

            return state;
        }

        var current = normalizer.ReadConfiguredConnection();
        if (current is not null && await InstallProbeService.DetectInstalledDatabaseAsync(current.Database, cancellationToken))
        {
            state = new InstallState
            {
                Status = InstallStatuses.Installed,
                Steps = InstallSteps.Create(),
                CompletedAt = timeProvider.GetUtcNow(),
                Version = options.Value.Version,
                RequiresRestart = false,
                LastConfig = InstallStateEvaluator.ToConnectionState(current.Database, current.Redis)
            };
            foreach (var step in state.Steps)
            {
                step.Status = InstallStepStatuses.Success;
            }

            await store.WriteAsync(state, cancellationToken);
            return state;
        }

        return await store.EnsureAsync(cancellationToken);
    }

    /// <summary>组装状态 VO（字段口径与历史实现一致）。</summary>
    public InstallStatusVo BuildStatus(InstallState state, string? token, bool localRequest)
    {
        var now = timeProvider.GetUtcNow();
        var locked = state.LockedUntil.HasValue && state.LockedUntil.Value > now;
        var verified = state.Status == InstallStatuses.Installed
                       || (localRequest && options.Value.AllowLocalTokenBypass)
                       || InstallAccessGate.TokenMatches(token, state.Token);

        var steps = InstallSteps.Create();
        foreach (var step in steps)
        {
            var saved = state.Steps.FirstOrDefault(s => s.Key == step.Key);
            step.Status = saved?.Status ?? InstallStepStatuses.Pending;
            step.Message = saved?.Message;
            step.ElapsedMs = saved?.ElapsedMs;
        }

        var error = state.ErrorMessage is null || state.Status != InstallStatuses.Failed
            ? null
            : new InstallErrorVo(state.ErrorStepKey ?? string.Empty, state.ErrorCategory ?? "internal",
                state.ErrorMessage, state.ErrorAdvice ?? "请根据提示处理后重试。");

        var configured = normalizer.ReadConfiguredConnection();

        return new InstallStatusVo(
            state.Status,
            Mode,
            IsConfigWritable,
            !localRequest && state.Status != InstallStatuses.Installed,
            verified,
            locked,
            state.LockedUntil,
            state.AdminUserName,
            state.Version,
            state.StartedAt,
            state.CompletedAt,
            steps.Select(s => new InstallStepVo(s.Key, s.Name, s.Status, s.Message, s.ElapsedMs)).ToList(),
            error,
            state.RequiresRestart,
            state.RestartHint,
            ResolveConnectionVo(state, configured),
            configured is not null,
            state.DemoData,
            state.SecretsProvisioned,
            // 已安装回显安装结果；未安装时回显部署配置中的当前值，托管/复用配置的只读展示才不会误显示 BuiltIn
            state.VectorStoreProvider ?? normalizer.ResolveVectorStoreProviderForStatus());
    }

    /// <summary>组装环境预检 VO（令牌校验由门面/闸门完成）。</summary>
    public InstallPrecheckVo BuildPrecheckVo(bool localRequest)
    {
        var items = new List<InstallPrecheckItemVo>
        {
            new("mode", "部署形态", "pass",
                Mode == "single" ? "单机部署：向导可写入连接配置" : "容器/托管部署：连接配置由部署环境管理"),
            new("configWritable", "配置写入能力", IsConfigWritable ? "pass" : "warn",
                IsConfigWritable ? "部署目录可写" : "部署目录只读，安装完成后需由运维修改环境变量并重启"),
            new("database", "数据库驱动能力", "pass", "当前版本支持 MySQL / SQL Server / PostgreSQL / Oracle / SQLite")
        };

        var configured = normalizer.ReadConfiguredConnection();
        if (configured is not null)
        {
            items.Add(new("connection", "部署连接配置", "pass",
                "已检测到部署配置中的数据库与缓存连接，可直接用于初始化（无需重新填写密码）"));
        }

        var now = timeProvider.GetUtcNow();
        items.Add(new("clock", "服务时间", "pass", $"服务器时间：{now:yyyy-MM-dd HH:mm:ss zzz}"));
        items.Add(new("token", "安装令牌", "pass", localRequest ? "本机访问，可免令牌" : "令牌校验通过"));

        return new InstallPrecheckVo(Mode, IsConfigWritable, !localRequest, true, now, items);
    }

    /// <summary>
    /// 优先返回上次安装记录；否则回显部署配置中已有的连接信息（手工配置的连接串/环境变量），
    /// 前端据此提供“直接使用部署配置初始化”的选项，免去重新填写密码。
    /// </summary>
    internal static InstallConnectionVo? ResolveConnectionVo(InstallState state, ConfiguredConnection? configured)
    {
        if (state.LastConfig is not null)
        {
            return InstallStateEvaluator.ToConnectionVo(state.LastConfig);
        }

        if (configured is null)
        {
            return null;
        }

        var database = configured.Database;
        var redis = configured.Redis;
        return new InstallConnectionVo(
            database.Host,
            database.IsSqlite ? null : database.Port,
            database.Database,
            database.UserName,
            redis.Host, redis.Port, redis.Database,
            database.Provider);
    }

    /// <summary>
    /// 已安装标记是否已失去部署配置支撑：缺少连接配置、SQLite 指向的库文件已不存在，
    /// 或配置指向的网络库已被删除（实例/数据卷重建后残留 install-state.json 的场景）。
    /// 网络库只在探活**明确**回答"库不存在"时才判定缺失；连不上、认证失败、超时、方言不支持
    /// 一律按"库仍在"处理，避免数据库短暂不可用时误把已安装系统打回安装向导。
    /// </summary>
    private async Task<bool> RestartTargetAppliedAsync(InstallState state, CancellationToken cancellationToken)
    {
        var configured = normalizer.ReadConfiguredConnection();
        if (configured is null || state.LastConfig is null
            || !InstallStateEvaluator.SameTarget(state.LastConfig, configured.Database)
            || !string.Equals(state.LastConfig.RedisHost, configured.Redis.Host, StringComparison.OrdinalIgnoreCase)
            || state.LastConfig.RedisPort != configured.Redis.Port
            || state.LastConfig.RedisDatabase != configured.Redis.Database)
        {
            return false;
        }

        if (!await InstallProbeService.DetectInstalledDatabaseAsync(configured.Database, cancellationToken))
        {
            return false;
        }

        var reloaded = await reloader.ReloadAsync(cancellationToken);
        // 订阅处理器未就绪不算"已应用"：降级状态下把已安装标记打回安装向导，避免监控/推送静默不可用
        return reloaded is
        {
            Success: true,
            ConfigurationReloaded: true,
            DatabaseReady: true,
            CacheReady: true,
            CacheHandlersReady: true
        };
    }

    private async Task<bool> IsInstalledDatabaseMissingAsync(DbSpec spec, CancellationToken cancellationToken)
    {
        if (spec.IsSqlite)
        {
            return !File.Exists(spec.Database);
        }

        return !await probeService.DatabaseExistsAsync(spec, cancellationToken);
    }

    private static bool ProbeConfigWritable(IOptions<InstallOptions> options)
    {
        try
        {
            Directory.CreateDirectory(options.Value.ContentRoot);
            var probe = Path.Combine(options.Value.ContentRoot, $".install-write-probe-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "检测到已安装标记但部署数据库不可用（连接配置缺失或库已不存在），已重新开放安装入口。安装令牌：{Token}")]
        public static partial void LogDatabaseMissing(ILogger logger, string token);

        [LoggerMessage(Level = LogLevel.Warning, Message = "部署数据库目标已变化或安装记录缺少目标信息，已重新开放安装入口。安装令牌：{Token}")]
        public static partial void LogTargetChanged(ILogger logger, string token);

        [LoggerMessage(Level = LogLevel.Information, Message = "安装记录为未安装，但部署库已完成过安装，已按数据库事实校正为已安装：{Provider} {Database}")]
        public static partial void LogAdjustedByDatabaseFact(ILogger logger, string provider, string database);
    }
}
