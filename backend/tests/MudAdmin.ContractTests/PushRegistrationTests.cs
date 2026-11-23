using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using MudAdmin.Api.Contracts.Push;
using MudAdmin.Api.Push;
using MudAdmin.Infrastructure.Push;

namespace MudAdmin.ContractTests;

/// <summary>
/// 推送开关（D4）契约：<c>Message:Enabled=false</c> 必须真实生效 —— 不注册 SSE 后台服务、
/// <see cref="IPushSessionManager"/> 回落为空实现（业务侧发消息仍安全，只是不投递）。
/// </summary>
public sealed class PushRegistrationTests(ApiHostFactory factory) : IClassFixture<ApiHostFactory>
{
    [Fact]
    public void 关闭推送时会话端口应回落空实现()
    {
        var push = factory.Services.GetRequiredService<IPushSessionManager>();

        Assert.IsType<NullPushSessionManager>(push);
    }

    [Fact]
    public void 关闭推送时不得注册SSE后台服务()
    {
        var hosted = factory.Services.GetServices<IHostedService>();

        Assert.DoesNotContain(hosted, service => service is SseSessionManager);
    }

    [Fact]
    public void 关闭推送时会话管理器仍可解析且标记为未启用()
    {
        var manager = factory.Services.GetRequiredService<SseSessionManager>();

        Assert.False(manager.Enabled);
    }
}
