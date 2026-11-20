// Aspire 开发态编排（docs §7.2）：依赖组件 + 服务宿主 + 绞杀者网关一键拉起。
// 生产环境不依赖 AppHost，改用容器编排（K8s/Compose）。

var builder = DistributedApplication.CreateBuilder(args);

// —— 依赖组件 ——
var mysql = builder.AddMySql("mysql")
    .WithImageTag("8.4")
    .WithDataVolume("ruoyi-mysql-data")
    .AddDatabase("ruoyi");

var redis = builder.AddRedis("redis")
    .WithImageTag("7.4")
    .WithDataVolume("ruoyi-redis-data");

var rabbitmq = builder.AddRabbitMQ("rabbitmq")
    .WithImageTag("4.1")
    .WithManagementPlugin()
    .WithDataVolume("ruoyi-rabbitmq-data");

// —— 服务宿主 ——
var api = builder.AddProject<Projects.RuoYi_Api>("api")
    .WithReference(mysql)
    .WithReference(redis)
    .WithReference(rabbitmq)
    // 就绪探针（M4）：DB/Redis 真正可用才算就绪，WaitFor 语义随之升级
    .WithHttpHealthCheck("/health/ready")
    .WaitFor(mysql)
    .WaitFor(redis);

var worker = builder.AddProject<Projects.RuoYi_JobWorker>("worker")
    .WithReference(mysql)
    .WithReference(redis)
    .WithReference(rabbitmq)
    .WaitFor(mysql)
    .WaitFor(redis);

// —— 绞杀者网关：.NET 集群指向 api，Java 集群由环境变量注入（存量源端）——
var gateway = builder.AddProject<Projects.RuoYi_Gateway>("gateway")
    .WithReference(api)
    .WithEnvironment("Strangler__DotNetCluster", api.GetEndpoint("http"))
    .WithEnvironment("Strangler__JavaCluster", builder.Configuration["Strangler:JavaCluster"] ?? "http://127.0.0.1:8080/")
    .WithHttpHealthCheck("/health")
    .WaitFor(api);

builder.Build().Run();
