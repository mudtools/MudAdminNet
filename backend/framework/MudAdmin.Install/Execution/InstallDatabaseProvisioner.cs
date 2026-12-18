using System.Globalization;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Install;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Platform.Scheduling.Persistence;
using MudAdmin.Seeding;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Install;

/// <summary>
/// 安装库准备：建库、结构同步、Quartz DDL、安装标记与加密数据防线。
/// 全部使用本次安装填写的连接，不依赖进程内已构建的容器实例。
/// </summary>
public sealed partial class InstallDatabaseProvisioner(IOptions<InstallOptions> options, IConfiguration configuration,
    ILogger<InstallDatabaseProvisioner> logger)
{
    /// <summary>按本次安装规格构建可写 FreeSql 实例（含模块实体映射）。</summary>
    public IFreeSql OpenInstallDatabase(DbSpec database)
        => InstallDatabaseFactory.CreateInstall(database.Provider,
            InstallConnectionString.BuildDatabaseConnectionString(database, includeDatabase: true),
            options.Value.ModuleAssemblies);

    /// <summary>目标库不存在时按方言创建；SQLite/Oracle 由 DBA 预先建好，只做连通性验证。</summary>
    public static async Task EnsureDatabaseAsync(DbSpec database, CancellationToken cancellationToken)
    {
        if (database.IsSqlite)
        {
            await EnsureSqliteAsync(database, cancellationToken);
            return;
        }

        if (database.IsOracle)
        {
            await ProbeConnectionAsync("oracle", "SELECT 1 FROM DUAL", database, cancellationToken);
            return;
        }

        if (database.Provider == "sqlserver")
        {
            using var server = BuildProbe(database, "sqlserver");
            var exists = Convert.ToInt32(await server.Ado.ExecuteScalarAsync(
                $"SELECT CASE WHEN DB_ID({InstallProbeSql.SqlLiteral(database.Database)}) IS NULL THEN 0 ELSE 1 END",
                cancellationToken: cancellationToken), CultureInfo.InvariantCulture) > 0;
            if (!exists && !database.AutoCreate)
            {
                throw new InstallStepException("data", "数据库不存在", "请让运维创建数据库，或返回上一步勾选自动创建。");
            }

            if (!exists)
            {
                await CreateDatabaseAsync(server, "sqlserver", database, cancellationToken);
            }

            return;
        }

        if (database.Provider == "postgresql")
        {
            using var postgres = BuildProbe(database, "postgresql");
            var exists = Convert.ToInt32(await postgres.Ado.ExecuteScalarAsync(
                $"SELECT COUNT(1) FROM pg_database WHERE datname = {InstallProbeSql.SqlLiteral(database.Database)}",
                cancellationToken: cancellationToken), CultureInfo.InvariantCulture) > 0;
            if (!exists && !database.AutoCreate)
            {
                throw new InstallStepException("data", "数据库不存在", "请让运维创建数据库，或返回上一步勾选自动创建。");
            }

            if (!exists)
            {
                await CreateDatabaseAsync(postgres, "postgresql", database, cancellationToken);
            }

            return;
        }

        using var mysql = BuildProbe(database, "mysql");
        var mysqlExists = Convert.ToInt32(await mysql.Ado.ExecuteScalarAsync(
            $"SELECT COUNT(1) FROM information_schema.SCHEMATA WHERE SCHEMA_NAME = {InstallProbeSql.SqlLiteral(database.Database)}",
            cancellationToken: cancellationToken), CultureInfo.InvariantCulture) > 0;
        if (!mysqlExists && !database.AutoCreate)
        {
            throw new InstallStepException("data", "数据库不存在", "请让运维创建数据库，或返回上一步勾选自动创建。");
        }

        if (!mysqlExists)
        {
            await CreateDatabaseAsync(mysql, "mysql", database, cancellationToken);
        }
    }

    /// <summary>
    /// 执行建库：失败按驱动消息分类为中文原因与建议（权限/网络/重复库等），避免退化为笼统的 internal。
    /// </summary>
    private static async Task CreateDatabaseAsync(IFreeSql connection, string provider, DbSpec database,
        CancellationToken cancellationToken)
    {
        try
        {
            await connection.Ado.ExecuteNonQueryAsync(InstallProbeSql.CreateDatabase(provider, database.Database),
                cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var (category, message, advice) = InstallProbeErrorDescriber.ClassifyDatabaseError(ex);
            throw new InstallStepException(category, message, advice, ex);
        }
    }

    /// <summary>CodeFirst 同步业务表结构并按 Scheduling 配置初始化 QRTZ 调度表，返回步骤摘要。</summary>
    public async Task<string> SynchronizeSchemaAndQuartzAsync(DbSpec database, CancellationToken cancellationToken)
    {
        using var fsql = OpenInstallDatabase(database);
        var types = FreeSqlEntityMappings.ConfiguredTypes.ToArray();
        fsql.CodeFirst.SyncStructure(types);
        var quartzMessage = await InitializeQuartzSchemaAsync(database, cancellationToken);
        return $"数据表结构已同步（{types.Length} 个实体）{quartzMessage}";
    }

    /// <summary>加密数据防线：库中已有字段加密数据时拒绝重新生成部署密钥。</summary>
    public bool HasEncryptedData(DbSpec database)
    {
        using var fsql = OpenInstallDatabase(database);
        var encryptedRows = Convert.ToInt64(fsql.Ado.ExecuteScalar(
            "SELECT COUNT(1) FROM sys_ai_model WHERE api_key IS NOT NULL AND api_key <> ''"), CultureInfo.InvariantCulture);
        return encryptedRows > 0;
    }

    /// <summary>写安装完成时间参数（存在则更新），作为“数据库已完成安装”的事实标记。</summary>
    public async Task MarkInstallCompletedAsync(InstallSpec spec, CancellationToken cancellationToken)
    {
        using var fsql = OpenInstallDatabase(spec.Database);
        var now = TimeProvider.System.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss",
            CultureInfo.InvariantCulture);
        var existing = await fsql.Select<SysConfig>()
            .Where(config => config.ConfigKey == InstallSeedData.InstallTimeKey)
            .FirstAsync(cancellationToken);
        if (existing is null)
        {
            await fsql.Insert(new SysConfig
            {
                ConfigId = 1761700000000000005L,
                ConfigName = "安装完成时间",
                ConfigKey = InstallSeedData.InstallTimeKey,
                ConfigValue = now,
                ConfigType = SystemConstants.Yes,
                Remark = "系统安装完成后写入，用于识别数据库是否已完成安装",
                CreateDept = InstallSeedData.RootDeptId,
                CreateBy = SystemConstants.SuperAdminUserId,
                CreateTime = TimeProvider.System.GetUtcNow().UtcDateTime
            }).ExecuteAffrowsAsync(cancellationToken);
            return;
        }

        await fsql.Update<SysConfig>()
            .Set(config => config.ConfigValue, now)
            .Set(config => config.UpdateTime, TimeProvider.System.GetUtcNow().UtcDateTime)
            .Set(config => config.UpdateBy, SystemConstants.SuperAdminUserId)
            .Where(config => config.ConfigId == existing.ConfigId)
            .ExecuteAffrowsAsync(cancellationToken);
    }

    /// <summary>QRTZ_* 调度表初始化：仅 UseAdoStore=true 时执行，连接优先 Scheduling:ConnectionString。</summary>
    private async Task<string> InitializeQuartzSchemaAsync(DbSpec database, CancellationToken cancellationToken)
    {
        var scheduling = configuration.GetSection("Scheduling").Get<SchedulingOptions>() ?? new SchedulingOptions();
        if (!scheduling.UseAdoStore)
        {
            return "；调度使用 RAMJobStore（UseAdoStore=false），跳过 QRTZ 表初始化";
        }

        var useSchedulingConnection = !string.IsNullOrWhiteSpace(scheduling.ConnectionString);
        var provider = QuartzScripts.NormalizeProvider(useSchedulingConnection ? scheduling.AdoProvider : database.Provider);
        var connectionString = useSchedulingConnection
            ? scheduling.ConnectionString
            : InstallConnectionString.BuildDatabaseConnectionString(database, includeDatabase: true);
        if (provider == "mysql"
            && !connectionString.Replace(" ", string.Empty).Contains("AllowUserVariables", StringComparison.OrdinalIgnoreCase))
        {
            // 脚本用 SET @var + PREPARE 实现可重复执行，MySqlConnector 默认不允许用户变量
            connectionString += ";AllowUserVariables=True";
        }

        try
        {
            using var fsql = InstallDatabaseFactory.CreateProbe(provider, connectionString);
            foreach (var statement in QuartzScripts.Split(QuartzScripts.Load(provider), provider))
            {
                await fsql.Ado.ExecuteNonQueryAsync(statement, cancellationToken: cancellationToken);
            }
        }
        catch (Exception ex)
        {
            Log.LogQuartzFailed(logger, ex, provider);
            throw new InstallStepException(InstallSteps.Schema,
                $"调度持久化表初始化失败（{provider}）：{ex.Message}",
                "请检查 Scheduling:ConnectionString 是否可连接、账号是否有建表权限；也可先用 db/quartz 下对应脚本手工建表后重试。",
                ex);
        }

        var source = useSchedulingConnection ? "Scheduling:ConnectionString" : "安装数据库";
        return $"；QRTZ 调度表已初始化（{provider}，{source}）";
    }

    private static IFreeSql BuildProbe(DbSpec database, string provider)
        => InstallDatabaseFactory.CreateProbe(provider,
            InstallConnectionString.BuildDatabaseConnectionString(database, includeDatabase: false));

    private static async Task EnsureSqliteAsync(DbSpec database, CancellationToken cancellationToken)
    {
        if (!database.AutoCreate && !File.Exists(database.Database))
        {
            throw new InstallStepException("data", "数据库文件不存在", "请让运维创建数据库文件，或返回上一步勾选自动创建。");
        }

        try
        {
            var directory = Path.GetDirectoryName(database.Database);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            // 打开一次连接即完成文件创建（Microsoft.Data.Sqlite 默认 ReadWriteCreate）
            using var probe = InstallDatabaseFactory.CreateProbe("sqlite",
                InstallConnectionString.BuildDatabaseConnectionString(database, includeDatabase: true));
            await probe.Ado.ExecuteScalarAsync("SELECT 1", cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (ex is not InstallStepException)
        {
            var (category, message, advice) = InstallProbeErrorDescriber.ClassifyDatabaseError(ex);
            throw new InstallStepException(category, message, advice, ex);
        }
    }

    private static async Task ProbeConnectionAsync(string provider, string sql, DbSpec database,
        CancellationToken cancellationToken)
    {
        try
        {
            using var probe = InstallDatabaseFactory.CreateProbe(provider,
                InstallConnectionString.BuildDatabaseConnectionString(database, includeDatabase: true));
            await probe.Ado.ExecuteScalarAsync(sql, cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (ex is not InstallStepException)
        {
            var (category, message, advice) = InstallProbeErrorDescriber.ClassifyDatabaseError(ex);
            throw new InstallStepException(category, message, advice, ex);
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "调度持久化表初始化失败（{Provider}）")]
        public static partial void LogQuartzFailed(ILogger logger, Exception exception, string provider);
    }
}
