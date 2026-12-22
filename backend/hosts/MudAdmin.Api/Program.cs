using Mediator;

using System.Diagnostics;
using System.Globalization;

using Microsoft.Extensions.DependencyInjection.Extensions;

using MudAdmin.AI;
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
using MudAdmin.Hosting.Composition;
using MudAdmin.Hosting.Configuration;
using MudAdmin.Hosting;
using MudAdmin.Install;
using MudAdmin.Seeding;
using MudAdmin.Hosting.Observability;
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
using MudAdmin.Modules.Workflow.Ai;
using MudAdmin.Modules.Workflow.Jobs;
using MudAdmin.SharedKernel.Options;

using Scalar.AspNetCore;

using Serilog;

using Serilog.Events;

using StackExchange.Redis;

ConsoleEncoding.EnsureUtf8();
var builder = WebApplication.CreateBuilder(args);

// 配置加载顺序由 ConfigFileExtensions 统一决定：公共 → 共享环境覆盖 → appsettings → Install → 环境变量
builder.Configuration.AddMudAdminSharedConfiguration(builder.Environment.ContentRootPath,
    builder.Environment.EnvironmentName);
builder.Configuration.AddMudAdminInstallConfiguration(builder.Environment.ContentRootPath,
    builder.Configuration.GetInstallConfigFileOverride());

// 跨键一致性自检：把"要到运行期才爆炸"的组合配置提前到启动期（告警 + 拒绝启动两级）
MudAdmin.Hosting.Configuration.ConfigConsistencyValidator.ValidateOrThrow(
    builder.Configuration,
    builder.Environment.EnvironmentName,
    warning => Console.WriteLine($"[配置自检] {warning}"),
    hostRole: "api");

// 容器门禁：构建期全量校验 + 作用域校验，防止 Scoped 被 Singleton 俘获
builder.Host.UseDefaultServiceProvider((_, options) =>
{
    options.ValidateScopes = true;
    options.ValidateOnBuild = true;
});

// Serilog：sink 与保留期由代码固定；级别经 LoggingLevelBridge 从 Logging:LogLevel 映射（先清空默认提供程序避免双写）
builder.Logging.ClearProviders();
builder.Services.AddSerilog((services, cfg) =>
{
    LoggingLevelBridge.Apply(cfg, services.GetRequiredService<IConfiguration>());
    cfg.Enrich.FromLogContext()
        .Enrich.With<TraceIdEnricher>()
        .WriteTo.Console(formatProvider: CultureInfo.InvariantCulture)
        .WriteTo.File("logs/api-.log", formatProvider: CultureInfo.InvariantCulture,
            rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30)
        // 独立 error 日志：只收 Error/Fatal，无错误事件时不创建文件
        .WriteTo.File("logs/api-error-.log",
            restrictedToMinimumLevel: LogEventLevel.Error,
            formatProvider: CultureInfo.InvariantCulture,
            rollingInterval: RollingInterval.Day,
            retainedFileCountLimit: 30);
});

// 全局异常/权限/翻译过滤器；模块控制器经 ApplicationPart 接入
builder.Services.AddControllers(options =>
{
    options.Filters.Add<GlobalExceptionFilter>();
    options.Filters.Add<PermissionAuthorizationFilter>();
    options.Filters.Add<MudAdmin.Api.Serialization.TranslationResultFilter>();
}).AddApplicationPart(MudAdmin.Modules.AiKnowledge.AiKnowledgeApiModule.Assembly)
    .AddApplicationPart(MudAdmin.Modules.Demo.DemoApiModule.Assembly)
    .AddApplicationPart(DocumentLibraryApiModule.Assembly)
    .AddApplicationPart(MudAdmin.Modules.Workflow.WorkflowApiModule.Assembly);

// 全量 v1 + 5 分组的 OpenAPI 文档（契约基线抓取用）
builder.Services.AddOpenApi();
builder.Services.AddMudAdminOpenApiGroups();

// 最外层异常处理：覆盖授权与中间件阶段
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();

// 服务装配组合根：模块 → 基础设施 → 能力适配器 → 宿主服务（顺序固定，组合级测试复用）
builder.Services.AddMudAdminApiComposition(builder.Configuration, builder.Environment);

builder.Services.AddMudAdminAuthentication(builder.Configuration);
builder.Services.AddMudAdminAuthorization();
builder.Services.AddMudAdminJson();

builder.Services.AddMudAdminWebPipeline(builder.Configuration);
builder.Services.AddMudAdminSensitiveTerms();
builder.Services.AddMudAdminCaptcha(builder.Configuration);

