// Aspire 开发态编排：依赖组件 + 服务宿主一键拉起；生产用 K8s/Compose

var builder = DistributedApplication.CreateBuilder(args);

// 本地依赖模式（--LocalDependencies true）：不拉容器，直接用安装向导的 SQLite 文件与本机 Redis
if (string.Equals(builder.Configuration["LocalDependencies"], "true", StringComparison.OrdinalIgnoreCase))
{
    // 不启用启动配置文件：避免 Aspire 在 5000 端口再建代理，与应用自身 Url 绑定冲突
    builder.AddProject<Projects.MudAdmin_Api>("api", launchProfileName: null)
        .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Local")
        .WithEnvironment("Auth__CaptchaEnabled", "false");

    builder.Build().Run();
    return;
}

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

var api = builder.AddProject<Projects.MudAdmin_Api>("api")
    .WithReference(mysql)
    .WithReference(redis)
    .WithReference(rabbitmq)
    // 就绪探针：DB/Redis 真正可用才算就绪，WaitFor 语义随之升级
    .WithHttpHealthCheck("/health/ready")
    .WaitFor(mysql)
    .WaitFor(redis);

// WorkerTopology=merged 时用合并执行端，否则两个瘦宿主（split，默认）
var mergedTopology = string.Equals(builder.Configuration["WorkerTopology"], "merged",
    StringComparison.OrdinalIgnoreCase);
if (mergedTopology)
{
    // 合并执行端：一个进程跑 JobWorker + AiWorker 两套具名调度器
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

    // AiWorker 无 HTTP 端点故不加就绪探针；等待依赖就绪避免首帧建连失败
    var aiworker = builder.AddProject<Projects.MudAdmin_AIWorker>("aiworker")
        .WithReference(mysql)
        .WithReference(redis)
        .WithReference(rabbitmq)
        .WaitFor(mysql)
        .WaitFor(redis);
}

builder.Build().Run();
