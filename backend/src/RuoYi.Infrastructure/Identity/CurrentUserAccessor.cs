using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Models;

namespace RuoYi.Infrastructure.Identity;

/// <summary>
/// 当前用户访问端口的实现：读取契约层的环境值（<see cref="CurrentUserAmbient"/>）。
/// 本类不再持有静态状态，写入/清理由宿主认证管道调用 <see cref="CurrentUserAmbient"/>，
/// 因此持久化层（审计 AOP）只依赖 Contracts 即可获得当前用户。
/// </summary>
public sealed class CurrentUserAccessor : ICurrentUser
{
    public LoginUser? LoginUser => CurrentUserAmbient.Current;
}
