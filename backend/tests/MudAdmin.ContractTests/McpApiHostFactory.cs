using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.ContractTests;

/// <summary>MCP 契约测试宿主：仅把 Redis 会话读取替换为测试替身，仍走真实 JWT 验签与授权管道。</summary>
public sealed class McpApiHostFactory : ApiHostFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Jwt:IssuerSigningKey", McpTestToken.SigningKey);
        // 测试令牌自签 iss/aud=mudadmin，必须覆盖 appsettings 的品牌域，否则 audience 校验失败
        builder.UseSetting("Jwt:Issuer", McpTestToken.Issuer);
        builder.UseSetting("Jwt:Audience", McpTestToken.Audience);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ITokenService>();
            services.AddSingleton<ITokenService, TestTokenService>();
            services.RemoveAll<IClientPolicyReader>();
            services.AddSingleton<IClientPolicyReader, TestClientPolicyReader>();
        });
    }

    public static HttpClient CreateClient(WebApplicationFactory<Program> factory, long userId)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", McpTestToken.Issue(userId));
        client.DefaultRequestHeaders.Add(TokenConstants.ClientId, McpTestToken.ClientId);
        return client;
    }
}

internal static class McpTestToken
{
    public const string SigningKey = "mcp-contract-test-signing-key-not-for-production-0123456789";
    internal const string Issuer = "mudadmin";
    internal const string Audience = "mudadmin";
    internal const string ClientId = "mud-admin-2026";

    public static string Issue(long userId)
    {
        var claims = new[]
        {
            new Claim(TokenConstants.UserIdClaim, userId.ToString(CultureInfo.InvariantCulture)),
            new Claim(TokenConstants.ClientIdClaim, ClientId),
        };
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)), SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(Issuer, Audience, claims, expires: DateTime.UtcNow.AddMinutes(10),
            signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}

internal sealed class TestClientPolicyReader : IClientPolicyReader
{
    public Task<ClientPolicy?> GetAsync(string clientId, CancellationToken ct = default)
        => Task.FromResult<ClientPolicy?>(clientId == McpTestToken.ClientId
            ? new ClientPolicy(clientId, true, ["/**"], [])
            : null);
}

internal sealed class TestTokenService : ITokenService
{
    public Task<string> CreateAccessTokenAsync(LoginUser user, string clientId, long expiresSeconds,
        CancellationToken ct = default)
        => Task.FromResult(McpTestToken.Issue(user.UserId ?? throw new InvalidOperationException("缺少用户标识")));

    public string CreateRefreshToken() => Guid.NewGuid().ToString("N");

    public Task SaveSessionAsync(string token, LoginUser user, TimeSpan expiry, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task StoreRefreshTokenAsync(string refreshToken, RefreshTokenInfo info, TimeSpan expiry,
        CancellationToken ct = default) => Task.CompletedTask;

    public Task<RefreshTokenInfo?> RedeemRefreshTokenAsync(string refreshToken, CancellationToken ct = default)
        => Task.FromResult<RefreshTokenInfo?>(null);

    public Task RevokeRefreshTokenAsync(string refreshToken, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task<LoginUser?> LoadSessionAsync(string token, CancellationToken ct = default)
    {
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
        var userId = long.Parse(jwt.Claims.First(claim => claim.Type == TokenConstants.UserIdClaim).Value,
            CultureInfo.InvariantCulture);
        var clientId = jwt.Claims.First(claim => claim.Type == TokenConstants.ClientIdClaim).Value;
        return Task.FromResult<LoginUser?>(new LoginUser
        {
            UserId = userId,
            UserType = "sys_user",
            Token = token,
            ClientId = clientId,
            ClientKey = clientId,
        });
    }

    public Task<IReadOnlyList<string>> RevokeByDeviceAsync(long userId, string deviceId,
        TimeSpan revokedMarkerTtl, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);

    public Task<bool> IsDeviceRevokedAsync(long userId, string? deviceId, CancellationToken ct = default)
        => Task.FromResult(false);

    public Task ClearDeviceRevocationAsync(long userId, string deviceId, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task RemoveSessionAsync(string token, CancellationToken ct = default) => Task.CompletedTask;

    public Task RevokeAsync(string accessToken, CancellationToken ct = default) => Task.CompletedTask;

    public string SessionKey(string token) => token;
}
