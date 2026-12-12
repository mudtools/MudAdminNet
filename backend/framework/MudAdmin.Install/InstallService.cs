using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Dtos.Install;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.Install;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Install;

/// <summary>
/// 安装向导实现：状态文件不依赖数据库，安装过程使用用户填写的连接参数动态构建 FreeSql 实例。
/// 失败一律转换为面向非技术客户的中文提示，技术细节只写安装日志。
/// </summary>
public sealed partial class InstallService : IInstallService, IDisposable
{
    private const int TokenFailureLimit = 5;
    private static readonly TimeSpan TokenLockDuration = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(10);


    private static readonly JsonSerializerOptions ReportJsonOptions = JsonDefaults.LocalFile;

    private readonly InstallOptions _options;
    private readonly InstallStateStore _store;
    private readonly IConfiguration _configuration;
    private readonly ILogger<InstallService> _logger;
    private readonly ModuleSeedSynchronizer _seedSynchronizer;
    private readonly DemoDataSeeder _demoSeeder;
    private readonly IPasswordVerifier _passwordVerifier;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IRuntimeConfigurationReloader _reloader;
    private readonly StartupDataSynchronizer _startupSynchronizer;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lazy<bool> _configWritable;
    private int _activeRun;
    private int _disposed;

    public InstallService(
        IOptions<InstallOptions> options,
        InstallStateStore store,
        IConfiguration configuration,
        ILogger<InstallService> logger,
        ModuleSeedSynchronizer seedSynchronizer,
        DemoDataSeeder demoSeeder,
        IPasswordVerifier passwordVerifier,
        IServiceScopeFactory scopeFactory,
        IRuntimeConfigurationReloader reloader,
        StartupDataSynchronizer startupSynchronizer)
    {
        _options = options.Value;
        _store = store;
        _configuration = configuration;
        _logger = logger;
        _seedSynchronizer = seedSynchronizer;
        _demoSeeder = demoSeeder;
        _passwordVerifier = passwordVerifier;
        _scopeFactory = scopeFactory;
        _reloader = reloader;
        _startupSynchronizer = startupSynchronizer;
        _configWritable = new Lazy<bool>(ProbeConfigWritable);
    }

