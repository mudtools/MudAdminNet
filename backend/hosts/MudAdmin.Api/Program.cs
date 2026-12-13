using Mediator;

using System.Diagnostics;
using System.Globalization;

using Microsoft.Extensions.DependencyInjection.Extensions;

using MudAdmin.Ai;
using MudAdmin.Api;
using MudAdmin.Api.Ai;
using MudAdmin.Api.Authentication;
using MudAdmin.Api.Captcha;
using MudAdmin.Api.Filters;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

using MudAdmin.Api.Middleware;
using MudAdmin.Api.OpenApi;
using MudAdmin.Api.Pipeline;
using MudAdmin.Api.Serialization;
using MudAdmin.Application;
using MudAdmin.Documents;
using MudAdmin.Api.Composition;
using MudAdmin.Infrastructure.Configuration;
using MudAdmin.Install;
using MudAdmin.Seeding;
using MudAdmin.Infrastructure.Observability;
using MudAdmin.Platform.Scheduling.Broadcast;
using MudAdmin.Platform.Scheduling.Composition;
using MudAdmin.Platform.Scheduling.Execution;
using MudAdmin.Platform.Scheduling.Hosting;
using MudAdmin.Platform.Scheduling.Instances;
using MudAdmin.Platform.Scheduling.Jobs;
using MudAdmin.Platform.Scheduling.Management;
using MudAdmin.Platform.Scheduling.Persistence;
using MudAdmin.Platform.Storage;
using MudAdmin.Modules.AiKnowledge;
using MudAdmin.Modules.AiKnowledge.Jobs;
using MudAdmin.Modules.Demo;
using MudAdmin.Modules.Demo.Jobs;
using MudAdmin.Modules.DocumentLibrary;
using MudAdmin.Modules.DocumentLibrary.Jobs;
using MudAdmin.Modules.Workflow;
using MudAdmin.Modules.Workflow.Jobs;
using MudAdmin.SharedKernel.Options;

using Scalar.AspNetCore;

using Serilog;

using Serilog.Events;

using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

// —— 配置加载顺序（与 JobWorker 完全一致，单一入口 ConfigFileExtensions）：
//    公共配置（最低优先级） → 共享环境覆盖（可选） → appsettings.json → appsettings.{Env}.json → appsettings.Install.json → 环境变量 ——
builder.Configuration.AddMudAdminSharedConfiguration(builder.Environment.ContentRootPath,
    builder.Environment.EnvironmentName);
builder.Configuration.AddMudAdminInstallConfiguration(builder.Environment.ContentRootPath,
    builder.Configuration.GetInstallConfigFileOverride());

// —— 跨键一致性自检：把"要到运行期才爆炸"的组合配置提前到启动期（告警 + 拒绝启动两级）——
MudAdmin.Infrastructure.Configuration.ConfigConsistencyValidator.ValidateOrThrow(
    builder.Configuration,
    builder.Environment.EnvironmentName,
    warning => Console.WriteLine($"[配置自检] {warning}"),
    hostRole: "api");

// —— 容器门禁：构建期全量校验 + 作用域校验（docs/需求说明-01-系统基础设施.md：
//    Scoped IFreeSql/UnitOfWorkManager 不得被 Singleton 俘获）——
builder.Host.UseDefaultServiceProvider((_, options) =>
{
    options.ValidateScopes = true;
    options.ValidateOnBuild = true;
});

