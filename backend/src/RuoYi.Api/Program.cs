using Mediator;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RuoYi.Api.Authentication;
using RuoYi.Api.Filters;
using RuoYi.Api.Middleware;
using RuoYi.Api.Serialization;
using RuoYi.Application;
using RuoYi.Infrastructure;
using Scalar.AspNetCore;
using Serilog;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

// —— 日志：Serilog（源端 logback；结构化 + 文件滚动）——
builder.Host.UseSerilog((context, services, cfg) => cfg
    .ReadFrom.Configuration(context.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File("logs/api-.log", rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30));

// —— MVC + 异常/权限/翻译过滤器（源 GlobalExceptionHandler / @SaCheckPermission / @Translation）——
builder.Services.AddControllers(options =>
{
    options.Filters.Add<GlobalExceptionFilter>();
    options.Filters.Add<PermissionAuthorizationFilter>();
    options.Filters.Add<RuoYi.Api.Serialization.TranslationResultFilter>();
});

builder.Services.AddOpenApi();

// —— 应用层：FluentValidation + 事务管道（仅 Command 生效）——
builder.Services.AddRuoYiApplication();

// —— CQRS：Mediator（SourceGenerator 已装在 RuoYi.Api，扫描引用程序集中的 Handler，
//    包括 Infrastructure.ReadModels 的读侧实现）——
builder.Services.AddMediator(options =>
{
    // Scoped：与 FreeSql/仓储/用户上下文生命周期一致（docs §3.2 Scoped 生命周期验证点）
    options.ServiceLifetime = ServiceLifetime.Scoped;
    options.GenerateTypesAsInternal = false;
});

// —— 基础设施：FreeSql / Redis 端口 / Identity+BCrypt / Token 服务 / 数据权限 / 仓储 / 翻译 / 加密 ——
builder.Services.AddRuoYiInfrastructure(builder.Configuration);

// —— 表示层：认证管道（JwtBearer 事件）+ JSON 管线（大数/日期/脱敏）+ 异步翻译过滤 + 客户端信息端口 ——
builder.Services.AddRuoYiAuthentication(builder.Configuration);
builder.Services.AddRuoYiJson();
builder.Services.AddHttpContextAccessor();
builder.Services.Replace(ServiceDescriptor.Singleton<RuoYi.Api.Contracts.Context.IClientInfo,
    RuoYi.Api.Context.HttpClientInfoAccessor>());

// —— 二级缓存（HybridCache L1 内存 + L2 Redis）：复用基础设施的单一 Redis 连接 ——
builder.Services.AddHybridCache();
builder.Services.AddStackExchangeRedisCache(_ => { });
builder.Services.AddOptions<RedisCacheOptions>()
    .Configure<IConnectionMultiplexer>((options, multiplexer) =>
        options.ConnectionMultiplexerFactory = () => Task.FromResult(multiplexer));

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.UseSerilogRequestLogging();

// 认证 → 授权 → 请求上下文（迁移作用域/上下文清理），顺序见 docs §3.4
app.UseAuthentication();
app.UseAuthorization();
app.UseRuoYiCurrentUserScope();

app.MapControllers();

// 健康检查（Aspire 探活/网关上游检测；不触达数据库）
app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "ruoyi-api" })).AllowAnonymous();

app.Run();
