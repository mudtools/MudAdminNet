using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Application.System.Ports;
using MudAdmin.Platform.Storage.Serialization.Translation;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Platform.Storage;

/// <summary>
/// 对象存储装配：本地磁盘兜底 + 按 sys_oss_config 解析 S3 兼容配置；
/// 同时提供翻译缓存失效器（回收站清理等执行端链路依赖）。
/// </summary>
public static class StorageServiceCollectionExtensions
{
    public static IServiceCollection AddMudAdminStorage(this IServiceCollection services, IConfiguration configuration)
    {
        // 对象存储：本地磁盘兜底 + 按 sys_oss_config 解析 S3 兼容配置
        services.Configure<OssOptions>(configuration.GetSection("Oss"));
        // 相对 RootPath 统一以宿主内容根为基准（与 Api 静态文件映射及 OssOptions 注释一致），
        // 消除对进程工作目录的依赖：dotnet run / 发布直跑 / 计划任务等启动方式的 CWD 各不相同，
        // 按目录解析会导致 Api 写入与执行端（JobWorker）读取、静态文件映射互相错位。
        // 解析后立即绝对化归一化，保证日志、比对与文件操作看到的是同一个规范路径。
        services.AddOptions<OssOptions>()
            .PostConfigure<IHostEnvironment>((oss, env) =>
            {
                if (string.IsNullOrWhiteSpace(oss.RootPath))
                {
                    oss.RootPath = "upload";
                }

                oss.RootPath = Path.GetFullPath(
                    Path.IsPathRooted(oss.RootPath)
                        ? oss.RootPath
                        : Path.Combine(env.ContentRootPath, oss.RootPath));
            });
        // 启动诊断：输出解析后的绝对根目录；显式配置但目录不存在时提示双宿主路径可能不一致。
        services.AddHostedService<OssStorageStartupDiagnostics>();
        services.AddSingleton<LocalOssStorageProvider>();
        services.AddSingleton<IOssStorageProvider>(sp => sp.GetRequiredService<LocalOssStorageProvider>());
        services.AddScoped<IKnowledgeFileStore, KnowledgeFileStore>();
        services.AddScoped<IOssProviderResolver, OssProviderResolver>();
        services.AddScoped<IStoredFileReader, StoredFileReader>();

        // 翻译缓存失效（执行端回收站清理链路真实依赖，随存储能力一起注册）
        services.AddSingleton<ITranslationCacheInvalidator, TranslationCacheInvalidator>();

        return services;
    }
}
