using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Api.Push;

/// <summary>
/// 登录欢迎消息投递（对应源 <c>AuthController.login</c> 成功后的 <c>SseMessageUtils.publishMessage</c>）：
/// 登录时由 <see cref="Infrastructure.Identity.LoginTokenIssuer"/> 写入一次性票据，本条链路在 SSE 建连时
/// <c>GETDEL</c> 原子消费 —— 取代源端"延迟 5 秒猜前端何时连上"的竞态补丁。
/// <para>
/// 语义与源端逐条对齐：跨节点（经 <c>global:message</c> 主题广播）、不落库（不进消息盒子）、
/// 同一轮登录只推一次（票据一次性）、只投递给登录者本人。推送是旁路能力：任何异常只记 Warning，
/// 绝不影响登录结果，也不打断已建立的 SSE 长连接。
/// </para>
/// </summary>
public sealed partial class LoginWelcomeNotifier(
    ICacheStore cache,
    IPushSessionManager push,
    IOptions<DisplayOptions> display,
    TimeProvider timeProvider,
    ILogger<LoginWelcomeNotifier> logger)
{
    /// <summary>品牌名（与登录页/页面标题一致；改字只改这里）</summary>
    private const string BrandName = "MudAdmin 后台管理系统";

    /// <summary>
    /// 尝试投递欢迎消息：票据未命中（刷新/重连/二次建连/票据过期）即静默返回。
    /// </summary>
    /// <param name="userId">当前连接所属用户</param>
    /// <param name="ct">请求中止令牌</param>
    public async Task TryDeliverAsync(long userId, CancellationToken ct = default)
    {
        try
        {
            // 一次性消费：命中即删除（GETDEL），并发/多标签只会有一轮推送
            if (await cache.TakeAsync<string>(CacheConstants.WelcomeTicketKey + userId, ct) is null)
            {
                return;
            }

            // 问候时段按展示时区换算（Display:TimeZone 全仓唯一时区事实源，非法标识回退 UTC）
            var local = TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), display.Value.Resolve());
            var payload = PushPayload.Of(PushType.Message, PushSource.Backend,
                $"{GreetingUtils.DayPeriod(local)}好，欢迎登录 {BrandName}");

            // 跨节点 + 不落库（与源端 publishMessage 等价；主题未就绪时端口内部降级本节点投递）
            await push.PublishMessageAsync(PushDto.Of([userId], payload), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogWarning1(logger, ex, userId);
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "登录欢迎消息投递失败（不影响登录与推送连接）：userId={UserId}")]
        public static partial void LogWarning1(ILogger logger, Exception exception, long userId);
    }
}
