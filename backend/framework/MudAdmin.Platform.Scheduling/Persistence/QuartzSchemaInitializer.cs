namespace MudAdmin.Platform.Scheduling.Persistence;

/// <summary>
/// AdoJobStore 表结构自愈：启动期、先于调度器执行一次幂等检查，缺 <c>QRTZ_*</c> 表就用随程序集发布的嵌入脚本补齐。
/// 安装向导只在首次安装时建表，已完成安装的库切到 <c>Scheduling:UseAdoStore=true</c> 后无表，调度器初始化会直接失败。
/// 镜像调度器（<see cref="SchedulerMirror"/>）同理：<c>QuartzHostedService</c> 启动时一次性创建全部已注册调度器，
/// 因此镜像各前缀的表必须在此组件枚举补齐，不能靠更晚执行的 HostedService。
/// </summary>
public sealed partial class QuartzSchemaInitializer(
    IOptions<MudAdmin.SharedKernel.Options.SchedulingOptions> schedulingOptions,
    IConfiguration configuration,
    ILogger<QuartzSchemaInitializer> logger,
    IEnumerable<SchedulerMirror>? mirrors = null) : IHostedService
{
    private const int MaxAttempts = 3;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var options = schedulingOptions.Value;
        if (!options.UseAdoStore)
        {
            return;
        }

        var (connectionString, adoProvider) = SchedulingAdoStore.Resolve(options, configuration);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            // 配置自检已在宿主启动前拦截；这里兜底，避免把空串传给数据库驱动
            Log.LogMissingConnection(logger);
            return;
        }

        var provider = SchedulingDialects.Normalize(adoProvider);
        if (SchedulingDialects.IsMySql(adoProvider)
            && !connectionString.Replace(" ", string.Empty).Contains("AllowUserVariables", StringComparison.OrdinalIgnoreCase))
        {
            // db/quartz 脚本用 SET @var + PREPARE 实现可重复执行，MySqlConnector 默认不允许用户变量
            connectionString += ";AllowUserVariables=True";
        }

        using var fsql = new FreeSqlBuilder()
            .UseConnectionString(SchedulingDialects.ToDataType(provider), connectionString)
            .UseAutoSyncStructure(false)
            .Build();

        foreach (var prefix in ResolvePrefixes(options.TablePrefix))
        {
            await EnsureTablesAsync(fsql, provider, prefix, cancellationToken);
        }
    }

    /// <summary>本端主调度器 + 全部镜像调度器的表前缀（去重；镜像与主调度器共用一套表集时只建一次）</summary>
    private List<string> ResolvePrefixes(string mainPrefix)
    {
        var prefixes = new List<string> { mainPrefix };
        foreach (var mirror in mirrors ?? [])
        {
            if (!string.IsNullOrWhiteSpace(mirror.TablePrefix)
                && !prefixes.Contains(mirror.TablePrefix, StringComparer.Ordinal))
            {
                prefixes.Add(mirror.TablePrefix);
            }
        }

        return prefixes;
    }

    private async Task EnsureTablesAsync(IFreeSql fsql, string provider, string prefix,
        CancellationToken cancellationToken)
    {
        if (await TableExistsAsync(fsql, prefix, cancellationToken))
        {
            return;
        }

        // 嵌入式脚本以 QRTZ_ 写死，按实际表前缀重写后再执行
        var statements = QuartzScripts.Split(
            QuartzScripts.RewriteTablePrefix(QuartzScripts.Load(provider), prefix), provider);
        Exception? lastError = null;
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var result = await TryInitializeTablesAsync(fsql, statements, prefix, cancellationToken);
            if (result.TableExists)
            {
                Log.LogCreated(logger, provider, prefix);
                return;
            }

            // 脚本执行未报错却始终缺表：属前缀重写/方言脚本问题，重试无益，按原口径立即失败
            if (result.Error is null)
            {
                throw new InvalidOperationException(
                    $"调度持久化表初始化未生效（{provider}，前缀 {prefix}）：脚本执行后仍缺少 {prefix}JOB_DETAILS，" +
                    "请检查 QuartzScripts 的前缀重写规则与该方言脚本的表名大小写是否一致");
            }

            lastError = result.Error;
            if (attempt < MaxAttempts)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            }
        }

        Log.LogFailed(logger, lastError!, provider, prefix);
        throw new InvalidOperationException(
            $"调度持久化表初始化失败（{provider}，前缀 {prefix}）：请检查调度连接串与建表权限，或手工执行 db/quartz 下对应脚本",
            lastError);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// 单次建表尝试：执行全部脚本语句后判定目标表是否存在。
    /// 「脚本是否生效」与「他方并发建表兜底」统一由该结果承载，重试循环不再交织两套判定。
    /// </summary>
    private static async Task<TableInitializationAttempt> TryInitializeTablesAsync(IFreeSql fsql, List<string> statements,
        string tablePrefix, CancellationToken cancellationToken)
    {
        try
        {
            foreach (var statement in statements)
            {
                await fsql.Ado.ExecuteNonQueryAsync(statement, cancellationToken: cancellationToken);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // 多宿主同时启动时，另一方可能已建表成功（本端拿到"表已存在"）；复查通过即视为成功
            return new TableInitializationAttempt(await TableExistsAsync(fsql, tablePrefix, cancellationToken), ex);
        }

        // 脚本执行未报错但目标表仍不存在：前缀重写没作用到本方言脚本（如 PostgreSQL 的 DDL 写的是小写
        // qrtz_）。不能只按"没抛异常"判定成功——否则会一路"已初始化"到调度器创建时才炸缺表异常。
        return new TableInitializationAttempt(await TableExistsAsync(fsql, tablePrefix, cancellationToken), null);
    }

    /// <summary>单次建表尝试的结果：表是否已存在（含并发建表方兜底复查）与本次错误。</summary>
    private sealed record TableInitializationAttempt(bool TableExists, Exception? Error);

    private static async Task<bool> TableExistsAsync(IFreeSql fsql, string tablePrefix, CancellationToken cancellationToken)
    {
        try
        {
            await fsql.Ado.ExecuteScalarAsync(
                $"SELECT COUNT(*) FROM {tablePrefix}JOB_DETAILS", cancellationToken: cancellationToken);
            return true;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Scheduling:UseAdoStore=true 但调度连接串为空，跳过 QRTZ 表自愈")]
        public static partial void LogMissingConnection(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "QRTZ 调度表缺失，已按 db/quartz 脚本自动初始化（{Provider}，前缀 {Prefix}）")]
        public static partial void LogCreated(ILogger logger, string provider, string prefix);

        [LoggerMessage(Level = LogLevel.Error, Message = "QRTZ 调度表自动初始化失败（{Provider}，前缀 {Prefix}）")]
        public static partial void LogFailed(ILogger logger, Exception exception, string provider, string prefix);
    }
}
