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

/// <summary>客户端用例测试（key 唯一、状态切换）。</summary>
public class SysClientCommandHandlerTests
{
    [Fact]
    public async Task 新增重复客户端key应报错()
    {
        var repository = Substitute.For<ISysClientRepository>();
        repository.ExistsByClientKeyAsync("app", null, Arg.Any<CancellationToken>()).Returns(true);
        var handler = new AddSysClientCommandHandler(repository);

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysClientCommand(new SysClientBo
            {
                ClientKey = "app",
                ClientSecret = "secret",
                GrantTypeList = ["password"]
            }), CancellationToken.None));

        Assert.Equal("新增客户端'app'失败，客户端key已存在", ex.Message);
        await repository.DidNotReceive().AddAsync(Arg.Any<SysClient>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 修改客户端状态应落库()
    {
        var client = SysClient.Create("app", "app-key", "secret", null, ["password"], null, null, null, null, null,
            null, null, null);
        client.Id = 3;
        client.ClearDomainEvents();
        var repository = Substitute.For<ISysClientRepository>();
        repository.GetAsync(3L, Arg.Any<CancellationToken>()).Returns(client);
        repository.UpdateAsync(client, Arg.Any<CancellationToken>()).Returns(true);

        var handler = new ChangeSysClientStatusCommandHandler(repository);
        await handler.Handle(new ChangeSysClientStatusCommand(new SysClientBo
        {
            Id = 3,
            Status = SystemConstants.Disable
        }), CancellationToken.None);

        Assert.True(client.IsDisabled);
        await repository.Received(1).UpdateAsync(client, Arg.Any<CancellationToken>());
        Assert.Equal(["app"], Assert.IsType<SysClientPolicyChangedEvent>(Assert.Single(client.DomainEvents)).ClientIds);
    }

    [Fact]
    public async Task 新增客户端成功后应失效对应策略缓存()
    {
        var repository = Substitute.For<ISysClientRepository>();
        var handler = new AddSysClientCommandHandler(repository);

        await handler.Handle(new AddSysClientCommand(new SysClientBo
        {
            ClientId = "app",
            ClientKey = "app-key",
            ClientSecret = "secret",
            GrantTypeList = ["password"]
        }), CancellationToken.None);

        var created = Assert.IsType<SysClient>(repository.ReceivedCalls()
            .Single(call => call.GetMethodInfo().Name == nameof(ISysClientRepository.AddAsync))
            .GetArguments()[0]);
        Assert.Equal(["app"], Assert.IsType<SysClientPolicyChangedEvent>(Assert.Single(created.DomainEvents)).ClientIds);
    }

    [Fact]
    public async Task 修改客户端id后应同时失效新旧策略缓存()
    {
        var client = SysClient.Create("old-app", "app-key", "secret", null, ["password"], null, null, null, null,
            null, null, null, null);
        client.Id = 3;
        client.ClearDomainEvents();
        var repository = Substitute.For<ISysClientRepository>();
        repository.GetAsync(3L, Arg.Any<CancellationToken>()).Returns(client);
        repository.UpdateAsync(client, Arg.Any<CancellationToken>()).Returns(true);
        var handler = new UpdateSysClientCommandHandler(repository);

        await handler.Handle(new UpdateSysClientCommand(new SysClientBo
        {
            Id = 3,
            ClientId = "new-app"
        }), CancellationToken.None);

        Assert.Equal(["old-app", "new-app"],
            Assert.IsType<SysClientPolicyChangedEvent>(Assert.Single(client.DomainEvents)).ClientIds);
    }

    [Fact]
    public async Task 删除客户端后应失效全部已删除客户端缓存()
    {
        var first = SysClient.Create("app-a", "key-a", "secret", null, ["password"], null, null, null, null,
            null, null, null, null);
        first.Id = 1;
        var second = SysClient.Create("app-b", "key-b", "secret", null, ["password"], null, null, null, null,
            null, null, null, null);
        second.Id = 2;
        var repository = Substitute.For<ISysClientRepository>();
        repository.GetAsync(1L, Arg.Any<CancellationToken>()).Returns(first);
        repository.GetAsync(2L, Arg.Any<CancellationToken>()).Returns(second);
        repository.DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>()).Returns(2);
        var handler = new DeleteSysClientCommandHandler(repository);

        await handler.Handle(new DeleteSysClientCommand([1, 2]), CancellationToken.None);

        await repository.Received(1).DeleteAsync(Arg.Is<IReadOnlyCollection<long>>(ids =>
            ids.Count == 2 && ids.Contains(1L) && ids.Contains(2L)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 策略缓存失效应删除sys_client对应键()
    {
        var cache = Substitute.For<ICacheStore>();
        var distributedLock = Substitute.For<IDistributedLock>();
        distributedLock.LockTakeAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<TimeSpan>(),
            Arg.Any<CancellationToken>()).Returns(true);
        var reader = new ClientPolicyReader(Substitute.For<IFreeSql>(), cache, distributedLock);

        await reader.InvalidateAsync("app");

        await cache.Received(1).RemoveAsync(CacheConstants.SysClientKey + "app", Arg.Any<CancellationToken>());
    }
}
