// Aspire 开发态编排（docs §7.2）：依赖组件 + 服务宿主一键拉起。
// 生产环境不依赖 AppHost，改用容器编排（K8s/Compose）。

var builder = DistributedApplication.CreateBuilder(args);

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
    // 就绪探针（M4）：DB/Redis 真正可用才算就绪，WaitFor 语义随之升级
    .WithHttpHealthCheck("/health/ready")
    .WaitFor(mysql)
    .WaitFor(redis);

var worker = builder.AddProject<Projects.MudAdmin_JobWorker>("worker")
    .WithReference(mysql)
    .WithReference(redis)
    .WithReference(rabbitmq)
    .WaitFor(mysql)
    .WaitFor(redis);

builder.Build().Run();