    /// <summary>释放本实例创建的安装并发闸门；注入的存储与同步服务由 DI 单独释放。</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _gate.Dispose();
        }
    }

    /// <summary>是否托管部署（环境变量/编排托管，向导不写配置）。</summary>
    public bool IsManagedMode => _options.ManagedMode
        ?? (string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(Environment.GetEnvironmentVariable("MUDADMIN_INSTALL_MODE"), "managed", StringComparison.OrdinalIgnoreCase));

    /// <summary>部署目录是否可写配置。</summary>
    public bool IsConfigWritable => _configWritable.Value;

    /// <summary>当前部署形态：single / managed。</summary>
    public string Mode => IsManagedMode || !IsConfigWritable ? "managed" : "single";

    /// <inheritdoc />
    public async Task<InstallStatusVo> GetStatusAsync(string? token, bool localRequest, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var state = await LoadOrDetectAsync(cancellationToken);
            return BuildStatus(state, token, localRequest);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 启动期校正安装状态：已安装标记与部署连接配置不一致（如 appsettings.Install.json 丢失、
    /// SQLite 文件未随发布带出）时重新开放安装入口，避免"安装入口已关闭但数据库不可用"的死锁。
    /// </summary>
    public async Task<InstallState> EnsureStateAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await LoadOrDetectAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<InstallPrecheckVo> PrecheckAsync(string? token, bool localRequest, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var state = await LoadOrDetectAsync(cancellationToken);
            state = await RequireTokenAsync(state, token, localRequest, cancellationToken);

            var items = new List<InstallPrecheckItemVo>
            {
                new("mode", "部署形态", "pass", Mode == "single" ? "单机部署：向导可写入连接配置" : "容器/托管部署：连接配置由部署环境管理"),
                new("configWritable", "配置写入能力", IsConfigWritable ? "pass" : "warn",
                    IsConfigWritable ? "部署目录可写" : "部署目录只读，安装完成后需由运维修改环境变量并重启"),
                new("database", "数据库驱动能力", "pass", "当前版本支持 MySQL / SQL Server / PostgreSQL / Oracle / SQLite")
            };

            var configured = ReadConfiguredConnection();
            if (configured is not null)
            {
                items.Add(new("connection", "部署连接配置", "pass",
                    "已检测到部署配置中的数据库与缓存连接，可直接用于初始化（无需重新填写密码）"));
            }

            items.Add(new("clock", "服务时间", "pass", $"服务器时间：{DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss zzz}"));
            items.Add(new("token", "安装令牌", "pass", localRequest ? "本机访问，可免令牌" : "令牌校验通过"));

            return new InstallPrecheckVo(Mode, IsConfigWritable, !localRequest, true, DateTimeOffset.UtcNow, items);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<InstallTestResultVo> TestDatabaseAsync(InstallDatabaseBo database, string? token, bool localRequest,
        CancellationToken cancellationToken = default)
    {
        DbSpec spec;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var state = await LoadOrDetectAsync(cancellationToken);
            await RequireTokenAsync(state, token, localRequest, cancellationToken);
            spec = NormalizeDatabase(database);
        }
        finally
        {
            _gate.Release();
        }

        var probe = await ProbeDatabaseAsync(spec, cancellationToken);
        // 连接测试结果必须落日志：响应体里的中文提示只在向导页面上可见，
        // 排障时（例如"账号或密码不正确"）需要能从 api 日志/安装日志直接定位到主机、账号与原因。
        if (probe.Success)
        {
            Log.LogInformation1(_logger, spec.Provider, spec.Host, spec.Port, probe.Detail);
        }
        else
        {
            Log.LogWarning2(_logger, spec.Provider, spec.Host, spec.Port, spec.UserName, probe.Message, probe.Advice);
            await AppendLogAsync(
                $"数据库连接测试失败：{spec.Provider} {spec.Host}:{spec.Port} 用户={spec.UserName}；{probe.Message}；{probe.Advice}",
                cancellationToken);
        }

        return new InstallTestResultVo(probe.Success, probe.Message, probe.Detail, probe.Advice);
    }

    /// <inheritdoc />
    public async Task<InstallTestResultVo> TestRedisAsync(InstallRedisBo redis, string? token, bool localRequest,
        CancellationToken cancellationToken = default)
    {
        RedisSpec spec;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var state = await LoadOrDetectAsync(cancellationToken);
            await RequireTokenAsync(state, token, localRequest, cancellationToken);
            spec = NormalizeRedis(redis);
        }
        finally
        {
            _gate.Release();
        }

        var probe = await ProbeRedisAsync(spec, cancellationToken);
        if (probe.Success)
        {
            Log.LogInformation3(_logger, spec.Host, spec.Port, probe.Detail);
        }
        else
        {
            Log.LogWarning4(_logger, spec.Host, spec.Port, probe.Message, probe.Advice);
            await AppendLogAsync(
                $"缓存连接测试失败：{spec.Host}:{spec.Port}；{probe.Message}；{probe.Advice}", cancellationToken);
        }

        return new InstallTestResultVo(probe.Success, probe.Message, probe.Detail, probe.Advice);
    }

    /// <inheritdoc />
    public async Task<InstallStatusVo> ExecuteAsync(InstallExecuteBo request, string? token, bool localRequest,
        CancellationToken cancellationToken = default)
    {
        InstallSpec spec;
        InstallState state;
        var allowExistingTables = false;
        var useCurrentConfig = false;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            state = await LoadOrDetectAsync(cancellationToken);
            state = await RequireTokenAsync(state, token, localRequest, cancellationToken);

            if (state.Status == InstallStatuses.Installed)
            {
                return BuildStatus(state, token, localRequest);
            }
            // 同一时刻只允许一个安装任务；上次任务被中断（无活动执行器）时允许重新开始
            if (state.Status == InstallStatuses.Installing && Volatile.Read(ref _activeRun) == 1)
            {
                return BuildStatus(state, token, localRequest);
            }
            if (!request.Confirm)
            {
                throw new ServiceException("请先确认配置无误后再开始安装");
            }

            // 托管部署与“已手工配置连接串”两种情形都直接使用部署配置，不写回配置文件
            useCurrentConfig = Mode == "managed" || request.UseCurrentConfig;
            spec = useCurrentConfig
                ? BuildConfiguredSpec(request.Admin, request.DemoData)
                : NormalizeSpec(request);
            if (!SameTarget(state.LastConfig, spec.Database))
            {
                state.DemoDataSeedStarted = false;
            }

            if (!spec.DemoData && !CanDisableDemoData(state, spec.Database))
            {
                throw new ServiceException("上次安装已开始写入演示数据，不能在原数据库关闭演示开关");
            }

            // 仅允许上次已通过目标校验的未完成安装续跑；首次校验失败后重试不能绕过冲突保护。
            allowExistingTables = CanResumeInterruptedInstall(state, spec.Database);
            var fingerprint = Fingerprint(spec);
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
            state.LastConfig = ToConnectionState(spec.Database, spec.Redis);
            await _store.WriteAsync(state, cancellationToken);
            // 在持锁期间置位，避免并发请求把刚开始的安装误判为“上次任务已中断”
            Interlocked.Exchange(ref _activeRun, 1);
            var target = spec.Database.IsSqlite
                ? $"SQLite 文件 {spec.Database.Database}"
                : $"{spec.Database.Provider} {spec.Database.Host}:{spec.Database.Port}/{spec.Database.Database}";
            var source = useCurrentConfig ? "部署配置" : "向导填写";
            await AppendLogAsync($"开始安装：数据库 {target}，管理员 {spec.Admin.UserName}，连接配置来源：{source}",
                cancellationToken);
        }
        finally
        {
            _gate.Release();
        }

        _ = Task.Run(() => RunInstallAsync(spec, allowExistingTables, useCurrentConfig, CancellationToken.None),
            CancellationToken.None);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            state = await _store.ReadAsync(cancellationToken) ?? state;
            return BuildStatus(state, token, localRequest);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<byte[]> GetReportAsync(string? token, bool localRequest, CancellationToken cancellationToken = default)
    {
        await RequireDownloadAccessAsync(token, localRequest, cancellationToken);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var state = await _store.ReadAsync(cancellationToken);
            var report = BuildReport(state);
            return Encoding.UTF8.GetBytes(JsonSerializer.Serialize(report, ReportJsonOptions));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<byte[]> GetLogsAsync(string? token, bool localRequest, CancellationToken cancellationToken = default)
    {
        await RequireDownloadAccessAsync(token, localRequest, cancellationToken);

        if (!File.Exists(_options.LogFile))
        {
            return Encoding.UTF8.GetBytes("暂无安装日志。" + Environment.NewLine);
        }

        var text = await File.ReadAllTextAsync(_options.LogFile, cancellationToken);
        return Encoding.UTF8.GetBytes(text);
    }

    /// <summary>日志/报告包含连接信息，安装完成后仍要求令牌或本机访问。</summary>
    private async Task RequireDownloadAccessAsync(string? token, bool localRequest, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var state = await LoadOrDetectAsync(cancellationToken);
            await RequireTokenAsync(state, token, localRequest, cancellationToken, allowInstalled: false);
        }
        finally
        {
            _gate.Release();
        }
    }

    internal static bool CanResumeInterruptedInstall(InstallState state, DbSpec database)
        => state.Status is InstallStatuses.Failed or InstallStatuses.Installing
           && SameTarget(state.LastConfig, database)
           && state.Steps.Any(step => step.Key == InstallSteps.Validate
                                      && step.Status == InstallStepStatuses.Success);

    /// <summary>已安装状态必须记录了与当前部署配置一致的数据库目标。</summary>
    internal static bool InstalledTargetMatches(InstallState state, DbSpec database)
        => state.LastConfig is not null && SameTarget(state.LastConfig, database);

    internal static bool CanDisableDemoData(InstallState state, DbSpec database)
        => !SameTarget(state.LastConfig, database)
           || (!state.DemoDataSeedStarted
               && (!state.DemoData
                   || !state.Steps.Any(step => step.Key == InstallSteps.Seed
                                               && step.Status != InstallStepStatuses.Pending)));

    // ———————————————————— 执行编排 ————————————————————

    private async Task RunInstallAsync(InstallSpec spec, bool allowExistingTables, bool useCurrentConfig,
        CancellationToken cancellationToken)
    {
        InstallState state;
        try
        {
            state = await _store.ReadAsync(cancellationToken) ?? new InstallState();
        }
        catch (Exception ex)
        {
            Log.LogError5(_logger, ex);
            Interlocked.Exchange(ref _activeRun, 0);
            return;
        }

        try
        {
            await RunStepAsync(state, InstallSteps.Validate, async () =>
            {
                var probe = await ProbeDatabaseAsync(spec.Database, cancellationToken);
                if (!probe.Success)
                {
                    throw new InstallStepException(probe.Category ?? "network", probe.Message, probe.Advice);
                }
                if (probe.Installed && !allowExistingTables)
                {
                    throw new InstallStepException("conflict", "该数据库已完成安装，不能重复安装",
                        "请直接使用已有账号登录；如需重新安装，请由运维使用全新的数据库。");
                }
                var tableNotice = string.Empty;
                if (probe.TableCount > 0 && !allowExistingTables)
                {
                    // 连接配置已手工填写时，服务可能先于安装启动并按 CodeFirst 自动同步出空表；
                    // 只要现有表全部属于本系统映射，即按“空库初始化”处理，缺失数据由幂等步骤补齐；
                    // 出现任何非本系统表仍阻断，避免覆盖他人数据（PRD D6）。
                    if (!await OnlyEmptyOwnTablesAsync(spec.Database, cancellationToken))
                    {
                        throw new InstallStepException("conflict", "目标数据库已存在陌生数据表或业务数据，为避免覆盖现有数据已停止安装",
                            "请使用一个全新的数据库；如确认要使用该数据库，请先由运维备份并清理其中的业务表。");
                    }

                    tableNotice = $"（检测到本系统自动同步生成的空表 {probe.TableCount} 张，将按缺失补齐初始化）";
                }

                var redis = await ProbeRedisAsync(spec.Redis, cancellationToken);
                if (!redis.Success)
                {
                    throw new InstallStepException(redis.Category ?? "network", redis.Message, redis.Advice);
                }

                ValidateAdmin(spec.Admin);
                return "配置校验通过" + tableNotice;
            }, cancellationToken);

            await RunStepAsync(state, InstallSteps.Database, async () =>
            {
                await EnsureDatabaseAsync(spec.Database, cancellationToken);
                return spec.Database.AutoCreate ? "数据库已就绪（不存在时已自动创建）" : "数据库已存在";
            }, cancellationToken);

            // 向量存储校验（PRD-22 D8）：只检测与连通性验证，不写文件、不做 DDL；
            // PgVector 缺扩展在此阻断，避免装完才发现不可用。
            await RunStepAsync(state, InstallSteps.VectorStore, async () =>
            {
                var probe = await ProbeVectorStoreAsync(spec.Database, spec.VectorStore, cancellationToken);
                if (!probe.Success)
                {
                    // PgVector 缺扩展/连不上必须阻断；Qdrant 属可选增强，允许先装完再补服务（决策 D4）
                    if (string.Equals(spec.VectorStore.Provider, AiVectorStoreOptions.PgVector, StringComparison.Ordinal))
                    {
                        throw new InstallStepException("vector", probe.Message, probe.Advice);
                    }

                    return $"向量存储 {spec.VectorStore.Provider}：{probe.Message}（不阻断安装，服务就绪后需重启复验）";
                }

                return $"向量存储 {spec.VectorStore.Provider}：{probe.Message}";
            }, cancellationToken);

            await RunStepAsync(state, InstallSteps.Schema, async () =>
            {
                using var fsql = BuildInstallSql(spec.Database);
                var types = FreeSqlEntityMappings.ConfiguredTypes.ToArray();
                fsql.CodeFirst.SyncStructure(types);
                var quartzMessage = await InitializeQuartzSchemaAsync(spec.Database, cancellationToken);
                return $"数据表结构已同步（{types.Length} 个实体）{quartzMessage}";
            }, cancellationToken);

            if (spec.DemoData)
            {
                state.DemoDataSeedStarted = true;
                await SaveStateAsync(state, cancellationToken);
            }

            await RunStepAsync(state, InstallSteps.Seed, async () =>
            {
                using var fsql = BuildInstallSql(spec.Database);
                return await SeedBaseDataAsync(state, fsql, spec.DemoData, cancellationToken);
            }, cancellationToken);

            await RunStepAsync(state, InstallSteps.Admin, async () =>
            {
                using var fsql = BuildInstallSql(spec.Database);
                return await SeedAdminAsync(fsql, spec.Admin, spec.DemoData, cancellationToken);
            }, cancellationToken);

            // 热加载是否成功：失败只降级为"需重启"，不把已完成的安装标记为失败
            var reloadOk = false;
            // 本次安装是否自动生成了部署密钥（完成页据此提示备份配置文件）
            var secretsProvisioned = false;
            // 向量配置相对运行期当前值是否变化：必须在写文件与热加载之前取样，否则读到的已是新值
            var vectorChanged = false;

            await RunStepAsync(state, InstallSteps.Config, async () =>
            {
                // 复用部署配置（含托管部署：Mode=managed 时 useCurrentConfig 恒为 true）无需写文件
                if (useCurrentConfig)
                {
                    return "连接配置来自部署配置（appsettings.json / 环境变量），未修改；无需重启即可登录";
                }

                vectorChanged = VectorStoreChanged(spec.VectorStore);
                secretsProvisioned = await WriteConfigFileAsync(spec, cancellationToken);
                var result = await _reloader.ReloadAsync(cancellationToken);
                reloadOk = result.Success;
                return result.Success
                    ? "运行配置已写入并已热加载生效（数据库与缓存连接无需重启）"
                    : $"运行配置已写入，但热加载未生效（{result.Failure}），需重启服务";
            }, cancellationToken, forceRun: true);

            // 运行期连接是否可用：复用部署配置时本来就指向当前进程，写入文件后则取决于热加载结果
            var runtimeWired = useCurrentConfig || reloadOk;
            // 启动期动作补跑：HostedService 在安装前已因"无连接/未安装"退出，装完不会再跑。
            // 必须先同步成功再写安装标记，避免其它进程把尚未同步完成的库识别为已安装。
            if (!runtimeWired)
            {
                Log.LogWarning11(_logger);
            }

            await RunStepAsync(state, InstallSteps.Verify, async () =>
            {
                if (runtimeWired && !await _startupSynchronizer.SyncAsync("install", disableOrphanedMenus: false,
                        requireInstalled: false, cancellationToken))
                {
                    throw new InstallStepException("verify", "安装后启动数据同步未通过",
                        "请重试安装；若仍失败，请下载安装日志并联系技术支持。");
                }

                return await VerifyInstallAsync(spec, runtimeWired, cancellationToken);
            }, cancellationToken, forceRun: true);

            // 只有管理员、配置、启动同步与运行期自检全部通过后才写安装标记。
            await MarkInstallCompletedAsync(spec, cancellationToken);

            await _gate.WaitAsync(cancellationToken);
            try
            {
                state = await _store.ReadAsync(cancellationToken) ?? state;
                state.Status = InstallStatuses.Installed;
                state.CompletedAt = DateTimeOffset.UtcNow;
                state.AdminUserName = spec.Admin.UserName;
                state.Version = _options.Version;
                state.DemoData = spec.DemoData;
                state.SecretsProvisioned = secretsProvisioned;
                state.VectorStoreProvider = spec.VectorStore.Provider;
                // 复用部署配置时运行期连接本来就指向新库；写文件时以热加载结果为准。
                // 向量存储是启动期快照（IOptions + ValidateOnStart），即使热加载成功也必须重启才生效（D9）。
                state.RequiresRestart = (!useCurrentConfig && !reloadOk) || vectorChanged;
                state.RestartHint = BuildRestartHint(useCurrentConfig, reloadOk, vectorChanged,
                    spec.VectorStore.Provider);
                await _store.WriteAsync(state, cancellationToken);
            }
            finally
            {
                _gate.Release();
            }

            await WriteReportAsync(state, cancellationToken);
            await AppendLogAsync("安装完成", cancellationToken);
            Log.LogInformation6(_logger, spec.Admin.UserName);
        }
        catch (InstallStepException ex)
        {
            await MarkFailedAsync(state, ex, cancellationToken);
        }
        catch (Exception ex)
        {
            Log.LogError7(_logger, ex);
            await MarkFailedAsync(state,
                new InstallStepException("internal", "安装过程中发生未预期错误", "请下载安装日志并联系技术支持。", ex),
                cancellationToken);
        }
        finally
        {
            Interlocked.Exchange(ref _activeRun, 0);
        }
    }

    private async Task RunStepAsync(InstallState state, string stepKey, Func<Task<string>> action,
        CancellationToken cancellationToken, bool forceRun = false)
    {
        var step = state.Steps.FirstOrDefault(s => s.Key == stepKey);
        if (step is null)
        {
            step = new InstallStepState { Key = stepKey, Name = stepKey };
            state.Steps.Add(step);
        }

        // 重试时跳过已成功步骤；写配置 + 热加载步骤例外（forceRun）——它要对**当前进程**生效，
        // 跳过会让状态机误判"运行期已切换"，而实际进程可能仍持有旧连接
        if (step.Status == InstallStepStatuses.Success && !forceRun)
        {
            return;
        }

        step.Status = InstallStepStatuses.Running;
        step.Message = null;
        await SaveStateAsync(state, cancellationToken);

        var stopwatch = Stopwatch.StartNew();
        try
        {
            var message = await action();
            step.Status = InstallStepStatuses.Success;
            step.Message = message;
        }
        catch (Exception ex)
        {
            step.Status = InstallStepStatuses.Failed;
            step.Message = ex is InstallStepException stepException ? stepException.Message : "安装步骤执行失败";
            stopwatch.Stop();
            step.ElapsedMs = stopwatch.ElapsedMilliseconds;
            await SaveStateAsync(state, cancellationToken);
            await AppendLogAsync($"步骤失败：{step.Name}（{ex.GetType().Name}）{ex.Message}", cancellationToken);

            if (ex is InstallStepException stepFailure)
            {
                stepFailure.StepKey = step.Key;
                throw;
            }

            Log.LogError8(_logger, ex, step.Key);
            throw new InstallStepException("internal", "安装步骤执行失败", "请下载安装日志并联系技术支持。", ex) { StepKey = step.Key };
        }

        stopwatch.Stop();
        step.ElapsedMs = stopwatch.ElapsedMilliseconds;
        await SaveStateAsync(state, cancellationToken);
        await AppendLogAsync($"步骤完成：{step.Name}（{stopwatch.ElapsedMilliseconds} ms）{step.Message}", cancellationToken);
    }

    private async Task MarkFailedAsync(InstallState state, InstallStepException exception, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            state = await _store.ReadAsync(cancellationToken) ?? state;
            state.Status = InstallStatuses.Failed;
            state.ErrorStepKey = exception.StepKey;
            state.ErrorCategory = exception.Category;
            state.ErrorMessage = exception.Message;
            state.ErrorAdvice = exception.Advice;
            state.CompletedAt = null;
            await _store.WriteAsync(state, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }

        await AppendLogAsync($"安装失败：{exception.Message}；建议：{exception.Advice}", cancellationToken);
        Log.LogWarning1(_logger, exception.InnerException ?? exception, exception.Message);
    }

    // ———————————————————— 状态与令牌 ————————————————————

    private async Task<InstallState> LoadOrDetectAsync(CancellationToken cancellationToken)
    {
        var state = await _store.ReadAsync(cancellationToken);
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
                        await _store.WriteAsync(state, cancellationToken);
                    }

                    return state;
                }

                var configured = ReadConfiguredConnection();
                if (configured is null || !InstalledTargetMatches(state, configured.Database))
                {
                    ResetToNotInstalled(state);
                    await _store.WriteAsync(state, cancellationToken);
                    Log.LogWarning12(_logger, state.Token);
                }
                else if (await IsInstalledDatabaseMissingAsync(configured.Database, cancellationToken))
                {
                    ResetToNotInstalled(state);
                    await _store.WriteAsync(state, cancellationToken);
                    Log.LogWarning10(_logger, state.Token);
                }
            }
            else if (state.Status == InstallStatuses.NotInstalled)
            {
                // 反向校正：安装记录尚未开始（notInstalled）但部署配置里的库已完成过安装
                // （运维预先注入连接串/从旧部署带回了 install-state.json）时，以数据库事实为准。
                // 前端安装门禁直接按本状态判定，状态一旦说谎就会把可正常使用的部署挡在初始化向导里。
                var configured = ReadConfiguredConnection();
                if (configured is not null && await DetectInstalledDatabaseAsync(configured.Database, cancellationToken))
                {
                    state.Status = InstallStatuses.Installed;
                    state.CompletedAt = DateTimeOffset.UtcNow;
                    state.RequiresRestart = false;
                    state.LastConfig = ToConnectionState(configured.Database, configured.Redis);
                    foreach (var step in state.Steps)
                    {
                        step.Status = InstallStepStatuses.Success;
                    }

                    await _store.WriteAsync(state, cancellationToken);
                    Log.LogInformation14(_logger, configured.Database.Provider, configured.Database.Database);
                }
            }

            return state;
        }

        var current = ReadConfiguredConnection();
        if (current is not null && await DetectInstalledDatabaseAsync(current.Database, cancellationToken))
        {
            state = new InstallState
            {
                Status = InstallStatuses.Installed,
                Steps = InstallSteps.Create(),
                CompletedAt = DateTimeOffset.UtcNow,
                Version = _options.Version,
                RequiresRestart = false,
                LastConfig = ToConnectionState(current.Database, current.Redis)
            };
            foreach (var step in state.Steps)
            {
                step.Status = InstallStepStatuses.Success;
            }
            await _store.WriteAsync(state, cancellationToken);
            return state;
        }

        return await _store.EnsureAsync(cancellationToken);
    }

    /// <summary>
    /// 已安装标记是否已失去部署配置支撑：缺少连接配置、SQLite 指向的库文件已不存在，
    /// 或配置指向的网络库已被删除（实例/数据卷重建后残留 install-state.json 的场景）。
    /// 网络库只在探活**明确**回答"库不存在"时才判定缺失；连不上、认证失败、超时、方言不支持
    /// 一律按"库仍在"处理，避免数据库短暂不可用时误把已安装系统打回安装向导。
    /// </summary>
    private async Task<bool> RestartTargetAppliedAsync(InstallState state, CancellationToken cancellationToken)
    {
        var configured = ReadConfiguredConnection();
        if (configured is null || state.LastConfig is null
            || !SameTarget(state.LastConfig, configured.Database)
            || !string.Equals(state.LastConfig.RedisHost, configured.Redis.Host, StringComparison.OrdinalIgnoreCase)
            || state.LastConfig.RedisPort != configured.Redis.Port
            || state.LastConfig.RedisDatabase != configured.Redis.Database)
        {
            return false;
        }

        if (!await DetectInstalledDatabaseAsync(configured.Database, cancellationToken))
        {
            return false;
        }

        var reloaded = await _reloader.ReloadAsync(cancellationToken);
        return reloaded is { Success: true, ConfigurationReloaded: true, DatabaseReady: true, CacheReady: true };
    }

    private async Task<bool> IsInstalledDatabaseMissingAsync(DbSpec spec, CancellationToken cancellationToken)
    {
        if (spec.IsSqlite)
        {
            return !File.Exists(spec.Database);
        }

        return !await NetworkDatabaseExistsAsync(spec, cancellationToken);
    }

    private static void ResetToNotInstalled(InstallState state)
    {
        state.Status = InstallStatuses.NotInstalled;
        state.Steps = InstallSteps.Create();
        state.CompletedAt = null;
        state.RequiresRestart = false;
        state.RestartHint = null;
        state.ErrorStepKey = null;
        state.ErrorCategory = null;
        state.ErrorMessage = null;
        state.ErrorAdvice = null;
        state.SeedModules = [];
        if (string.IsNullOrEmpty(state.Token))
        {
            state.Token = InstallStateStore.CreateToken();
        }
    }

    private async Task<InstallState> RequireTokenAsync(InstallState state, string? token, bool localRequest,
        CancellationToken cancellationToken, bool allowInstalled = true)
    {
        if (allowInstalled && state.Status == InstallStatuses.Installed)
        {
            return state;
        }

        if (localRequest && _options.AllowLocalTokenBypass)
        {
            return state;
        }

        var now = DateTimeOffset.UtcNow;
        if (state.LockedUntil.HasValue && state.LockedUntil.Value > now)
        {
            throw new ServiceException($"安装入口已锁定，请于 {state.LockedUntil.Value:HH:mm} 后重试");
        }

        if (TokenMatches(token, state.Token))
        {
            if (state.TokenFailures != 0)
            {
                state.TokenFailures = 0;
                await SaveStateAsync(state, cancellationToken);
            }
            return state;
        }

        state.TokenFailures++;
        if (state.TokenFailures >= TokenFailureLimit)
        {
            state.LockedUntil = now.Add(TokenLockDuration);
            state.TokenFailures = 0;
        }
        await SaveStateAsync(state, cancellationToken);
        await AppendLogAsync("安装令牌校验失败", cancellationToken);

        throw new ServiceException(string.IsNullOrEmpty(token)
            ? "请输入安装令牌（可在服务启动日志中找到）"
            : "安装令牌不正确，请核对服务启动日志中的令牌");
    }

    /// <summary>定长比较，避免通过响应时间猜测令牌。</summary>
    private static bool TokenMatches(string? input, string? expected)
    {
        if (string.IsNullOrEmpty(input) || string.IsNullOrEmpty(expected))
        {
            return false;
        }

        var left = Encoding.UTF8.GetBytes(input);
        var right = Encoding.UTF8.GetBytes(expected);
        return left.Length == right.Length && CryptographicOperations.FixedTimeEquals(left, right);
    }

    private InstallStatusVo BuildStatus(InstallState state, string? token, bool localRequest)
    {
        var now = DateTimeOffset.UtcNow;
        var locked = state.LockedUntil.HasValue && state.LockedUntil.Value > now;
        var verified = state.Status == InstallStatuses.Installed
                       || (localRequest && _options.AllowLocalTokenBypass)
                       || TokenMatches(token, state.Token);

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

        var configured = ReadConfiguredConnection();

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
            state.VectorStoreProvider ?? ResolveVectorStoreProviderForStatus());
    }

    /// <summary>
    /// 优先返回上次安装记录；否则回显部署配置中已有的连接信息（手工配置的连接串/环境变量），
    /// 前端据此提供“直接使用部署配置初始化”的选项，免去重新填写密码。
    /// </summary>
    private static InstallConnectionVo? ResolveConnectionVo(InstallState state, ConfiguredConnection? configured)
    {
        if (state.LastConfig is not null)
        {
            return ToConnectionVo(state.LastConfig);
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

    private async Task SaveStateAsync(InstallState state, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await _store.WriteAsync(state, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>状态文件缺失时，通过当前配置的数据库识别是否已经完成安装。</summary>
    private static async Task<bool> DetectInstalledDatabaseAsync(DbSpec spec, CancellationToken cancellationToken)
    {
        if (spec.IsSqlite && !File.Exists(spec.Database))
        {
            return false;
        }

        try
        {
            using var fsql = BuildProbeSql(BuildDatabaseConnectionString(spec, includeDatabase: true), spec.Provider);
            var tables = await CountTablesAsync(fsql, spec.Provider, spec.Database, cancellationToken);
            if (tables == 0)
            {
                return false;
            }

            var marker = await HasInstallMarkerAsync(fsql, spec.Provider, cancellationToken);
            if (!marker)
            {
                return false;
            }

            var adminExists = await fsql.Select<SysUser>()
                .Where(user => user.UserId == SystemConstants.SuperAdminUserId)
                .AnyAsync(cancellationToken);
            var clientIds = InstallSeedData.Clients.Select(client => client.Id).ToArray();
            var clientsReady = await fsql.Select<SysClient>()
                .Where(client => clientIds.Contains(client.Id))
                .CountAsync(cancellationToken) == clientIds.Length;
            return adminExists && clientsReady;
        }
        catch
        {
            // 数据库不可用或尚未建表：视为未安装，交由向导处理
            return false;
        }
    }

    private async Task AppendLogAsync(string message, CancellationToken cancellationToken)
    {
        try
        {
            var path = _options.LogFile;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var line = $"[{DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}";
            await File.AppendAllTextAsync(path, line, Encoding.UTF8, cancellationToken);
        }
        catch (Exception ex)
        {
            Log.LogWarning9(_logger, ex);
        }
    }

    private bool ProbeConfigWritable()
    {
        try
        {
            Directory.CreateDirectory(_options.ContentRoot);
            var probe = Path.Combine(_options.ContentRoot, $".install-write-probe-{Guid.NewGuid():N}");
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
        [LoggerMessage(Level = LogLevel.Information, Message = "安装向导数据库连接测试通过：{Provider} {Host}:{Port} {Detail}")]
        public static partial void LogInformation1(ILogger logger, string provider, string host, int port, string? detail);

        [LoggerMessage(Level = LogLevel.Warning, Message = "安装向导数据库连接测试失败：{Provider} {Host}:{Port} 用户={UserName}，原因={Message}，建议={Advice}")]
        public static partial void LogWarning2(ILogger logger, string provider, string host, int port, string userName, string message, string? advice);

        [LoggerMessage(Level = LogLevel.Information, Message = "安装向导缓存连接测试通过：{Host}:{Port}（{Detail}）")]
        public static partial void LogInformation3(ILogger logger, string host, int port, string? detail);

        [LoggerMessage(Level = LogLevel.Warning, Message = "安装向导缓存连接测试失败：{Host}:{Port}，原因={Message}，建议={Advice}")]
        public static partial void LogWarning4(ILogger logger, string host, int port, string message, string? advice);

        [LoggerMessage(Level = LogLevel.Error, Message = "读取安装状态失败，安装任务终止")]
        public static partial void LogError5(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Information, Message = "MudAdmin 首次安装完成，管理员：{Admin}")]
        public static partial void LogInformation6(ILogger logger, string admin);

        [LoggerMessage(Level = LogLevel.Error, Message = "安装过程发生未预期错误")]
        public static partial void LogError7(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "安装步骤 {StepKey} 执行失败")]
        public static partial void LogError8(ILogger logger, Exception exception, string stepKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "写入安装日志失败")]
        public static partial void LogWarning9(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "安装失败：{Message}")]
        public static partial void LogWarning1(ILogger logger, Exception exception, string? message);

        [LoggerMessage(Level = LogLevel.Warning, Message = "检测到已安装标记但部署数据库不可用（连接配置缺失或库已不存在），已重新开放安装入口。安装令牌：{Token}")]
        public static partial void LogWarning10(ILogger logger, string token);

        [LoggerMessage(Level = LogLevel.Warning, Message = "安装完成后的启动期数据同步未执行（运行期连接未生效、Seeds:AutoSync 关闭或数据库未就绪），请重启服务或稍后在管理端手工同步")]
        public static partial void LogWarning11(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "部署数据库目标已变化或安装记录缺少目标信息，已重新开放安装入口。安装令牌：{Token}")]
        public static partial void LogWarning12(ILogger logger, string token);

        [LoggerMessage(Level = LogLevel.Warning, Message = "写入安装报告文件失败，安装状态不受影响")]
        public static partial void LogWarning13(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Information, Message = "安装记录为未安装，但部署库已完成过安装，已按数据库事实校正为已安装：{Provider} {Database}")]
        public static partial void LogInformation14(ILogger logger, string provider, string database);

    }
}
