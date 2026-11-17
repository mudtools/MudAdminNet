using Mediator;
using Microsoft.Extensions.DependencyInjection;
using RuoYi.Application;
using RuoYi.Infrastructure;
using RuoYi.JobWorker;

// 后台任务宿主：与 Api 共用同一套应用层/基础设施装配（Composition Root 对齐）。
// Quartz 的 AdoJobStore/调度器接线随任务模块迁移加入，此处先保证 DI/Handler/仓储可用。
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddRuoYiApplication();
builder.Services.AddMediator(options =>
{
    options.ServiceLifetime = ServiceLifetime.Scoped;
    options.GenerateTypesAsInternal = false;
});
builder.Services.AddRuoYiInfrastructure(builder.Configuration);

builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
