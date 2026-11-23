using MudAdmin.Api.Contracts.Models;

namespace MudAdmin.Api.Contracts.Context;

/// <summary>
/// 当前用户的环境值（AsyncLocal）。
/// 为什么放在契约层而不是 Identity：FreeSql 审计 AOP、序列化钩子等**进程级回调**无法按请求注入依赖，
/// 只能读取环境值；把它收口到 Contracts 后，Persistence 不必引用 Identity 即可读取当前用户，
/// 为后续将持久化拆分为独立程序集消除耦合。
/// 业务代码仍应注入 <see cref="ICurrentUser"/>，直接使用本类属于受控例外（仅 AOP/管道边界）。
/// </summary>
public static class CurrentUserAmbient
{
    private static readonly AsyncLocal<LoginUser?> Ambient = new();

    /// <summary>当前登录用户（无请求上下文时为 null）</summary>
    public static LoginUser? Current => Ambient.Value;

    /// <summary>认证成功后写入（由宿主认证管道调用）</summary>
    public static void Set(LoginUser? user) => Ambient.Value = user;

    /// <summary>请求结束清理（防止线程复用导致跨请求串扰）</summary>
    public static void Clear() => Ambient.Value = null;
}
