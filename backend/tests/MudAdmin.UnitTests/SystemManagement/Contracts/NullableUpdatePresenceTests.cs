using System.Text.Json;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Domain.System;

namespace MudAdmin.UnitTests.SystemManagement.Contracts;

public sealed class NullableUpdatePresenceTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public void 菜单JSON省略与显式Null可区分()
    {
        var omitted = JsonSerializer.Deserialize<SysMenuBo>("""{"menuId":2}""", WebJson);
        var explicitNull = JsonSerializer.Deserialize<SysMenuBo>("""{"menuId":2,"businessAppId":null}""", WebJson);

        Assert.NotNull(omitted);
        Assert.NotNull(explicitNull);
        Assert.False(omitted.HasBusinessAppId);
        Assert.True(explicitNull.HasBusinessAppId);
        Assert.Null(explicitNull.BusinessAppId);
    }

    [Fact]
    public void 客户端JSON省略与显式Null可区分()
    {
        var omitted = JsonSerializer.Deserialize<SysClientBo>("""{"id":2}""", WebJson);
        var explicitNull = JsonSerializer.Deserialize<SysClientBo>("""{"id":2,"minClientVersion":null}""", WebJson);

        Assert.NotNull(omitted);
        Assert.NotNull(explicitNull);
        Assert.False(omitted.HasMinClientVersion);
        Assert.True(explicitNull.HasMinClientVersion);
        Assert.Null(explicitNull.MinClientVersion);
    }

    [Fact]
    public void 客户端局部更新保留最低版本且显式Null可清除()
    {
        var client = SysClient.Create("client", "key", "secret", "password", null, "pc", null,
            null, null, null, 1800, 604800, "0", "biz", "1.2.3");

        client.UpdateDetails(null, null, null, null, null, null, null, null, null, null,
            null, null, null);
        Assert.Equal("1.2.3", client.MinClientVersion);

        client.UpdateDetails(null, null, null, null, null, null, null, null, null, null,
            null, null, null, minClientVersion: null, minClientVersionSpecified: true);
        Assert.Null(client.MinClientVersion);
    }
}
