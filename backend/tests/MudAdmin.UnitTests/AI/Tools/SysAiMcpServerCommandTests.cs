using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.UnitTests.AI.Tools;

public sealed class SysAiMcpServerCommandTests
{
    private static SysAiMcpServerBo Body(Dictionary<string, string>? headers = null) => new()
    {
        Name = "mcp-docs",
        Endpoint = "https://example.com/mcp",
        Headers = headers,
    };

    [Theory]
    [InlineData(false, "0123456789abcdef")]
    [InlineData(true, null)]
    [InlineData(true, "too-short")]
    public void 新增请求头时加密未就绪必须拒绝(bool enabled, string? password)
    {
        var repository = Substitute.For<ISysAiMcpServerRepository>();
        var handler = new AddSysAiMcpServerCommandHandler(repository,
            Options.Create(new EncryptionOptions { Enabled = enabled, Password = password }));

        var exception = Assert.Throws<ServiceException>(() => handler.Handle(
            new AddSysAiMcpServerCommand(Body(new Dictionary<string, string>
            {
                ["Authorization"] = "Bearer mcp-secret"
            })), default).AsTask().GetAwaiter().GetResult());

        Assert.Contains("Encryption:Enabled", exception.Message);
        Assert.DoesNotContain("mcp-secret", exception.Message);
        repository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Fact]
    public void 修改请求头时加密未就绪必须拒绝且不得读取服务()
    {
        var repository = Substitute.For<ISysAiMcpServerRepository>();
        var handler = new UpdateSysAiMcpServerCommandHandler(repository,
            Options.Create(new EncryptionOptions()));
        var body = Body(new Dictionary<string, string> { ["Authorization"] = "Bearer mcp-secret" });
        body.Id = 1;

        Assert.Throws<ServiceException>(() => handler.Handle(
            new UpdateSysAiMcpServerCommand(body), default).AsTask().GetAwaiter().GetResult());

        repository.DidNotReceiveWithAnyArgs().GetAsync(default, default);
    }

    [Fact]
    public async Task 无请求头时不应要求开启全局加密()
    {
        var repository = Substitute.For<ISysAiMcpServerRepository>();
        repository.ExistsByNameAsync("mcp-docs", null, default).Returns(false);
        var handler = new AddSysAiMcpServerCommandHandler(repository,
            Options.Create(new EncryptionOptions()));

        var id = await handler.Handle(new AddSysAiMcpServerCommand(Body()), default);

        Assert.NotNull(id);
        await repository.Received(1).AddAsync(Arg.Is<SysAiMcpServer>(entity => entity.HeadersJson == null), default);
    }
}
