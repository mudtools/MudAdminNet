using Microsoft.Extensions.DependencyInjection.Extensions;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Documents.Print;
using MudAdmin.Api.Contracts.Notifications;
using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Caching.Redis;
using MudAdmin.Infrastructure.Abstractions.Security;
using MudAdmin.Hosting.Configuration;
using MudAdmin.Http.Outbound;
using MudAdmin.Hosting.Context;
using MudAdmin.Hosting;
using MudAdmin.Hosting.Permissions;
using MudAdmin.Hosting.Push;
using MudAdmin.Persistence.FreeSql;
using MudAdmin.Platform.Serialization.Encryption;
using MudAdmin.SharedKernel.Options;

using System.Reflection;

namespace MudAdmin.Hosting;

/// <summary>
/// 执行端（JobWorker / AiWorker）组合根：持久化 + 缓存 + 权限内核 + 字段加密 + 端口兜底。
/// 与 Web 组合根（<c>MudAdmin.Api.Composition.WebInfrastructureExtensions</c>）共用同一份装配语义，
/// 但不加载 Identity / Platform 其余能力 / Documents / Ai 适配器。
/// </summary>
public static class WorkerInfrastructureExtensions
{
    public static IServiceCollection AddMudAdminWorkerInfrastructure(this IServiceCollection services,
        IConfiguration configuration, Assembly[]? moduleAssemblies = null, bool registerOutboxRelay = false)
    {
        // 统一时钟端口：业务代码禁止 DateTime.Now/Today，统一注入 TimeProvider（测试用 FakeTimeProvider）
        services.TryAddSingleton(TimeProvider.System);

        // 系统时区（唯一来源）：Excel 单元格/导出文件名与 Cron 解释共用；接口 JSON 一律 ISO 8601
        services.Configure<DisplayOptions>(configuration.GetSection(DisplayOptions.SectionName));

        // 部署形态画像（Demo 守卫 / 调度配置快照共用）：绑定点放在所有宿主必经的组合根，
        // 否则 IOptions<DeploymentOptions> 只会拿到默认 Single，Cluster/ApiOnly/Demo 全部失真
        services.Configure<DeploymentOptions>(configuration.GetSection(DeploymentOptions.SectionName));

        // 操作日志采集策略（容量上限 / 响应体开关 / 追加敏感字段）：配置节缺失时保持默认值
        services.Configure<OperLogOptions>(configuration.GetSection(OperLogOptions.SectionName));

        // 数据保留期（唯一入口）：四个清理任务、文档回收站/访问日志、工作流历史、技能宽限共用；
        // 绑定点放在所有宿主都会经过的组合根，避免"某个宿主忘了绑 → 配置静默失效"
        services.Configure<RetentionOptions>(configuration.GetSection(RetentionOptions.SectionName));
        services.AddSingleton<IValidateOptions<RetentionOptions>, RetentionOptionsValidator>();
        services.AddOptions<RetentionOptions>().ValidateOnStart();

        // 出站策略（唯一入口）：工作流连接器 / 表单远程数据源 / AI 远程文件解析共用同一套三态语义；
        // AllowList 空白名单、Disabled 配了白名单等组合在启动期拒绝，不等首次出站才暴露
        services.Configure<OutboundPolicyOptions>(configuration.GetSection(OutboundPolicyOptions.SectionName));
        services.AddSingleton<IValidateOptions<OutboundPolicyOptions>, OutboundPolicyOptionsValidator>();
        services.AddOptions<OutboundPolicyOptions>().ValidateOnStart();

        // 统一出站：全部出口登记册 + 传输护栏在组合根一次性装配（全仓唯一 AddHttpClient 所在）
        services.AddMudAdminOutboundHttp();

        // 资源级授权统一内核：描述符目录 + 求值上下文 + 启动期校验（模块只注册描述符）
        services.AddSingleton<IResourceAccessCatalog, ResourceAccessCatalog>();
        services.AddScoped<IResourceAccessContextFactory, ResourceAccessContextFactory>();
        services.AddHostedService<ResourceAccessValidationHostedService>();

        // 字段加密：选项绑定 + 启动校验 + AOP 挂载（三宿主共用同一份语义）
        services.Configure<EncryptionOptions>(configuration.GetSection("Encryption"));
        var encryption = configuration.GetSection("Encryption").Get<EncryptionOptions>() ?? new EncryptionOptions();
        if (encryption.Enabled)
        {
            encryption.Validate();
        }

        services.AddSingleton<EncryptorManager>();

        services.AddMudAdminPersistence(
            configuration,
            moduleAssemblies,
            encryption.Enabled
                ? (fsql, sp) => EncryptFieldAop.Register(fsql, sp.GetRequiredService<EncryptorManager>())
                : null,
            registerOutboxRelay: registerOutboxRelay);
        services.AddMudAdminRedis(configuration);

        // 请求来源信息（IP/浏览器/OS）：执行端无 HTTP 上下文，空实现即可
        services.TryAddSingleton<ICurrentUser, CurrentUserAccessor>();
        services.TryAddSingleton<IClientInfo, NullClientInfo>();

        // 推送会话端口兜底：执行端不挂载 SSE
        services.TryAddSingleton<IPushSessionManager, NullPushSessionManager>();

        // 非 Web 宿主的端口兜底（真实实现位于 Api / Identity / Documents / Platform）：
        // 容器构建期校验仍会解析白名单内 Handler 的构造依赖，缺失即启动失败
        services.TryAddSingleton<IAiModelRegistry, NullAiModelRegistry>();
        services.TryAddSingleton<IAiQuotaResolver, NullAiQuotaResolver>();
        services.TryAddSingleton<IExcelImporter, NullExcelImporter>();
        services.TryAddSingleton<IDocumentRenderer, NullDocumentRenderer>();
        services.TryAddScoped<IFormSchemaGenerator, NullFormSchemaGenerator>();
        services.TryAddSingleton<IPasswordVerifier, NullPasswordVerifier>();
        services.TryAddSingleton<IExcelExporter, NullExcelExporter>();
        services.TryAddSingleton<IDocumentDocxGenerator, NullDocumentDocxGenerator>();
        services.TryAddSingleton<INativePushSender, NullNativePushSender>();
        // 知识库导入授权（真实实现依赖 IAiKnowledgeAccessGuard，Web 用户操作链路）与文档文本抽取：
        // 执行端只读模型会引用，但任务链路不发起，缺失由容器校验暴露而不是启动后失败
        services.TryAddScoped<IDocumentKnowledgeImportAuthorizer, NullDocumentKnowledgeImportAuthorizer>();
        services.TryAddSingleton<IDocumentTextExtractor, NullDocumentTextExtractor>();
        // 文档中心的导入并发门禁与原文下载权限：AiWorker 不装配 DocumentLibrary，缺这两个端口容器校验即失败
        services.TryAddScoped<IDocumentKnowledgeImportGuard, NullDocumentKnowledgeImportGuard>();
        services.TryAddScoped<IDocumentDownloadAccessReader, NullDocumentDownloadAccessReader>();

        // 跨模块消息服务（落库消息盒子 + 主题广播）与单据编号取号：
        // Workflow / DocumentLibrary / AiKnowledge 的 Core Handler 直接注入这两个端口，执行端必须可解析
        services.AddScoped<SysMessageService>();
        services.AddScoped<IMessageService, NativePushMessageService>();
        services.AddScoped<IBillCodeGenerator, BillCodeGenerator>();

        return services;
    }
}
