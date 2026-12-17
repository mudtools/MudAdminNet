using NSubstitute;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.SystemManagement.Config;

/// <summary>字典领域规则测试：格式/长度不变量、局部更新语义、默认值。</summary>
public class SysDictDomainTests
{
    [Fact]
    public void 字典类型格式非法应违例()
    {
        Assert.Throws<DomainException>(() => SysDictType.Create("字典", "SysNormal", null));
        Assert.Throws<DomainException>(() => SysDictType.Create("字典", "1sys", null));
        Assert.Throws<DomainException>(() => SysDictType.Create("字典", "sys normal", null));
    }

    [Fact]
    public void 字典类型格式合法应通过()
    {
        var entity = SysDictType.Create("系统正常", "sys_normal", "备注");
        Assert.Equal("sys_normal", entity.DictType);
    }

    [Fact]
    public void 创建时名称超长应违例()
    {
        var tooLong = new string('名', SysDictType.MaxDictNameLength + 1);
        Assert.Throws<DomainException>(() => SysDictType.Create(tooLong, "sys_normal", null));
    }

    [Fact]
    public void 创建时类型超长应违例()
    {
        var tooLong = new string('t', SysDictType.MaxDictTypeLength + 1);
        Assert.Throws<DomainException>(() => SysDictType.Create("字典", tooLong, null));
    }

    [Fact]
    public void 字典类型局部更新不应覆盖未提交字段()
    {
        var entity = SysDictType.Create("系统正常", "sys_normal", "旧备注");
        entity.UpdateDetails(null, null, "新备注");
        Assert.Equal("新备注", entity.Remark);
        Assert.Equal("系统正常", entity.DictName);
        Assert.Equal("sys_normal", entity.DictType);
    }

    [Fact]
    public void 数据标签超长应违例()
    {
        var tooLong = new string('标', SysDictData.MaxDictLabelLength + 1);
        Assert.Throws<DomainException>(() =>
            SysDictData.Create(1, tooLong, "0", "sys_user_gender", null, null, null, null));
    }

    [Fact]
    public void 数据默认值应为N且支持局部更新()
    {
        var entity = SysDictData.Create(1, "男", "0", "sys_user_gender", null, null, null, null);
        Assert.Equal(SystemConstants.No, entity.IsDefault);

        entity.UpdateDetails(null, null, "1", null, "color-primary", null, SystemConstants.Yes, null);
        Assert.Equal("1", entity.DictValue);
        Assert.Equal("color-primary", entity.CssClass);
        Assert.Equal(SystemConstants.Yes, entity.IsDefault);
        Assert.Equal("男", entity.DictLabel);
    }
}
