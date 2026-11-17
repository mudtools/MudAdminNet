using RuoYi.Gateway;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// —— 日志 ——
builder.Host.UseSerilog((context, services, cfg) => cfg
    .ReadFrom.Configuration(context.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File("logs/gateway-.log", rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30));

// —— 绞杀者分流网关（docs §3.1/§7.2）——
// 1) YARP 配置驱动：路由/集群由 Strangler 模块表动态生成，支持热更新
// 2) 前缀规则：按模块（/system/**、/demo/**、/auth/**）分流到 Java 或 .NET 集群
// 3) 回切开关：KillSwitch=true 一键全部回切 Java，无需改代码/重启
builder.Services.AddRuoYiGateway(builder.Configuration);

var app = builder.Build();

app.UseSerilogRequestLogging();
app.UseRuoYiGateway();

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "ruoyi-gateway" }));
app.MapGet("/gateway/strangler", (IStranglerRouter router) => Results.Ok(router.Current.ToReport()));

app.Run();
