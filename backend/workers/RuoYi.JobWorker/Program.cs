using Mediator;
using Microsoft.Extensions.DependencyInjection;
using RuoYi.Application;
using RuoYi.Infrastructure;
using RuoYi.Infrastructure.Scheduling;
using RuoYi.JobWorker;

// 后台任务宿主：与 Api 共用同一套应用层/基础设施装配（Composition Root 对齐）。
// Quartz 调度器/执行器/自研语义（重试/广播/分片/MapReduce）在此装配（docs §5.7）。
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddRuoYiApplication();
builder.Services.AddMediator(options =>
{
    options.ServiceLifetime = ServiceLifetime.Scoped;
    options.GenerateTypesAsInternal = false;
});
builder.Services.AddRuoYiInfrastructure(builder.Configuration);

// 调度：Quartz 宿主（AdoJobStore 按 Scheduling:UseAdoStore 配置切换）+ 执行器注册 + 广播/分片/MapReduce
// 执行器位于 RuoYi.Infrastructure（Jobs 目录），默认扫描；此处也可传入宿主自定义执行器程序集。
builder.Services.AddRuoYiScheduling(builder.Configuration, typeof(Program).Assembly);

builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
