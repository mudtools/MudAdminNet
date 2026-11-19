using Mediator;

using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.DependencyInjection.Extensions;

using RuoYi.Api.Authentication;
using RuoYi.Api.Captcha;
using RuoYi.Api.Filters;
using RuoYi.Api.Middleware;
using RuoYi.Api.Serialization;
using RuoYi.Application;
using RuoYi.Infrastructure;
using RuoYi.Infrastructure.Install;
using RuoYi.Infrastructure.Scheduling;
using RuoYi.Modules.Demo;
using RuoYi.Modules.Workflow;
using RuoYi.SharedKernel.Options;

using Scalar.AspNetCore;

using Serilog;

using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

// —— 安装向导写入的配置覆盖文件：位于 appsettings.json 之后、环境变量之前，
//    保证容器/编排通过环境变量托管的配置仍然优先。——
var installConfigPath = Path.Combine(builder.Environment.ContentRootPath, "appsettings.Install.json");
builder.Configuration.AddJsonFile(installConfigPath, optional: true, reloadOnChange: false);
builder.Configuration.AddEnvironmentVariables();

// —— 容器门禁：构建期全量校验 + 作用域校验（transaction-refactor-plan §3.2：
//    Scoped IFreeSql/UnitOfWorkManager 不得被 Singleton 俘获）——
builder.Host.UseDefaultServiceProvider((_, options) =>
{
    options.ValidateScopes = true;
    options.ValidateOnBuild = true;
});

// —— 日志：Serilog（源端 logback；结构化 + 文件滚动）——
builder.Host.UseSerilog((context, services, cfg) => cfg
    .ReadFrom.Configuration(context.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File("logs/api-.log", rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30));

// —— MVC + 异常/权限/翻译过滤器（源 GlobalExceptionHandler / @SaCheckPermission / @Translation）——
// 模块控制器经 ApplicationPart 接入（全局过滤器天然覆盖）；裁剪模块时同步删除对应 AddApplicationPart
builder.Services.AddControllers(options =>
{
    options.Filters.Add<GlobalExceptionFilter>();
    options.Filters.Add<PermissionAuthorizationFilter>();
    options.Filters.Add<RuoYi.Api.Serialization.TranslationResultFilter>();
}).AddApplicationPart(RuoYi.Modules.Demo.DemoModule.Assembly)
    .AddApplicationPart(RuoYi.Modules.Workflow.WorkflowModule.Assembly);

builder.Services.AddOpenApi();

// —— 最外层异常处理：覆盖授权/中间件阶段（MVC 异常过滤器覆盖不到）——
// AddProblemDetails 仅用于满足 UseExceptionHandler 的中间件构造要求；
// 所有异常都会先被 GlobalExceptionHandler 处理为统一 R 错误体。
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();

// —— 应用层：FluentValidation + 事务管道（仅 Command 生效）——
builder.Services.AddRuoYiApplication();

// —— CQRS：Mediator（SourceGenerator 已装在 RuoYi.Api，扫描引用程序集中的 Handler，
//    包括 Infrastructure.ReadModels 的读侧实现）——
builder.Services.AddMediator(options =>
{
    // Scoped：与 FreeSql/仓储/用户上下文生命周期一致（docs §3.2 Scoped 生命周期验证点）
    options.ServiceLifetime = ServiceLifetime.Scoped;
    options.GenerateTypesAsInternal = false;
    // Inbox 幂等：所有通知 Handler 自动经 message_id + handler 去重（无 Outbox 环境值时保持原顺序调用）
    options.NotificationPublisherType = typeof(RuoYi.Infrastructure.Persistence.Inbox.IdempotentNotificationPublisher);
});

// —— 业务模块（可裁剪）：清单供实体映射/调度扫描共用；新增模块 = 清单加一项 + 一行装配 ——
var moduleAssemblies = new[] { DemoModule.Assembly, WorkflowModule.Assembly };
builder.Services.AddRuoYiDemoModule();
builder.Services.AddRuoYiWorkflowModule();

// —— 基础设施：FreeSql / Redis 端口 / Identity+BCrypt / Token 服务 / 数据权限 / 仓储 / 翻译 / 加密 ——
builder.Services.AddRuoYiInfrastructure(builder.Configuration, moduleAssemblies);

// —— 首次安装向导：状态文件与令牌不依赖数据库；安装过程按用户填写参数动态建库建表 ——
builder.Services.AddRuoYiInstall(builder.Configuration, builder.Environment.ContentRootPath, moduleAssemblies);

// —— 调度（管理端模式）：只注册执行器元数据，不创建触发器/不参与广播；
//    调度执行由 JobWorker 承担（生产共享 AdoJobStore 集群，见 docs §5.7）。——
builder.Services.AddRuoYiScheduling(builder.Configuration, [typeof(Program).Assembly, .. moduleAssemblies]);

// —— 认证完整：JwtBearer 事件 + JSON 管线（大数/日期/脱敏）+ 异步翻译过滤 + 客户端信息端口 + 验证码配置 ——
builder.Services.AddRuoYiAuthentication(builder.Configuration);
builder.Services.AddRuoYiJson();
builder.Services.AddRuoYiCaptcha(builder.Configuration);
// —— API 接口加解密（对应源 api-decrypt + @ApiEncrypt：RSA 传 AES 密钥，头 encrypt-key）——
builder.Services.Configure<ApiDecryptOptions>(builder.Configuration.GetSection("ApiDecrypt"));
builder.Services.AddHttpContextAccessor();
builder.Services.Replace(ServiceDescriptor.Singleton<RuoYi.Api.Contracts.Context.IClientInfo,
    RuoYi.Api.Context.HttpClientInfoAccessor>());

// —— 推送（SSE + Redis pub/sub）：/resource/message 长连接 + 跨节点广播（源 common-push，docs §5.9/1.10）——
builder.Services.Configure<RuoYi.Api.Push.PushOptions>(builder.Configuration.GetSection("Message"));
builder.Services.AddSingleton<RuoYi.Api.Push.SseSessionManager>();
builder.Services.Replace(ServiceDescriptor.Singleton<RuoYi.Api.Contracts.Push.IPushSessionManager>(
    sp => sp.GetRequiredService<RuoYi.Api.Push.SseSessionManager>()));
builder.Services.AddHostedService(sp => sp.GetRequiredService<RuoYi.Api.Push.SseSessionManager>());

// —— 二级缓存（HybridCache L1 内存 + L2 Redis）：复用基础设施的单一 Redis 连接 ——
builder.Services.AddHybridCache();
builder.Services.AddStackExchangeRedisCache(_ => { });
builder.Services.AddOptions<RedisCacheOptions>()
    .Configure<IConnectionMultiplexer>((options, multiplexer) =>
        options.ConnectionMultiplexerFactory = () => Task.FromResult(multiplexer));

// 启动自检：Outbox 幂等依赖自定义通知发布器，防止宿主漏配 NotificationPublisherType 导致静默失去去重。
// 只检查注册描述符，不实例化（避免拖起懒加载的数据库连接，DiSmoke 无连接串也能启动）。
if (!builder.Services.Any(d =>
        d.ServiceType == typeof(RuoYi.Infrastructure.Persistence.Inbox.IdempotentNotificationPublisher)))
{
    throw new InvalidOperationException(
        "Outbox 幂等未启用：AddMediator 必须设置 NotificationPublisherType = typeof(IdempotentNotificationPublisher)。");
}

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    app.MapScalarApiReference().AllowAnonymous();
}

