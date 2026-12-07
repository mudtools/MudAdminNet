using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Platform.Storage;

/// <summary>
/// 本地对象存储启动诊断：把解析后的绝对根目录写进启动日志，便于现场比对 Api 与执行端是否指向同一目录。
/// 显式配置但目录不存在时给出提示：Api 启动时会自动创建，执行端只读、不自行创建，避免空目录掩盖配置错误。
/// 相对路径仅在 Development/Local 属预期；非开发环境的跨目录相对路径由 ConfigConsistencyValidator 告警。
/// </summary>
public sealed partial class OssStorageStartupDiagnostics(
    IOptions<OssOptions> options,
    IConfiguration configuration,
    ILogger<OssStorageStartupDiagnostics> logger,
    IHostEnvironment? environment = null) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var rootPath = options.Value.RootPath;
        var configured = configuration.GetSection("Oss:RootPath").Exists();
        Log.RootResolved(logger, rootPath, configured ? "配置指定" : "默认值");

        if (configured && !Directory.Exists(rootPath))
        {
            // 环境对象缺失只可能出现在纯容器测试的装配里；按开发态降级为信息，避免误报警告
            var developmentLike = environment is null
                || HostEnvironmentNames.IsDevelopmentLike(environment.EnvironmentName);
            if (developmentLike)
            {
                Log.RootMissingInDevelopment(logger, rootPath);
            }
            else
            {
                Log.RootMissing(logger, rootPath);
            }
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "本地对象存储根目录：{RootPath}（{Source}）")]
        public static partial void RootResolved(ILogger logger, string rootPath, string source);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "本地对象存储根目录尚不存在：{RootPath}（Api 启动时会自动创建）")]
        public static partial void RootMissingInDevelopment(ILogger logger, string rootPath);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "本地对象存储根目录不存在：{RootPath}。若使用本地磁盘存储，请确认 Api 与执行端注入相同的绝对路径（Oss__RootPath），否则知识索引将读不到 Api 上传的原文件；跨机部署请改用 S3")]
        public static partial void RootMissing(ILogger logger, string rootPath);
    }
}
