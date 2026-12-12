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

/// <summary>Oss:RootPath 解析：相对路径按宿主内容根解析并绝对化归一化，消除对进程工作目录的依赖。</summary>
public sealed class OssOptionsResolutionTests
{
    [Fact]
    public void 相对根路径应按宿主内容根解析为绝对路径()
    {
        var contentRoot = Path.Combine(Path.GetTempPath(), "mudadmin-content-" + Guid.NewGuid().ToString("N"));
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Oss:RootPath"] = "../MudAdmin.Api/upload"
            })
            .Build();
        var environment = Substitute.For<IHostEnvironment>();
        environment.ContentRootPath.Returns(contentRoot);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(environment);
        services.AddMudAdminPlatform(configuration);
        // OssOptions / IOssProviderResolver 由 Platform.Storage 装配（已从 AddMudAdminPlatform 迁出）
        services.AddMudAdminStorage(configuration);
        using var provider = services.BuildServiceProvider();

        var rootPath = provider.GetRequiredService<IOptions<OssOptions>>().Value.RootPath;

        Assert.Equal(Path.GetFullPath(Path.Combine(contentRoot, "../MudAdmin.Api/upload")), rootPath);
        Assert.True(Path.IsPathRooted(rootPath));
    }
}