// —— 日志：Serilog（源端 logback；结构化 + 文件滚动）——
// sink 与保留期由代码固定（仓库不含 Serilog 节），级别由 Logging:LogLevel 经 LoggingLevelBridge 映射
// 到 Serilog（SerilogLoggerFactory 会顶替 ILoggerFactory 且不读 MEL 过滤，必须显式桥接，详见该类型注释）。
// 先清空默认 Console/Debug 提供程序，避免与 Serilog 的 Console sink 双写。
// TraceIdEnricher：全部日志事件关联 Activity.Current.TraceId（与 OTel trace 互查）
builder.Logging.ClearProviders();
builder.Services.AddSerilog((services, cfg) =>
{
    LoggingLevelBridge.Apply(cfg, services.GetRequiredService<IConfiguration>());
    cfg.Enrich.FromLogContext()
        .Enrich.With<TraceIdEnricher>()
        .WriteTo.Console(formatProvider: CultureInfo.InvariantCulture)
        .WriteTo.File("logs/api-.log", formatProvider: CultureInfo.InvariantCulture,
            rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30)
        // 独立错误日志（对应源端 logback 的 sys-error.log）：只收 Error/Fatal，与全量日志并存；
        // 无错误事件时不创建文件（Sink 惰性创建）。
        .WriteTo.File("logs/api-error-.log",
            restrictedToMinimumLevel: LogEventLevel.Error,
            formatProvider: CultureInfo.InvariantCulture,
            rollingInterval: RollingInterval.Day,
            retainedFileCountLimit: 30);
});

// —— MVC + 异常/权限/翻译过滤器（源 GlobalExceptionHandler / @SaCheckPermission / @Translation）——
// 模块控制器经 ApplicationPart 接入（全局过滤器天然覆盖）；裁剪模块时同步删除对应 AddApplicationPart
builder.Services.AddControllers(options =>
{
    options.Filters.Add<GlobalExceptionFilter>();
    options.Filters.Add<PermissionAuthorizationFilter>();
    options.Filters.Add<MudAdmin.Api.Serialization.TranslationResultFilter>();
}).AddApplicationPart(MudAdmin.Modules.AiKnowledge.AiKnowledgeApiModule.Assembly)
    .AddApplicationPart(MudAdmin.Modules.Demo.DemoApiModule.Assembly)
    .AddApplicationPart(DocumentLibraryApiModule.Assembly)
    .AddApplicationPart(MudAdmin.Modules.Workflow.WorkflowApiModule.Assembly);

// —— OpenAPI：全量 v1 文档 + 源端 5 分组（docs/需求说明-01-系统基础设施.md；v1 保留给契约基线与 plus-ui 全量抓取）——
builder.Services.AddOpenApi();
builder.Services.AddMudAdminOpenApiGroups();

// —— 最外层异常处理：覆盖授权/中间件阶段（MVC 异常过滤器覆盖不到）——
// AddProblemDetails 仅用于满足 UseExceptionHandler 的中间件构造要求；
// 所有异常都会先被 GlobalExceptionHandler 处理为统一 R 错误体。
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();

// —— 应用层：FluentValidation + 事务管道（仅 Command 生效）——
builder.Services.AddMudAdminApplication();

// —— CQRS：Mediator（SourceGenerator 已装在 MudAdmin.Api，扫描引用程序集中的 Handler，
//    包括 Infrastructure.ReadModels 的读侧实现）——
builder.Services.AddMediator(options =>
{
    // Scoped：与 FreeSql/仓储/用户上下文生命周期一致（docs/需求说明-01-系统基础设施.md Scoped 生命周期验证点）
    options.ServiceLifetime = ServiceLifetime.Scoped;
    options.GenerateTypesAsInternal = false;
    // Inbox 幂等：所有通知 Handler 自动经 message_id + handler 去重（无 Outbox 环境值时保持原顺序调用）
    options.NotificationPublisherType = typeof(MudAdmin.Persistence.FreeSql.Persistence.Inbox.IdempotentNotificationPublisher);
});

// —— 业务模块（可裁剪）：清单供实体映射/调度扫描共用；新增模块 = 清单加一项 + 一行装配 ——
var moduleAssemblies = new[]
{
    AiKnowledgeModule.Assembly,
    DemoModule.Assembly,
    DocumentLibraryModule.Assembly,
    WorkflowModule.Assembly
};
builder.Services.AddMudAdminAiKnowledgeModule(builder.Configuration);
builder.Services.AddMudAdminDemoModule();
builder.Services.AddMudAdminDocumentLibraryModule(builder.Configuration);
builder.Services.AddMudAdminWorkflowModule(builder.Configuration);

