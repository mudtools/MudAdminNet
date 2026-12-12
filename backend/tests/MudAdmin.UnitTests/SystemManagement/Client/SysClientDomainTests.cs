using FreeSql;

using NSubstitute;
using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Application.Monitor;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Directories;
using MudAdmin.Persistence.FreeSql.ReadModels.Monitor;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.SystemManagement.Client;

/// <summary>客户端领域规则测试（规则串归一化，对应源 resolveRuleValue/normalizeAccessPath）。</summary>
public class SysClientDomainTests
{
    [Fact]
    public void 规则串应按分隔符拆分并去重()
    {
        var rules = SysClient.SplitRules("password,social;password\r\nsms");

        Assert.Equal(["password", "social", "sms"], rules);
    }

    [Fact]
    public void 访问路径应补齐前导斜杠且通配归一()
    {
        Assert.Equal("/app/**", SysClient.NormalizeAccessPath("app/**"));
        Assert.Equal("/**", SysClient.NormalizeAccessPath("*"));
        Assert.Equal(SysClient.AccessPathAll, SysClient.NormalizeAccessPath("/**"));
        Assert.Null(SysClient.NormalizeAccessPath("  "));
    }

    [Fact]
    public void 新增客户端应归一化规则串()
    {
        var client = SysClient.Create("app", "app-key", "secret", null, ["password", "social"], "pc",
            "app/**", null, "127.0.0.1", null, 1800, 604800, null);

        Assert.Equal("password,social", client.GrantType);
        Assert.Equal("/app/**", client.AccessPath);
        Assert.Equal("127.0.0.1", client.IpWhitelist);
        Assert.Equal(SystemConstants.Normal, client.Status);
        Assert.False(client.IsDisabled);
    }

    [Fact]
    public void 客户端key与秘钥必填()
    {
        Assert.Throws<DomainException>(() => SysClient.Create("app", "  ", "secret", null, ["password"], null,
            null, null, null, null, null, null, null));
        Assert.Throws<DomainException>(() => SysClient.Create("app", "key", null, null, ["password"], null,
            null, null, null, null, null, null, null));
    }
}
