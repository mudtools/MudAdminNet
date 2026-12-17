using System.Globalization;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Install;

/// <summary>
/// 安装状态/日志/脱敏报告的读写代理：状态经存储原子落盘，日志逐条追加（失败不反向影响安装状态），
/// 报告只回显提供程序摘要，不含连接串与密钥。
/// </summary>
public sealed partial class InstallJournal(InstallStateStore store, IOptions<InstallOptions> options,
    TimeProvider timeProvider, ILogger<InstallJournal> logger)
{
    private static readonly JsonSerializerOptions ReportJsonOptions = JsonDefaults.LocalFile;

    /// <summary>读取安装状态（文件不存在返回 null）。</summary>
    public Task<InstallState?> LoadStateAsync(CancellationToken cancellationToken)
        => store.ReadAsync(cancellationToken);

    /// <summary>原子写入安装状态。</summary>
    public Task SaveStateAsync(InstallState state, CancellationToken cancellationToken)
        => store.WriteAsync(state, cancellationToken);

    /// <summary>失败收敛：写入 failed 字段并落盘；失败日志与告警由调用方在锁外补齐。</summary>
    public async Task WriteFailedAsync(InstallState state, InstallStepException exception,
        CancellationToken cancellationToken)
    {
        state.Status = InstallStatuses.Failed;
        state.ErrorStepKey = exception.StepKey;
        state.ErrorCategory = exception.Category;
        state.ErrorMessage = exception.Message;
        state.ErrorAdvice = exception.Advice;
        state.CompletedAt = null;
        await SaveStateAsync(state, cancellationToken);
    }

    /// <summary>追加一条带时间戳的安装日志；写入失败只记服务端日志。</summary>
    public async Task AppendLogAsync(string message, CancellationToken cancellationToken)
    {
        try
        {
            var path = options.Value.LogFile;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var line = $"[{timeProvider.GetUtcNow().UtcDateTime:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}";
            await File.AppendAllTextAsync(path, line, Encoding.UTF8, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogWriteFailed(logger, ex);
        }
    }

    /// <summary>连接测试结果落服务端日志；失败额外追加安装日志，便于排障。</summary>
    public async Task RecordProbeResultAsync(string kind, string provider, string target, bool success,
        string message, string? advice, string? detail, CancellationToken cancellationToken)
    {
        if (success)
        {
            Log.LogProbePassed(logger, kind, target, detail);
            return;
        }

        Log.LogProbeFailed(logger, kind, target, message, advice);
        await AppendLogAsync($"{kind}连接测试失败：{target}（{provider}）；{message}；{advice}", cancellationToken);
    }

    /// <summary>读取安装日志文本（文件不存在时返回占位提示）。</summary>
    public async Task<byte[]> ReadLogsAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(options.Value.LogFile))
        {
            return Encoding.UTF8.GetBytes("暂无安装日志。" + Environment.NewLine);
        }

        var text = await File.ReadAllTextAsync(options.Value.LogFile, cancellationToken);
        return Encoding.UTF8.GetBytes(text);
    }

    /// <summary>写报告文件；报告只是运维辅助产物，失败不能反向把已安装改为失败。</summary>
    public async Task WriteReportAsync(InstallState? state, string mode, bool configWritable,
        CancellationToken cancellationToken)
    {
        try
        {
            var path = options.Value.ReportFile;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(BuildReport(state, mode, configWritable),
                ReportJsonOptions), Encoding.UTF8, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogWriteReportFailed(logger, ex);
        }
    }

    /// <summary>生成报告字节（供下载接口直接返回，字段与落盘报告一致）。</summary>
    public byte[] BuildReportBytes(InstallState? state, string mode, bool configWritable)
        => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(BuildReport(state, mode, configWritable), ReportJsonOptions));

    private object BuildReport(InstallState? state, string mode, bool configWritable)
    {
        var config = state?.LastConfig;
        return new
        {
            product = BrandingConstants.ProductName,
            version = state?.Version ?? options.Value.Version,
            seedVersion = InstallSeedData.SeedVersion,
            generatedAt = timeProvider.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss zzz",
                CultureInfo.InvariantCulture),
            status = state?.Status ?? InstallStatuses.NotInstalled,
            mode,
            configWritable,
            startedAt = state?.StartedAt?.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            completedAt = state?.CompletedAt?.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            adminUserName = state?.AdminUserName,
            requiresRestart = state?.RequiresRestart ?? false,
            demoData = state?.DemoData ?? false,
            seedModules = state?.SeedModules.Select(module => new
            {
                moduleName = module.ModuleName,
                seedVersion = module.SeedVersion,
                menus = module.Menus,
                dictTypes = module.DictTypes,
                dictData = module.DictData,
                configs = module.Configs,
                message = module.Message,
                applied = module.Applied
            }),
            steps = state?.Steps.Select(s => new
            {
                key = s.Key,
                name = s.Name,
                status = s.Status,
                message = s.Message,
                elapsedMs = s.ElapsedMs
            }),
            database = config is null
                ? null
                : new
                {
                    provider = config.DatabaseProvider ?? "mysql",
                    host = config.DatabaseHost,
                    port = config.DatabasePort,
                    name = config.DatabaseName,
                    userName = config.DatabaseUserName
                },
            redis = config is null
                ? null
                : new
                {
                    host = config.RedisHost,
                    port = config.RedisPort,
                    database = config.RedisDatabase
                },
            // 摘要只回显提供程序，不回显连接串与密钥
            vectorStore = state is null || state.VectorStoreProvider is null
                ? null
                : new { provider = state.VectorStoreProvider }
        };
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "写入安装日志失败")]
        public static partial void LogWriteFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "写入安装报告文件失败，安装状态不受影响")]
        public static partial void LogWriteReportFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Information, Message = "{Kind}连接测试通过：{Target} {Detail}")]
        public static partial void LogProbePassed(ILogger logger, string kind, string target, string? detail);

        [LoggerMessage(Level = LogLevel.Warning, Message = "{Kind}连接测试失败：{Target}；{Message}；{Advice}")]
        public static partial void LogProbeFailed(ILogger logger, string kind, string target, string message,
            string? advice);
    }
}