// —— 基础设施：FreeSql / Redis 端口 / Identity+BCrypt / Token 服务 / 数据权限 / 仓储 / 翻译 / 加密 ——
builder.Services.AddMudAdminInfrastructure(builder.Configuration, moduleAssemblies);

// 对象存储从 AddMudAdminPlatform 迁出为独立装配（Api / JobWorker / AiWorker 各自显式调用）
builder.Services.AddMudAdminStorage(builder.Configuration);

// 组合根按宿主能力拆分：Web 宿主显式装配文档与 AI（JobWorker 不加载这两者）
builder.Services.AddMudAdminDocuments(builder.Configuration);
builder.Services.AddMudAdminAi(builder.Configuration);

// —— 首次安装向导：状态文件与令牌不依赖数据库；安装过程按用户填写参数动态建库建表 ——
builder.Services.AddMudAdminInstall(builder.Configuration, builder.Environment.ContentRootPath, moduleAssemblies);

// —— 调度（管理端模式）：只注册执行器元数据，不创建触发器/不参与广播；
//    调度执行由 JobWorker 承担（生产共享 AdoJobStore 集群，见 docs/需求说明-01-系统基础设施.md）。——
builder.Services.AddMudAdminScheduling(builder.Configuration,
    typeof(SchedulingExtensions).Assembly, typeof(Program).Assembly,
    AiKnowledgeJobsModule.Assembly, DemoJobsModule.Assembly,
    DocumentLibraryJobsModule.Assembly, WorkflowJobsModule.Assembly);

// —— 镜像调度器（docs/需求说明-01-系统基础设施.md §9.5.3）：AiWorker 是独立执行端，使用
//    mudadmin-ai / QRTZ_AI_ 物理隔离表集；管理端只读镜像，使任务列表/手动触发/暂停可跨两个执行端聚合。
//    不注册 Jobs 消费、不启动执行：任务由 AiWorker 执行，本端仅管理。
builder.Services.AddMudAdminSchedulingMirror(builder.Configuration, "mudadmin-ai", "QRTZ_AI_");

// —— 认证完整：JwtBearer 事件 + JSON 管线（大数/日期/脱敏）+ 异步翻译过滤 + 客户端信息端口 + 验证码配置 ——
builder.Services.AddMudAdminAuthentication(builder.Configuration);
builder.Services.AddMudAdminJson();

// —— 请求管道横切（docs/需求说明-01-系统基础设施.md）：HTTPS 跳转/响应压缩/CORS/XSS/本地化/clientid/限流 ——
builder.Services.AddMudAdminWebPipeline(builder.Configuration);
builder.Services.AddMudAdminSensitiveTerms();
builder.Services.AddMudAdminCaptcha(builder.Configuration);

// —— 上传体积上限：Kestrel/FormOptions 默认 30MB，超限会变成 413 异常页而非业务错误。
//    通用 OSS 与文档中心各自声明上限，宿主取较大值并留 1MB 给 multipart 头部；
//    具体用例仍按自身配置校验并返回中文业务错误。
//    MaxFileSize<=0 / MaxUploadBytes<=0 表示对应通道不限制；两者均不限制时保留宿主默认上限。——
var ossLimit = (builder.Configuration.GetSection("Oss").Get<OssOptions>() ?? new OssOptions()).MaxFileSize;
var documentLimit = (builder.Configuration.GetSection(DocumentLibraryOptions.SectionName)
    .Get<DocumentLibraryOptions>() ?? new DocumentLibraryOptions()).MaxUploadBytes;
var uploadLimit = ossLimit <= 0 || documentLimit <= 0 ? 0 : Math.Max(ossLimit, documentLimit);
if (uploadLimit > 0)
{
    var multipartLimit = uploadLimit + 1024 * 1024;
    builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = multipartLimit);
    builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options =>
        options.MultipartBodyLengthLimit = multipartLimit);
}

