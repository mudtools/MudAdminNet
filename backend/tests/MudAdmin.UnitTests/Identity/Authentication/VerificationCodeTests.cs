using NSubstitute;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Application.Auth;
using MudAdmin.Api.Contracts.Notifications;
using MudAdmin.Api.Contracts.RateLimiting;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.Identity.Authentication;

/// <summary>验证码发送用例测试（格式校验、限流、发送成功后写缓存、邮箱开关）。</summary>
public class VerificationCodeTests
{
    private static (ISmsSender Sms, IRateLimiter Limiter, ICacheStore Cache) Fakes(bool allowed = true)
    {
        var limiter = Substitute.For<IRateLimiter>();
        limiter.TryAcquireAsync(Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(allowed);
        return (Substitute.For<ISmsSender>(), limiter, Substitute.For<ICacheStore>());
    }

    [Fact]
    public async Task 短信验证码手机号非法应拒绝()
    {
        var (sms, limiter, cache) = Fakes();
        var handler = new SendSmsCodeCommandHandler(sms, limiter, cache);

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new SendSmsCodeCommand("12345"), CancellationToken.None));

        Assert.Equal("请输入正确的手机号！", ex.Message);
        await sms.DidNotReceive().SendCodeAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 短信验证码限流应拒绝()
    {
        var (sms, limiter, cache) = Fakes(allowed: false);
        var handler = new SendSmsCodeCommandHandler(sms, limiter, cache);

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new SendSmsCodeCommand("13800001111"), CancellationToken.None));

        Assert.Contains("访问过于频繁", ex.Message);
        await cache.DidNotReceive().SetAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<TimeSpan?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 短信验证码发送成功应写缓存两分钟()
    {
        var (sms, limiter, cache) = Fakes();
        var handler = new SendSmsCodeCommandHandler(sms, limiter, cache);

        await handler.Handle(new SendSmsCodeCommand(" 13800001111 "), CancellationToken.None);

        await sms.Received(1).SendCodeAsync("13800001111", Arg.Any<string>(),
            Arg.Is<string>(code => code.Length == 4 && code.All(char.IsDigit)), Arg.Any<CancellationToken>());
        await cache.Received(1).SetAsync(CacheConstants.CaptchaCodeKey + "13800001111",
            Arg.Is<string>(code => code.Length == 4), TimeSpan.FromMinutes(2), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 邮箱未启用应拒绝()
    {
        var sender = Substitute.For<IEmailSender>();
        sender.Enabled.Returns(false);
        var handler = new SendEmailCodeCommandHandler(sender, Substitute.For<IRateLimiter>(),
            Substitute.For<ICacheStore>());

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new SendEmailCodeCommand("a@b.com"), CancellationToken.None));

        Assert.Equal("当前系统没有开启邮箱功能！", ex.Message);
    }

    [Fact]
    public async Task 邮箱验证码发送成功应写缓存()
    {
        var sender = Substitute.For<IEmailSender>();
        sender.Enabled.Returns(true);
        var limiter = Substitute.For<IRateLimiter>();
        limiter.TryAcquireAsync(Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(true);
        var cache = Substitute.For<ICacheStore>();

        var handler = new SendEmailCodeCommandHandler(sender, limiter, cache);
        await handler.Handle(new SendEmailCodeCommand("user@example.com"), CancellationToken.None);

        await sender.Received(1).SendAsync("user@example.com", "登录验证码",
            Arg.Is<string>(body => body.Contains("有效性为2分钟")), Arg.Any<CancellationToken>());
        await cache.Received(1).SetAsync(CacheConstants.CaptchaCodeKey + "user@example.com",
            Arg.Any<string>(), TimeSpan.FromMinutes(2), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 邮箱地址非法应拒绝()
    {
        var sender = Substitute.For<IEmailSender>();
        sender.Enabled.Returns(true);
        var handler = new SendEmailCodeCommandHandler(sender, Substitute.For<IRateLimiter>(),
            Substitute.For<ICacheStore>());

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new SendEmailCodeCommand("not-an-email"), CancellationToken.None));

        Assert.Equal("请输入正确的邮箱地址！", ex.Message);
    }
}
