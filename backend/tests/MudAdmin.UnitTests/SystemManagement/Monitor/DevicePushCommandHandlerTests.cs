using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.SystemManagement.Monitor;

public sealed class DevicePushCommandHandlerTests
{
    private readonly IUserDeviceStore _devices = Substitute.For<IUserDeviceStore>();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly DevicePushTokenCommandHandler _handler;

    public DevicePushCommandHandlerTests()
    {
        _currentUser.LoginUser.Returns(new LoginUser
        {
            UserId = 100,
            ClientId = "mud-app-2026",
            DeviceId = "app-device",
            DeviceType = "app"
        });
        _handler = new DevicePushTokenCommandHandler(_devices, _currentUser, TimeProvider.System);
    }

    [Fact]
    public async Task 登记应绑定当前用户与设备且不修改令牌()
    {
        var body = Body();

        await _handler.Handle(new RegisterDevicePushTokenCommand(body), CancellationToken.None);

        await _devices.Received(1).SaveAsync(Arg.Is<SysUserDevice>(item =>
            item.UserId == 100 && item.DeviceId == "app-device" && item.Platform == "ios"
            && item.PushToken == body.PushToken && item.DeviceName == "手机"), CancellationToken.None);
    }

    [Fact]
    public async Task 设备标识不匹配应拒绝登记()
    {
        var body = Body();
        body.DeviceId = "another-device";

        await Assert.ThrowsAsync<DomainException>(async () =>
            await _handler.Handle(new RegisterDevicePushTokenCommand(body), CancellationToken.None));
        await _devices.DidNotReceive().SaveAsync(Arg.Any<SysUserDevice>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 非应用会话应拒绝登记()
    {
        _currentUser.LoginUser.Returns(new LoginUser
        {
            UserId = 100,
            DeviceId = "app-device",
            DeviceType = "pc"
        });

        await Assert.ThrowsAsync<DomainException>(async () =>
            await _handler.Handle(new RegisterDevicePushTokenCommand(Body()), CancellationToken.None));
        await _devices.DidNotReceive().SaveAsync(Arg.Any<SysUserDevice>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 注销应携带原令牌避免误删新登记()
    {
        var body = Body();

        await _handler.Handle(new RemoveDevicePushTokenCommand(body), CancellationToken.None);

        await _devices.Received(1).DeleteAsync(100, "app-device", body.PushToken, CancellationToken.None);
    }

    [Fact]
    public async Task 无效平台与含空白令牌应拒绝()
    {
        var body = Body();
        body.Platform = "windows";
        await Assert.ThrowsAsync<DomainException>(async () =>
            await _handler.Handle(new RegisterDevicePushTokenCommand(body), CancellationToken.None));

        body = Body();
        body.PushToken = "invalid token";
        await Assert.ThrowsAsync<DomainException>(async () =>
            await _handler.Handle(new RegisterDevicePushTokenCommand(body), CancellationToken.None));

        body = Body();
        body.PushToken = " sensitive-push-token ";
        await Assert.ThrowsAsync<DomainException>(async () =>
            await _handler.Handle(new RegisterDevicePushTokenCommand(body), CancellationToken.None));
        await _devices.DidNotReceive().SaveAsync(Arg.Any<SysUserDevice>(), Arg.Any<CancellationToken>());
    }

    private static DevicePushRegistrationBo Body() => new()
    {
        DeviceId = "app-device",
        PushToken = "sensitive-push-token",
        Platform = "ios",
        DeviceName = "手机",
        OsName = "iOS",
        OsVersion = "18",
        AppVersion = "1.0.0"
    };
}