// —— 可观测（docs/需求说明-01-系统基础设施.md）：Activity/Meter + ASP.NET Core/HTTP/Runtime 埋点；默认不导出，接入导出器即生效 ——
builder.Services.AddMudAdminObservability(builder.Configuration, "mudadmin-api",
    tracing => tracing.AddAspNetCoreInstrumentation(),
    metrics => metrics.AddAspNetCoreInstrumentation());

// —— AI（docs/需求说明-01-系统基础设施.md：Microsoft Agent Framework + MCP SDK）——
// 模型清单跨实例失效订阅只属于 Web 宿主（执行端不处理 AI 会话）
builder.Services.AddMudAdminAiModelInvalidation();
// 工具两处共用 IAiToolService：AIFunction（Agent 的 ChatOptions.Tools）与 McpServerTool（POST /mcp）
builder.Services.AddMudAdminAiTools();
// MCP：工具集按请求从 AIFunction 转换（McpToolsetFactory），会话表跨请求复用 transport/server
builder.Services.AddSingleton<McpToolsetFactory>();
builder.Services.AddSingleton<McpSessionStore>();
// —— API 接口加解密（对应源 api-decrypt + @ApiEncrypt：RSA 传 AES 密钥，头 encrypt-key）——
builder.Services.Configure<ApiDecryptOptions>(builder.Configuration.GetSection("ApiDecrypt"));
builder.Services.AddHttpContextAccessor();
builder.Services.Replace(ServiceDescriptor.Singleton<MudAdmin.Api.Contracts.Context.IClientInfo,
    MudAdmin.Api.Context.HttpClientInfoAccessor>());

// —— 推送（SSE + Redis pub/sub）：/resource/message 长连接 + 跨节点广播（源 common-push，docs/需求说明-01-系统基础设施.md）——
// Message:Enabled=false 时不订阅 Redis、不跑心跳，IPushSessionManager 保持 Infrastructure 注册的空实现
// （消息落库不受影响，SSE 端点直接返回业务错误）；会话管理器本身仍注册，供控制器解析并读取开关。
builder.Services.Configure<MudAdmin.Api.Push.PushOptions>(builder.Configuration.GetSection("Message"));
builder.Services.AddSingleton<MudAdmin.Api.Push.SseSessionManager>();
// 登录欢迎消息：依赖全是 Singleton（ICacheStore / IPushSessionManager / IOptions / TimeProvider），无 captive dependency
builder.Services.AddSingleton<MudAdmin.Api.Push.LoginWelcomeNotifier>();
var pushOptions = builder.Configuration.GetSection("Message").Get<MudAdmin.Api.Push.PushOptions>()
                  ?? new MudAdmin.Api.Push.PushOptions();
if (pushOptions.Enabled)
{
    builder.Services.Replace(ServiceDescriptor.Singleton<MudAdmin.Api.Contracts.Push.IPushSessionManager>(
        sp => sp.GetRequiredService<MudAdmin.Api.Push.SseSessionManager>()));
    builder.Services.AddSingleton<MudAdmin.Api.Contracts.Caching.IRedisReconnectHandler>(
        sp => sp.GetRequiredService<MudAdmin.Api.Push.SseSessionManager>());
    builder.Services.AddHostedService(sp => sp.GetRequiredService<MudAdmin.Api.Push.SseSessionManager>());
}

// —— 二级缓存（HybridCache L1 内存 + L2 Redis）由 AddMudAdminInfrastructure 注册，
// L2 使用动态解析当前 Redis 库号的 RedisDistributedCache，避免热切换后持有旧 IDatabase。 ——

// 启动自检：Outbox 幂等依赖自定义通知发布器，防止宿主漏配 NotificationPublisherType 导致静默失去去重。
// 只检查注册描述符，不实例化（避免拖起懒加载的数据库连接，DiSmoke 无连接串也能启动）。
if (!builder.Services.Any(d =>
        d.ServiceType == typeof(MudAdmin.Persistence.FreeSql.Persistence.Inbox.IdempotentNotificationPublisher)))
{
    throw new InvalidOperationException(
        "Outbox 幂等未启用：AddMediator 必须设置 NotificationPublisherType = typeof(IdempotentNotificationPublisher)。");
}

