using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using MudAdmin.Api.Automation;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Application.System;

namespace MudAdmin.ContractTests;

/// <summary>
/// 自动运行宿主装配契约（docs/PRD/AI智能体自动任务运行时方案.md）：
/// Api 宿主必须注册常驻运行时与执行引擎，且结果投递端口走带原生推送旁路的站内消息实现；
/// 缺注册会让「触发落行、无人消费」静默发生——任务一直 Pending 或残留 Running。
/// </summary>
public sealed class AiAgentRunRuntimeRegistrationTests : IClassFixture<AiAgentRunApiHostFactory>
{
    private readonly AiAgentRunApiHostFactory _factory;

    public AiAgentRunRuntimeRegistrationTests(AiAgentRunApiHostFactory factory) => _factory = factory;

    [Fact]
    public void Api宿主应注册自动运行运行时与执行引擎()
    {
        Assert.Contains(_factory.Services.GetServices<IHostedService>(), service => service is AiAgentRuntime);

        using var scope = _factory.Services.CreateScope();
        var provider = scope.ServiceProvider;
        Assert.NotNull(provider.GetRequiredService<AiAgentRunEngine>());
        Assert.IsType<NativePushMessageService>(provider.GetRequiredService<IMessageService>());
    }
}

/// <summary>契约宿主的 SQLite 变体：装配断言需要解析到依赖仓储的实例，不能停留在未安装态。</summary>
public sealed class AiAgentRunApiHostFactory : ApiHostFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("FreeSql:Provider", "sqlite");
        builder.UseSetting("FreeSql:ConnectionString",
            $"Data Source={Path.Combine(Path.GetTempPath(), $"mudadmin_ai_run_reg_{Guid.NewGuid():N}.db")}");
        builder.UseSetting("Encryption:Enabled", "false");
    }
}