// 上传上限取 OSS、文档中心与知识库三者较大值并留 1MB 给 multipart 头；任一为 0 即不限制（保留宿主默认）；超限是 413 而非业务错误
var ossLimit = (builder.Configuration.GetSection("Oss").Get<OssOptions>() ?? new OssOptions()).MaxFileSize;
var documentLimit = (builder.Configuration.GetSection(DocumentLibraryOptions.SectionName)
    .Get<DocumentLibraryOptions>() ?? new DocumentLibraryOptions()).MaxUploadBytes;
// 知识库单文件上限独立上调（FR-A.6），请求体闸门需同步覆盖，否则大文件在 Kestrel 层即被 413 拦截。
var knowledgeLimit = (builder.Configuration.GetSection("Ai:Rag").Get<AiRagOptions>() ?? new AiRagOptions())
    .MaxDocumentBytes;
var uploadLimit = ossLimit <= 0 || documentLimit <= 0
    ? 0
    : Math.Max(Math.Max(ossLimit, documentLimit), knowledgeLimit);
if (uploadLimit > 0)
{
    var multipartLimit = uploadLimit + 1024 * 1024;
    builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = multipartLimit);
    builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options =>
        options.MultipartBodyLengthLimit = multipartLimit);
}

// 启动自检：漏配 NotificationPublisherType 会静默失去 Inbox 去重（只查注册描述符，不实例化数据库依赖）
if (!builder.Services.Any(d =>
        d.ServiceType == typeof(MudAdmin.Persistence.FreeSql.Persistence.Inbox.IdempotentNotificationPublisher)))
{
    throw new InvalidOperationException(
        "Outbox 幂等未启用：AddMediator 必须设置 NotificationPublisherType = typeof(IdempotentNotificationPublisher)。");
}

// 生命周期不变量自检：发布器 Scoped、重连处理器 Singleton（违反即拒绝启动）
builder.Services.ValidateDiInvariants();

var app = builder.Build();

// KnownProxies 非空才启用 ForwardedHeaders；必须清空默认网段，否则本机调试信任任意 XFF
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
    app.MapScalarApiReference(options => options
            .AddDocument("v1", "全量契约")
            .AddDocuments(OpenApiGroupExtensions.All.Select(group => group.Name)))
        .AllowAnonymous();
}

app.UseExceptionHandler();

if (webOptions.HttpsRedirection)
{
    app.UseHttpsRedirection();
}

app.UseResponseCompression();

// Cors:Enabled=false 时跳过；危险组合由启动自检拦截
var corsOptions = builder.Configuration.GetSection(CorsOptions.SectionName).Get<CorsOptions>() ?? new CorsOptions();
if (corsOptions.Enabled)
{
    app.UseCors(CorsOptions.PolicyName);
}

// 请求日志追加 TraceId 与登录用户名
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

// UseRouting 必须在 API 加解密之前：[ApiEncrypt] 判定依赖已解析端点
app.UseRouting();

// 只做请求方向解密；缺密钥头直接 403
app.UseApiCrypto();

// XSS 过滤必须在模型绑定前
app.UseMudAdminXss();

var localizationOptions = builder.Configuration.GetSection(LocalizationOptions.SectionName)
    .Get<LocalizationOptions>() ?? new LocalizationOptions();
if (localizationOptions.Enabled)
{
    app.UseRequestLocalization();
}

// 认证 → 授权 → 当前用户作用域；RootPath 已由 Platform PostConfigure 绝对化，避免两套解析漂移
var ossOptions = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<OssOptions>>().Value;
var ossRoot = ossOptions.RootPath;
Directory.CreateDirectory(ossRoot);
var privateDocumentPath = ossOptions.PublicBase.TrimEnd('/') + "/" +
    MudAdmin.Application.System.DocumentFileStore.PrivateObjectPrefix;
// 私有文档路径直接 404：下载走签名 URL，不落静态文件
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

app.UseAuthentication();
app.UseMudAdminClientIdCheck();
app.UseAuthorization();
app.UseMudAdminCurrentUserScope();

app.UseMudAdminRateLimit();

// 以下中间件需在认证之后取登录用户/部门上下文
app.UseMiddleware<RepeatSubmitMiddleware>();
app.UseMiddleware<OperLogMiddleware>();

app.UseMudAdminSensitiveTerms();

app.MapControllers();

app.MapMudAdminMcp().RequireAuthorization();

// /health 静态存活（不触达 DB）；/health/ready 按 ready tag 过滤依赖，故障返回 503 + 明细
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

/// <summary>契约测试入口标记（WebApplicationFactory&lt;Program&gt; 启动真实组合根）</summary>
public partial class Program
{
}