var app = builder.Build();

// 0. 可信代理链（docs/需求说明-02-组织机构权限架构.md P0）：Web:KnownProxies 非空时启用 ForwardedHeaders，
//    从右向左剥离已知代理还原真实客户端 IP；为空时不启用，XFF 头被完全忽略（不可伪造）。
//    必须显式构造 options 并清空 KnownIPNetworks：默认注册含 loopback 与保留网段，本机调试会信任任意 XFF。
//    （.NET 10 起 ForwardedHeadersOptions 位于 Microsoft.AspNetCore.Builder，网段类型为 System.Net.IPNetwork）
var webOptions = builder.Configuration.GetSection(WebOptions.SectionName).Get<WebOptions>() ?? new WebOptions();
var knownProxies = webOptions.KnownProxies;
if (knownProxies.Length > 0)
{
    var forwardedOptions = new Microsoft.AspNetCore.Builder.ForwardedHeadersOptions
    {
        ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor
                           | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto
    };
    forwardedOptions.KnownIPNetworks.Clear();
    foreach (var proxy in knownProxies)
    {
        if (proxy.Contains('/'))
        {
            forwardedOptions.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(proxy));
        }
        else
        {
            forwardedOptions.KnownProxies.Add(System.Net.IPAddress.Parse(proxy));
        }
    }

    app.UseForwardedHeaders(forwardedOptions);
}

if (app.Environment.IsLocalOrDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    // Scalar 按文档名列出全量 v1 与 5 个分组（源 springdoc 分组下拉的等价体验）
    app.MapScalarApiReference(options => options
            .AddDocument("v1", "全量契约")
            .AddDocuments(OpenApiGroupExtensions.All.Select(group => group.Name)))
        .AllowAnonymous();
}

app.UseExceptionHandler(); // 1. 最外层：授权/中间件阶段异常 → 统一 R 错误体

// 2. HTTPS 跳转：生产由入口反向代理终止 TLS，默认关闭，避免反代后重定向环路
if (webOptions.HttpsRedirection)
{
    app.UseHttpsRedirection();
}

app.UseResponseCompression(); // 3. Brotli/Gzip（SSE 的 text/event-stream 不在 MIME 白名单，不会被缓冲）

// 4. 跨域（源 ResourcesConfig#corsFilter）：Cors:Enabled=false 时策略未注册，跳过
// AllowAnyOrigin+AllowCredentials 的危险组合由启动自检拦截（非 Development 直接拒绝启动），此处不再重复告警。
var corsOptions = builder.Configuration.GetSection(CorsOptions.SectionName).Get<CorsOptions>() ?? new CorsOptions();
if (corsOptions.Enabled)
{
    app.UseCors(CorsOptions.PolicyName);
}

// 5. 请求日志：追加 TraceId（同 Activity.Current）与 UserName（认证中间件交接的登录用户，匿名不写）
app.UseSerilogRequestLogging(options => options.EnrichDiagnosticContext = (diagnostic, httpContext) =>
{
    var traceId = Activity.Current?.TraceId;
    if (traceId is not null && traceId != default(ActivityTraceId))
    {
        diagnostic.Set("TraceId", traceId.Value.ToString());
    }
    if (httpContext.Items[TokenConstants.LoginUserKey] is LoginUser { Username.Length: > 0 } user)
    {
        diagnostic.Set("UserName", user.Username);
    }
});

// 9. 显式路由：使后续中间件可取端点元数据（管道顺序见 docs/需求说明-01-系统基础设施.md；
// [ApiEncrypt] 判定依赖已解析端点，故 UseRouting 提到 API 加解密之前——相对方案第 9 级的唯一必要偏差）
app.UseRouting();

// 6. API 接口加解密（对应源 CryptoFilter）：请求体解密先于模型绑定与认证；
// 标注 [ApiEncrypt] 的端点缺密钥头直接 403；只做请求方向解密（响应恒为明文，无私钥随前端分发）
app.UseApiCrypto();

