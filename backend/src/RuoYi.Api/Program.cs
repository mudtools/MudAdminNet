using Mediator;
using RuoYi.Api.Filters;
using RuoYi.Application;
using RuoYi.Infrastructure;
using RuoYi.Infrastructure.Identity;
using RuoYi.Infrastructure.Serialization;
using Scalar.AspNetCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// —— 日志：Serilog（源端 logback；结构化 + 文件滚动）——
builder.Host.UseSerilog((context, services, cfg) => cfg
    .ReadFrom.Configuration(context.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File("logs/api-.log", rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30));

// —— MVC + 统一响应/异常过滤器（源 GlobalExceptionHandler / GlobalResponseBodyAdvice）——
builder.Services.AddControllers(options =>
{
    options.Filters.Add<ResultWrapperFilter>();
    options.Filters.Add<GlobalExceptionFilter>();
    options.Filters.Add<PermissionAuthorizationFilter>();
});

builder.Services.AddOpenApi();

// —— 应用层：FluentValidation + 事务管道 ——
builder.Services.AddRuoYiApplication();

// —— CQRS：Mediator（SourceGenerator 已装在 RuoYi.Api，Handler 只在编译期生成）——
builder.Services.AddMediator(options =>
{
    // Scoped：与 FreeSql/仓储/用户上下文生命周期一致（docs §3.2 Scoped 生命周期验证点）
    options.ServiceLifetime = ServiceLifetime.Scoped;
    options.GenerateTypesAsInternal = false;
});

// —— 基础设施：FreeSql / Redis / Identity+BCrypt / JWT 会话 / 数据权限 / 仓储 / 翻译 / 加密 ——
builder.Services.AddRuoYiInfrastructure(builder.Configuration);

// —— JSON 管线：大数转字符串 / 日期格式 / 脱敏 / 翻译 ——
builder.Services.AddRuoYiJson();

// —— 二级缓存（HybridCache L1 内存 + L2 Redis）——
builder.Services.AddHybridCache();
builder.Services.AddStackExchangeRedisCache(_ => { });

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.UseSerilogRequestLogging();

// 认证 → 授权 → CurrentUserScope（翻译作用域/上下文清理），顺序见 docs §3.4
app.UseRuoYiInfrastructure();

app.MapControllers();

// 健康检查（Aspire 探活/网关上游检测；不触达数据库）
app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "ruoyi-api" })).AllowAnonymous();

app.Run();