app.UseExceptionHandler(); // 最外层：授权/中间件阶段异常 → 统一 R 错误体

app.UseSerilogRequestLogging();

// 显式路由：使后续中间件可取端点元数据（管道顺序见 docs §3.4；
// [ApiEncrypt] 判定依赖已解析端点，故 UseRouting 提到 API 加解密之前——相对方案第 9 级的唯一必要偏差）
app.UseRouting();

// API 接口加解密（对应源 CryptoFilter，docs §3.4 第 6 级）：请求体解密先于模型绑定与认证；
// 标注 [ApiEncrypt] 的端点缺密钥头直接 403，响应加密随 [ApiEncrypt(Response=true)] 启用
app.UseApiCrypto();

// 认证 → 授权 → 请求上下文（迁移作用域/上下文清理），顺序见 docs §3.4
// 本地对象存储静态文件（Oss:RootPath 映射到 Oss:PublicBase；S3 场景由存储服务直出 URL，不经此处）
var ossOptions = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<OssOptions>>().Value;
var ossRoot = Path.IsPathRooted(ossOptions.RootPath)
    ? ossOptions.RootPath
    : Path.Combine(app.Environment.ContentRootPath, ossOptions.RootPath);
Directory.CreateDirectory(ossRoot);
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(ossRoot),
    RequestPath = ossOptions.PublicBase
});

app.UseAuthentication();
app.UseAuthorization();
app.UseRuoYiCurrentUserScope();

// 防重复提交（源 @RepeatSubmit）：需在认证之后取登录用户
app.UseMiddleware<RepeatSubmitMiddleware>();

// 操作日志（源 @Log + LogAspect）：需在认证之后，才能取到登录用户/部门上下文
app.UseMiddleware<OperLogMiddleware>();

app.MapControllers();

// 健康检查（Aspire 探活/网关上游检测；不触达数据库）
app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "ruoyi-api" })).AllowAnonymous();

app.Run();