// 7. XSS 过滤（对应源 XssFilter）：必须在模型绑定前，上传/SSE/显式 [SkipXss] 端点跳过
app.UseMudAdminXss();

// 8. 请求本地化（对应源 MessageSource/LocaleResolver）
var localizationOptions = builder.Configuration.GetSection(LocalizationOptions.SectionName)
    .Get<LocalizationOptions>() ?? new LocalizationOptions();
if (localizationOptions.Enabled)
{
    app.UseRequestLocalization();
}

// 认证 → 授权 → 请求上下文（迁移作用域/上下文清理），顺序见 docs/需求说明-01-系统基础设施.md
// 本地对象存储静态文件（Oss:RootPath 映射到 Oss:PublicBase；S3 场景由存储服务直出 URL，不经此处）
// RootPath 已在 Platform 的 PostConfigure 中按内容根解析并绝对化，此处直接使用，避免两套解析规则漂移
var ossOptions = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<OssOptions>>().Value;
var ossRoot = ossOptions.RootPath;
Directory.CreateDirectory(ossRoot);
var privateDocumentPath = ossOptions.PublicBase.TrimEnd('/') + "/" +
    MudAdmin.Application.System.DocumentFileStore.PrivateObjectPrefix;
app.UseWhen(context => context.Request.Path.Value?.StartsWith(privateDocumentPath,
        StringComparison.OrdinalIgnoreCase) == true,
    branch => branch.Run(async context =>
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        await Task.CompletedTask;
    }));
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(ossRoot),
    RequestPath = ossOptions.PublicBase
});

app.UseAuthentication(); // 10. JwtBearer 验签 + Redis 会话双重校验
app.UseMudAdminClientIdCheck(); // 11. clientid 一致性 + sys_client 运行期策略
app.UseAuthorization(); // 12. [RequirePermission] 动态 Policy
app.UseMudAdminCurrentUserScope();

app.UseMudAdminRateLimit(); // 13. [RateLimit] → Redis 固定窗口（需登录用户分区）

// 防重复提交（源 @RepeatSubmit）：需在认证之后取登录用户
app.UseMiddleware<RepeatSubmitMiddleware>(); // 14

// 操作日志（源 @Log + LogAspect）：需在认证之后，才能取到登录用户/部门上下文
app.UseMiddleware<OperLogMiddleware>(); // 15

// 业务敏感词双向脱敏：OperLog 内侧（日志记录脱敏后响应）、MapControllers 外侧（模型绑定前还原）
app.UseMudAdminSensitiveTerms(); // 16

app.MapControllers();

// —— MCP 端点（Streamable HTTP，协议处理由 ModelContextProtocol SDK 承载）——
app.MapMudAdminMcp().RequireAuthorization();

// 健康检查（存活/就绪分离）：
// /health 静态 liveness——进程存活即可应答，供负载均衡摘流判定，不触达数据库；
// /health/ready 就绪探针——按 tag ready 过滤（DB/Redis/MQTT/RabbitMQ），依赖故障返回 503 + 明细 JSON。
app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "mudadmin-api" })).AllowAnonymous();
app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("ready"),
    ResponseWriter = async (context, report) =>
    {
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsJsonAsync(new
        {
            status = report.Status.ToString(),
            totalDurationMs = report.TotalDuration.TotalMilliseconds,
            entries = report.Entries.Select(entry => new
            {
                name = entry.Key,
                status = entry.Value.Status.ToString(),
                description = entry.Value.Description,
                durationMs = entry.Value.Duration.TotalMilliseconds
            })
        });
    }
}).AllowAnonymous();

app.Run();

/// <summary>
/// 程序集入口标记：契约测试（tests/MudAdmin.ContractTests）用 WebApplicationFactory&lt;Program&gt;
/// 启动真实组合根，导出 OpenAPI 与黄金报文做基线 diff。
/// </summary>
public partial class Program
{
}
