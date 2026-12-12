// Aspire 开发态编排（docs/需求说明-01-系统基础设施.md）：依赖组件 + 服务宿主一键拉起。
// 生产环境不依赖 AppHost，改用容器编排（K8s/Compose）。

var builder = DistributedApplication.CreateBuilder(args);

// 本地依赖模式（--LocalDependencies true）：不拉起容器，直接启动 Api。
// 数据库用安装向导创建的 SQLite 文件，缓存连接本机 Redis；安装完成后热加载生效。
if (string.Equals(builder.Configuration["LocalDependencies"], "true", StringComparison.OrdinalIgnoreCase))
{
    // 不启用启动配置文件（避免 Aspire 在 5000 端口再建代理，与应用自身 Url 绑定冲突），
    // 仅由应用 appsettings 固定监听 http://localhost:5000。
    builder.AddProject<Projects.MudAdmin_Api>("api", launchProfileName: null)
        .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Local")
        .WithEnvironment("Auth__CaptchaEnabled", "false");

    builder.Build().Run();
    return;
}

// —— 依赖组件 ——
var mysql = builder.AddMySql("mysql")
    .WithImageTag("8.4")
    .WithDataVolume("mudadmin-mysql-data")
    .AddDatabase("mudadmin");

var redis = builder.AddRedis("redis")
    .WithImageTag("7.4")
    .WithDataVolume("mudadmin-redis-data");

var rabbitmq = builder.AddRabbitMQ("rabbitmq")
    .WithImageTag("4.1")
    .WithManagementPlugin()
    .WithDataVolume("mudadmin-rabbitmq-data");

// —— 服务宿主 ——
var api = builder.AddProject<Projects.MudAdmin_Api>("api")
    .WithReference(mysql)
    .WithReference(redis)
    .WithReference(rabbitmq)
    // 就绪探针：DB/Redis 真正可用才算就绪，WaitFor 语义随之升级
    .WithHttpHealthCheck("/health/ready")
    .WaitFor(mysql)
    .WaitFor(redis);

// —— 执行端拓扑：split（默认，两个瘦宿主）或 merged（合并执行端，一个进程跑两套调度器）——
// 由配置 WorkerTopology 选择；merged 形态共享同一 DB/Redis/RabbitMQ，调度语义与 split 完全等价
// （docs/需求说明-01-系统基础设施.md §9.5.3）。
var mergedTopology = string.Equals(builder.Configuration["WorkerTopology"], "merged",
    StringComparison.OrdinalIgnoreCase);
if (mergedTopology)
{
    // 合并执行端：一个进程内跑 JobWorker + AiWorker 两套具名调度器（QRTZ_ / QRTZ_AI_）
    builder.AddProject<Projects.MudAdmin_Worker>("worker")
        .WithReference(mysql)
        .WithReference(redis)
        .WithReference(rabbitmq)
        .WaitFor(mysql)
        .WaitFor(redis);
}
else
{
    var worker = builder.AddProject<Projects.MudAdmin_JobWorker>("worker")
        .WithReference(mysql)
        .WithReference(redis)
        .WithReference(rabbitmq)
        .WaitFor(mysql)
        .WaitFor(redis);

    // AiWorker：独立执行端（mudadmin-ai / QRTZ_AI_），无 HTTP 端点故不加就绪探针；
    // 与 Api 镜像共用同一 DB/Redis/RabbitMQ，依赖就绪后再启动避免首帧建连失败
    var aiworker = builder.AddProject<Projects.MudAdmin_AiWorker>("aiworker")
        .WithReference(mysql)
        .WithReference(redis)
        .WithReference(rabbitmq)
        .WaitFor(mysql)
        .WaitFor(redis);
}

builder.Build().Run();
