using System.Text;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.Platform;
using MudAdmin.Platform.Storage;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.SystemManagement.Storage;

/// <summary>OSS 配置用例测试（默认唯一性、key 唯一、领域默认值）。</summary>
public class SysOssConfigCommandHandlerTests
{
    [Fact]
    public void 新增配置应填充默认值()
    {
        var config = SysOssConfig.Create("minio", "ak", "sk", "mudadmin", null, null, "127.0.0.1:9000", null, null,
            null, null, null, null);

        Assert.Equal(string.Empty, config.Prefix);
        Assert.Equal(string.Empty, config.Domain);
        Assert.Equal(SystemConstants.No, config.Status);
        Assert.Equal(SystemConstants.No, config.IsHttps);
        Assert.False(config.IsDefault);
    }

    [Fact]
    public async Task 切换默认配置应先把全部置非默认()
    {
        var config = SysOssConfig.Create("minio", "ak", "sk", "mudadmin", null, null, "127.0.0.1:9000",
            SystemConstants.Yes, null, SystemConstants.No, null, null, null);
        config.OssConfigId = 3;

        var repository = Substitute.For<ISysOssConfigRepository>();
        repository.GetAsync(3L, Arg.Any<CancellationToken>()).Returns(config);
        repository.UpdateAsync(config, Arg.Any<CancellationToken>()).Returns(true);

        var handler = new ChangeSysOssConfigStatusCommandHandler(repository);
        await handler.Handle(new ChangeSysOssConfigStatusCommand(new SysOssConfigBo { OssConfigId = 3 }),
            CancellationToken.None);

        await repository.Received(1).SetAllStatusAsync(SystemConstants.No, Arg.Any<CancellationToken>());
        Assert.True(config.IsDefault);
    }

    [Fact]
    public async Task 新增重复配置key应报错()
    {
        var repository = Substitute.For<ISysOssConfigRepository>();
        repository.ExistsByKeyAsync("minio", null, Arg.Any<CancellationToken>()).Returns(true);

        var handler = new AddSysOssConfigCommandHandler(repository);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysOssConfigCommand(new SysOssConfigBo
            {
                ConfigKey = "minio",
                BucketName = "mudadmin"
            }), CancellationToken.None));

        Assert.Contains("配置key已存在", ex.Message);
    }
}
