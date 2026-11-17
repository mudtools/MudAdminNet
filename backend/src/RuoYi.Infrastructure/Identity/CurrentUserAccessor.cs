using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Models;

namespace RuoYi.Infrastructure.Identity;

/// <summary>
/// 当前用户上下文的 AsyncLocal 实现（对应源端请求级 ThreadLocal 填充）。
/// 消费方一律注入 <see cref="ICurrentUser"/>，不直接触摸静态成员；
/// 仅认证管道（Api 的 JwtBearer 事件/中间件）与 FreeSql 审计 AOP 需要静态读写入口
/// （AOP 是进程级回调，无法按请求注入，属受控例外）。
/// </summary>
public sealed class CurrentUserAccessor : ICurrentUser
{
    private static readonly AsyncLocal<LoginUser?> Current = new();

    public LoginUser? LoginUser => Current.Value;

    /// <summary>认证成功/会话刷新后写入（由宿主认证管道调用）</summary>
    public static void Set(LoginUser? user) => Current.Value = user;

    /// <summary>请求结束清理（防跨请求串扰）</summary>
    public static void Clear() => Current.Value = null;

    /// <summary>供无法注入的进程级钩子（审计 AOP）读取</summary>
    public static LoginUser? AmbientUser => Current.Value;
}
