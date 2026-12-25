using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

using NSubstitute;

using MudAdmin.Api.Filters;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.IntegrationTests.Api;

/// <summary>
/// 异常响应唯一映射：MVC 过滤器与最外层异常中间件共用同一份 (code, message, errorCode) 口径。
/// 用例锁定"分层异常分类 + 稳定错误码词条优先 + 词条缺失回退异常消息 + 开发/生产文案 + 客户端断开判定"。
/// </summary>
[Trait("Category", "Component")]
public class ExceptionResponseMapperTests
{
    private static IHostEnvironment Env(string environmentName)
    {
        var env = Substitute.For<IHostEnvironment>();
        env.EnvironmentName.Returns(environmentName);
        env.ApplicationName.Returns("MudAdmin.Api");
        return env;
    }

    private static DefaultHttpContext HttpContextWith(bool aborted)
    {
        var context = new DefaultHttpContext();
        context.RequestAborted = aborted ? new CancellationToken(canceled: true) : CancellationToken.None;
        return context;
    }

    [Fact]
    public void 分层异常按类型映射业务码()
    {
        var env = Env(Environments.Production);

        Assert.Equal(HttpStatus.Unauthorized,
            ExceptionResponseMapper.Map(new NotLoginException("未登录"), env).Code);
        Assert.Equal(HttpStatus.Forbidden,
            ExceptionResponseMapper.Map(new NotPermissionException("无权限"), env).Code);
        Assert.Equal(HttpStatus.Forbidden,
            ExceptionResponseMapper.Map(new NotRoleException("无角色"), env).Code);
        Assert.Equal(HttpStatus.Warn,
            ExceptionResponseMapper.Map(new DomainException("领域校验失败"), env).Code);
    }

    [Fact]
    public void 稳定错误码优先取词条_未登记回退异常消息()
    {
        var env = Env(Environments.Production);

        var registered = ExceptionResponseMapper.Map(
            new ServiceException("ENTRY_FORBIDDEN", "异常自带文案"), env);
        Assert.Equal("无权进入该业务应用", registered.Message);
        Assert.Equal("ENTRY_FORBIDDEN", registered.ErrorCode);

        var missing = ExceptionResponseMapper.Map(
            new ServiceException("NOT_REGISTERED_CODE", "异常自带文案"), env);
        Assert.Equal("异常自带文案", missing.Message);

        var plain = ExceptionResponseMapper.Map(new ServiceException("无稳定码的业务失败"), env);
        Assert.Equal("无稳定码的业务失败", plain.Message);
        Assert.Null(plain.ErrorCode);
    }

    [Fact]
    public void 普通异常开发环境返回堆栈生产环境返回系统词条()
    {
        var exception = new InvalidOperationException("底层失败");

        var development = ExceptionResponseMapper.Map(exception, Env(Environments.Development));
        Assert.Contains("底层失败", development.Message);
        Assert.Equal(HttpStatus.Error, development.Code);

        var production = ExceptionResponseMapper.Map(exception, Env(Environments.Production));
        Assert.Equal("系统异常，请联系管理员", production.Message);
        Assert.Equal(HttpStatus.Error, production.Code);
        Assert.Null(production.ErrorCode);
    }

    [Fact]
    public void 事务类异常生产环境统一系统文案开发环境保留根因()
    {
        var rootCause = new InvalidOperationException("库存不足");
        var aborted = new TransactionAbortedException("事务已标记为仅回滚", rootCause);
        var concurrent = new ConcurrentUowUsageException();

        foreach (var exception in new Exception[] { aborted, concurrent })
        {
            var production = ExceptionResponseMapper.Map(exception, Env(Environments.Production));
            Assert.Equal(HttpStatus.Error, production.Code);
            Assert.Equal("系统异常，请联系管理员", production.Message);
            Assert.Null(production.ErrorCode);

            var development = ExceptionResponseMapper.Map(exception, Env(Environments.Development));
            Assert.Equal(HttpStatus.Error, development.Code);
            Assert.Contains(exception.Message, development.Message);
        }

        // 事务中止的开发详情额外拼入首次业务根因；并发占用无根因
        var abortedDevelopment = ExceptionResponseMapper.Map(aborted, Env(Environments.Development));
        Assert.Contains("根因：库存不足", abortedDevelopment.Message);
        var concurrentDevelopment = ExceptionResponseMapper.Map(concurrent, Env(Environments.Development));
        Assert.DoesNotContain("根因：", concurrentDevelopment.Message);
    }

    [Fact]
    public void 客户端断开判定只认已取消的请求()
    {
        Assert.True(ExceptionResponseMapper.IsClientAbort(
            new OperationCanceledException(), HttpContextWith(aborted: true)));
        Assert.False(ExceptionResponseMapper.IsClientAbort(
            new OperationCanceledException(), HttpContextWith(aborted: false)));
        Assert.False(ExceptionResponseMapper.IsClientAbort(
            new InvalidOperationException("非取消异常"), HttpContextWith(aborted: true)));
    }
}
