using Microsoft.Extensions.DependencyInjection.Extensions;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Documents.Print;
using MudAdmin.Api.Contracts.Notifications;
using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Caching.Redis;
using MudAdmin.Identity;
using MudAdmin.Infrastructure.Abstractions.Security;
using MudAdmin.Infrastructure.Context;
using MudAdmin.Infrastructure.Hosting;
using MudAdmin.Infrastructure.Install;
using MudAdmin.Infrastructure.Permissions;
using MudAdmin.Persistence.FreeSql;
using MudAdmin.Platform;
using MudAdmin.Platform.Serialization.Encryption;
using MudAdmin.SharedKernel.Options;

using System.Reflection;

namespace MudAdmin.Infrastructure;

/// <summary>
/// 基础设施装配入口（宿主 Program.cs 调用）。
/// 本层是组合根：绑定跨适配器共享的全局选项、决定加密 AOP 挂载点，
/// 然后把 Persistence/Caching/Identity/Platform 委派给各自适配器的独立装配方法；
/// Documents/Ai 由 Web 宿主显式装配（执行端不加载）。自身不再持有具体实现。
/// 注意：认证管道（JwtBearer 事件）、MVC 过滤器、中间件与 JSON 管线属于表示层，由 Api 装配。
/// </summary>
public static partial class InfrastructureExtensions
{
    public static IServiceCollection AddMudAdminInfrastructure(this IServiceCollection services,
        IConfiguration configuration, Assembly[]? moduleAssemblies = null)
    {
        // 统一时钟端口：业务代码禁止 DateTime.Now/Today，统一注入 TimeProvider（测试用 FakeTimeProvider）
        services.TryAddSingleton(TimeProvider.System);

        // 非 Web 宿主兜底：Application 的 Mediator Handler 注册在宿主程序集，
        // 执行端不装配真实 AI/文档适配器时保留空实现，避免容器构建期校验失败；
        // 真正调用这些命令会抛“当前宿主未启用”，不静默降级。Web 宿主随后用真实实现覆盖。
        services.TryAddSingleton<IAiModelRegistry, NullAiModelRegistry>();
        services.TryAddSingleton<IExcelImporter, NullExcelImporter>();
        services.TryAddSingleton<IDocumentRenderer, NullDocumentRenderer>();
        services.TryAddScoped<IFormSchemaGenerator, NullFormSchemaGenerator>();

        // 系统时区（唯一来源）：Excel 单元格/导出文件名与 Cron 解释共用；接口 JSON 一律 ISO 8601
        services.Configure<DisplayOptions>(configuration.GetSection(DisplayOptions.SectionName));

        // Web 宿主行为开关（HTTPS 跳转 / 可信代理链）与种子补种开关：统一经 IOptions 读取
        services.Configure<WebOptions>(configuration.GetSection(WebOptions.SectionName));
        services.Configure<SeedsOptions>(configuration.GetSection(SeedsOptions.SectionName));

        // 操作日志采集策略（容量上限 / 响应体开关 / 追加敏感字段）：配置节缺失时保持默认值
        services.Configure<OperLogOptions>(configuration.GetSection(OperLogOptions.SectionName));

        // 资源级授权统一内核：描述符目录 + 求值上下文 + 启动期校验（模块只注册描述符）
        services.AddSingleton<IResourceAccessCatalog, ResourceAccessCatalog>();
        services.AddScoped<IResourceAccessContextFactory, ResourceAccessContextFactory>();
        services.AddHostedService<ResourceAccessValidationHostedService>();

        // 字段加密：组合根只读开关决定 AOP 是否挂载；选项绑定与校验归 Platform 适配器，
        // 保证“是否加密”与“加密器”读的是同一份配置快照
        var encryption = configuration.GetSection("Encryption").Get<EncryptionOptions>() ?? new EncryptionOptions();

        services.AddMudAdminPersistence(
            configuration,
            moduleAssemblies,
            encryption.Enabled
                ? (fsql, sp) => EncryptFieldAop.Register(fsql, sp.GetRequiredService<EncryptorManager>())
                : null);
        services.AddMudAdminAiAssets(AiAssetInstallSeeds.Assets);
        services.AddMudAdminRedis(configuration);
        services.AddMudAdminIdentity(configuration);
        services.AddMudAdminPlatform(configuration);

        // 请求来源信息（IP/浏览器/OS）：默认空实现，Web 宿主用 HttpClientInfoAccessor 覆盖
        services.TryAddSingleton<IClientInfo, NullClientInfo>();

        // 推送会话端口兜底：未挂载 SSE 的宿主（JobWorker/测试组合）可解析；Api 组合根 Replace 为 SseSessionManager
        services.TryAddSingleton<IPushSessionManager, Push.NullPushSessionManager>();

        // 跨模块消息服务（落库消息盒子 + 主题广播；SSE 实现 IPushSessionManager 由宿主持有）
        services.AddScoped<SysMessageService>();
        services.AddScoped<IMessageService, NativePushMessageService>();

        // 单据编号取号端口：模块（工作流/业务模块）只依赖 Contracts，实现在 Application
        services.AddScoped<IBillCodeGenerator, BillCodeGenerator>();

        return services;
    }

}
