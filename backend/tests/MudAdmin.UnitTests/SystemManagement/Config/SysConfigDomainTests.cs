using FluentValidation;

using NSubstitute;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.Behaviors;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.SystemManagement.Config;

/// <summary>参数配置领域规则测试：不变量、局部更新语义、内置判定。</summary>
public class SysConfigDomainTests
{
    [Fact]
    public void 创建时键名超长应违例()
    {
        var tooLong = new string('k', SysConfig.MaxConfigKeyLength + 1);

        Assert.Throws<DomainException>(() => SysConfig.Create("n", tooLong, "v", null, null));
    }

    [Fact]
    public void 更新时键值超长应违例()
    {
        var entity = SysConfig.Create("n", "k", "v", null, null);
        var tooLong = new string('v', SysConfig.MaxConfigValueLength + 1);

        Assert.Throws<DomainException>(() => entity.UpdateDetails("n", "k", tooLong, null, null));
    }

    [Fact]
    public void 创建默认非内置且可局部更新()
    {
        var entity = SysConfig.Create("参数", "k", "1", null, "备注");

        Assert.False(entity.IsBuiltIn);
        Assert.Equal(SystemConstants.No, entity.ConfigType);

        // 局部更新：null 字段不生效（对应源 MP NOT_NULL 策略）
        entity.UpdateDetails(null, null, "2", null, null);

        Assert.Equal("2", entity.ConfigValue);
        Assert.Equal("参数", entity.ConfigName);
        Assert.Equal("k", entity.ConfigKey);
        Assert.Equal("备注", entity.Remark);
    }

    [Fact]
    public void 内置判定仅当配置类型为Y()
    {
        Assert.True(SysConfig.Create("n", "k", "v", SystemConstants.Yes, null).IsBuiltIn);
        Assert.False(SysConfig.Create("n", "k", "v", SystemConstants.No, null).IsBuiltIn);
        Assert.False(SysConfig.Create("n", "k", "v", "0", null).IsBuiltIn);
    }
}
