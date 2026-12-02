using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;

namespace MudAdmin.Persistence.FreeSql.Directories;

/// <summary>
/// 客户端域解析（<see cref="ICurrentClientDomain"/>）：token 的 clientid → 客户端策略 → domain。
/// 与菜单路由域判定同源，禁止改用请求头/Query 的 clientid（可伪造）。
/// 客户端策略读取本身带缓存与分布式锁，这里只做"每请求一次"的本地记忆。
/// </summary>
public sealed class CurrentClientDomainAccessor(ICurrentUser currentUser, IClientPolicyReader clientPolicyReader)
    : ICurrentClientDomain
{
    private bool _resolved;

    private string? _domain;

    public async ValueTask<string?> GetDomainAsync(CancellationToken ct = default)
    {
        if (_resolved)
        {
            return _domain;
        }

        _resolved = true;
        var clientId = currentUser.ClientId;
        if (string.IsNullOrWhiteSpace(clientId))
        {
            return null;
        }

        var policy = await clientPolicyReader.GetAsync(clientId, ct).ConfigureAwait(false);
        _domain = string.IsNullOrWhiteSpace(policy?.Domain) ? null : policy!.Domain.Trim().ToLowerInvariant();
        return _domain;
    }
}
