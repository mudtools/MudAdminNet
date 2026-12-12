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

/// <summary>
/// 校验管道测试：ValidationBehavior 只对挂载了 Validator 的 Command 生效，
/// 失败抛 ServiceException（首条错误消息，与源 R.fail 语义一致）。
/// </summary>
public class SysConfigValidationBehaviorTests
{
    [Fact]
    public async Task 校验失败应抛业务异常且不进入Handler()
    {
        var validators = new IValidator<AddSysConfigCommand>[] { new AddSysConfigCommandValidator() };
        var behavior = new ValidationBehavior<AddSysConfigCommand, object?>(validators);

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await behavior.Handle(new AddSysConfigCommand(new SysConfigBo()), (_, _) => ValueTask.FromResult<object?>(null),
                CancellationToken.None));

        Assert.Equal("参数名称不能为空", ex.Message);
    }

    [Fact]
    public async Task 无匹配校验器应直通()
    {
        var behavior = new ValidationBehavior<GetSysConfigQueryHandlerStub, object?>([]);

        var result = await behavior.Handle(new GetSysConfigQueryHandlerStub(), (_, _) => ValueTask.FromResult<object?>("ok"),
            CancellationToken.None);

        Assert.Equal("ok", result);
    }

    /// <summary>仅用于验证管道直通语义的占位消息</summary>
    private sealed record GetSysConfigQueryHandlerStub : Mediator.IMessage;
}
