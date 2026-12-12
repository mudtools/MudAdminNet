using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Platform.Scheduling;

/// <summary>
/// AdoJobStore 表结构自愈（启动期，先于 Quartz 调度器启动）：
/// 安装向导只在首次安装时执行 <c>db/quartz</c> 建表脚本，已完成安装的库切换到
/// <c>Scheduling:UseAdoStore=true</c> 后仍然没有 QRTZ_* 表，调度器初始化会直接失败。
/// 这里做一次幂等检查，缺表时执行随程序集发布的嵌入脚本。
/// <para>
/// 管理端镜像调度器（<see cref="SchedulerMirror"/>，如 AiWorker 的 QRTZ_AI_）同样需要自愈：
/// Quartz 的 <c>QuartzHostedService</c> 在启动时一次性创建**全部**已注册调度器，
/// 因此镜像的表必须在这个 HostedService 之前建好——本组件在启动时枚举镜像描述，
/// 一并补齐各前缀，而不是让镜像另注册一个更晚执行的 HostedService。
/// </para>
/// </summary>
public sealed partial class QuartzSchemaInitializer(
    IOptions<SchedulingOptions> schedulingOptions,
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

        var provider = QuartzScripts.NormalizeProvider(adoProvider);
        if (provider == "mysql"
            && !connectionString.Replace(" ", string.Empty).Contains("AllowUserVariables", StringComparison.OrdinalIgnoreCase))
        {
            // db/quartz 脚本用 SET @var + PREPARE 实现可重复执行，MySqlConnector 默认不允许用户变量
            connectionString += ";AllowUserVariables=True";
        }

        using var fsql = new FreeSqlBuilder()
            .UseConnectionString(ToDataType(provider), connectionString)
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
            try
            {
                foreach (var statement in statements)
                {
                    await fsql.Ado.ExecuteNonQueryAsync(statement, cancellationToken: cancellationToken);
                }

                Log.LogCreated(logger, provider, prefix);
                return;
            }
            catch (Exception ex)
            {
                lastError = ex;
                // 多宿主同时启动时，另一方可能已建表成功（本端拿到"表已存在"）；复查通过即视为成功
                if (await TableExistsAsync(fsql, prefix, cancellationToken))
                {
                    Log.LogCreated(logger, provider, prefix);
                    return;
                }

                if (attempt < MaxAttempts)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
                }
            }
        }

        Log.LogFailed(logger, lastError!, provider, prefix);
        throw new InvalidOperationException(
            $"调度持久化表初始化失败（{provider}，前缀 {prefix}）：请检查调度连接串与建表权限，或手工执行 db/quartz 下对应脚本",
            lastError);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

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

    private static DataType ToDataType(string provider) => provider switch
    {
        "sqlserver" => DataType.SqlServer,
        "postgres" => DataType.PostgreSQL,
        "oracle" => DataType.Oracle,
        "sqlite" => DataType.Sqlite,
        _ => DataType.MySql
    };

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

/// <summary>
/// AdoJobStore 连接解析：<c>Scheduling:ConnectionString</c> 优先；未配置时回落业务库
/// <c>FreeSql:ConnectionString</c>（调度与业务同库的常见部署形态），provider 同步回落。
/// </summary>
internal static class SchedulingAdoStore
{
    public static (string? ConnectionString, string Provider) Resolve(
        SchedulingOptions scheduling, IConfiguration configuration)
    {
        if (!string.IsNullOrWhiteSpace(scheduling.ConnectionString))
        {
            return (scheduling.ConnectionString, scheduling.AdoProvider);
        }

        var freeSql = configuration.GetSection("FreeSql").Get<FreeSqlOptions>();
        var provider = string.IsNullOrWhiteSpace(freeSql?.Provider) ? scheduling.AdoProvider : freeSql.Provider;
        return (freeSql?.ConnectionString, provider);
    }
}
