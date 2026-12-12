using System.Text;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

using MudAdmin.Persistence.FreeSql.Install;
using MudAdmin.Platform.Scheduling.Broadcast;
using MudAdmin.Platform.Scheduling.Composition;
using MudAdmin.Platform.Scheduling.Execution;
using MudAdmin.Platform.Scheduling.Hosting;
using MudAdmin.Platform.Scheduling.Instances;
using MudAdmin.Platform.Scheduling.Jobs;
using MudAdmin.Platform.Scheduling.Management;
using MudAdmin.Platform.Scheduling.Persistence;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Infrastructure.Install;

/// <summary>
/// Quartz 持久化表初始化：<c>db/quartz</c> 下的方言脚本以嵌入资源随 Infrastructure 发布，
/// 安装时按 <c>Scheduling</c> 配置选择对应脚本执行；已安装库切换 AdoJobStore 时由
/// <see cref="Scheduling.QuartzSchemaInitializer"/> 在启动期补建，避免"QRTZ_* 表缺失、调度器起不来"。
/// </summary>
public sealed partial class InstallService
{
    /// <summary>
    /// 初始化 QRTZ_* 表：仅 <c>Scheduling:UseAdoStore=true</c> 时执行；
    /// 连接串优先 <c>Scheduling:ConnectionString</c>，未配置时回落到本次安装的数据库（调度与业务共库）。
    /// </summary>
    private async Task<string> InitializeQuartzSchemaAsync(DbSpec database, CancellationToken cancellationToken)
    {
        var scheduling = _configuration.GetSection("Scheduling").Get<SchedulingOptions>() ?? new SchedulingOptions();
        if (!scheduling.UseAdoStore)
        {
            return "；调度使用 RAMJobStore（UseAdoStore=false），跳过 QRTZ 表初始化";
        }

        var useSchedulingConnection = !string.IsNullOrWhiteSpace(scheduling.ConnectionString);
        var provider = QuartzScripts.NormalizeProvider(useSchedulingConnection ? scheduling.AdoProvider : database.Provider);
        var connectionString = useSchedulingConnection
            ? scheduling.ConnectionString
            : BuildDatabaseConnectionString(database, includeDatabase: true);

        if (provider == "mysql"
            && !connectionString.Replace(" ", string.Empty).Contains("AllowUserVariables", StringComparison.OrdinalIgnoreCase))
        {
            // 脚本用 SET @var + PREPARE 实现可重复执行，MySqlConnector 默认不允许用户变量
            connectionString += ";AllowUserVariables=True";
        }

        var statements = QuartzScripts.Split(QuartzScripts.Load(provider), provider);
        try
        {
            using var fsql = InstallDatabaseFactory.CreateProbe(provider, connectionString);

            foreach (var statement in statements)
            {
                await fsql.Ado.ExecuteNonQueryAsync(statement, cancellationToken: cancellationToken);
            }
        }
        catch (Exception ex)
        {
            Log.LogError1(_logger, ex, provider);
            throw new InstallStepException(InstallSteps.Schema,
                $"调度持久化表初始化失败（{provider}）：{ex.Message}",
                "请检查 Scheduling:ConnectionString 是否可连接、账号是否有建表权限；也可先用 db/quartz 下对应脚本手工建表后重试。",
                ex);
        }

        var source = useSchedulingConnection ? "Scheduling:ConnectionString" : "安装数据库";
        return $"；QRTZ 调度表已初始化（{provider}，{source}）";
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "调度持久化表初始化失败（{Provider}）")]
        public static partial void LogError1(ILogger logger, Exception exception, string provider);

    }
}
