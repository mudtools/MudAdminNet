using MudAdmin.Api.Contracts.Push;

namespace MudAdmin.Infrastructure.Push;

/// <summary>
/// 推送会话端口的空实现（兜底注册，对应源未启用 Message 时的静默语义）：
/// 供未挂载 SSE 的宿主（JobWorker、模块/测试自包含组合）在 DI 验证阶段可解析；
/// 所有方法静默成功，不做任何投递。宿主（Api）组合根以 <c>Replace</c> 覆写为
/// <see cref="MudAdmin.Api.Push.SseSessionManager"/>，故业务侧实际拿到的始终是真实会话管理器。
/// </summary>
public sealed class NullPushSessionManager : IPushSessionManager
{
    public Task SendMessageAsync(long userId, PushPayload payload, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task SendMessageAsync(PushPayload payload, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task PublishMessageAsync(PushDto dto, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task PublishAllAsync(PushPayload payload, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task CloseByTokenAsync(long userId, string token, CancellationToken ct = default)
        => Task.CompletedTask;
}